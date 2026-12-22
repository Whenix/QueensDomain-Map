// Copyright (c) 2026 whenix
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include "Worker.hpp"
#include <algorithm>
#include <cstring>
#include <stdexcept>

namespace qm {
namespace {
using namespace std::chrono_literals;
extern "C" IMAGE_DOS_HEADER __ImageBase;

struct Core {
    void* handle{};
    Frame frame;
    Close close;

    explicit Core(const std::filesystem::path& pak) {
        wchar_t path[32768];
        auto n=GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase),path,32768);
        if (!n || n>=32768) throw std::runtime_error("Cannot resolve mod directory");
        auto dll=std::filesystem::path(path).parent_path()/L"QueensMapCore.dll";
        n=GetEnvironmentVariableW(L"LOCALAPPDATA",path,32768);
        if (!n || n>=32768 || !std::filesystem::path(path).is_absolute())
            throw std::runtime_error("Missing local application data path");
        const std::filesystem::path root(path);
        // NativeAOT does not support FreeLibrary. Load once, even after a UE4SS reload.
        HMODULE module=GetModuleHandleW(dll.c_str());
        if (!module) module=LoadLibraryExW(dll.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!module) throw std::runtime_error("Cannot load QueensMapCore.dll");
        auto open=reinterpret_cast<Open>(GetProcAddress(module,"qm_open"));
        frame=reinterpret_cast<Frame>(GetProcAddress(module,"qm_frame"));
        close=reinterpret_cast<Close>(GetProcAddress(module,"qm_close"));
        if (!open || !frame || !close) throw std::runtime_error("Incompatible QueensMapCore.dll");
        handle=open(pak.c_str(),(root/L"QueensDomain/Saved/SaveGames").c_str());
        if (!handle) throw std::runtime_error("Map initialization failed");
    }
    ~Core() { close(handle); }
};

constexpr int header=sizeof(BITMAPFILEHEADER)+sizeof(BITMAPINFOHEADER);
static_assert(header==54);
void initBmp(std::vector<uint8_t>& bmp,int w,int h) {
    const int bytes=w*h*4;
    bmp.resize(header+bytes);
    BITMAPFILEHEADER file{0x4d42,DWORD(header+bytes),0,0,header};
    BITMAPINFOHEADER image{sizeof(BITMAPINFOHEADER),w,h,1,32,BI_RGB,DWORD(bytes)};
    std::memcpy(bmp.data(),&file,sizeof(file));
    std::memcpy(bmp.data()+sizeof(file),&image,sizeof(image));
}

std::shared_ptr<const Tile> tile(const Reply& frame,int x,int y,int w,int h,
                                 const std::shared_ptr<const Tile>& old) {
    auto row=[&](int i){return frame.pixels+(y+h-1-i)*frame.width+x;};
    if (old && old->x==x && old->y==y && old->width==w && old->height==h) {
        int i=0;
        while (i<h && !std::memcmp(old->bmp.data()+header+i*w*4,row(i),w*4)) ++i;
        if (i==h) return old;
    }
    auto out=std::make_shared<Tile>();
    out->x=x; out->y=y; out->width=w; out->height=h;
    initBmp(out->bmp,w,h);
    for (int i=0;i<h;++i) std::memcpy(out->bmp.data()+header+i*w*4,row(i),w*4);
    // A moving camera can replace every tile. Prepare its lower-cost preview
    // here so downsampling never runs on the game thread.
    if (frame.expanded && w>=16 && h>=16) {
        const int sw=(w+3)/4, sh=(h+3)/4;
        initBmp(out->preview,sw,sh);
        for (int j=0;j<sh;++j) for (int i=0;i<sw;++i) {
            const int px=std::min(4*i+1,w-2), py=std::min(4*j+1,h-2);
            const auto* a=row(py)+px;
            const auto* b=row(py+1)+px;
            auto avg=[](unsigned c,unsigned d){return (c&d)+(((c^d)&0xfefefefeu)>>1);};
            uint32_t color=avg(avg(a[0],a[1]),avg(b[0],b[1]));
            std::memcpy(out->preview.data()+header+4*(j*sw+i),&color,4);
        }
    }
    return out;
}

void compose(Surface& surface,const Reply& frame) {
    surface.shortcut=frame.shortcut;
    surface.visible=frame.visible!=0;
    surface.expanded=frame.expanded!=0;
    if (!surface.visible || !frame.changed) return;
    if (!frame.pixels || frame.width<=0 || frame.height<=0 || frame.width>1920 || frame.height>1080)
        throw std::runtime_error("Invalid map surface");
    surface.width=frame.width;
    surface.height=frame.height;
    const int side=surface.expanded ? 320 : frame.width;
    size_t i=0;
    for (int y=0;y<frame.height;y+=side) for (int x=0;x<frame.width;x+=side) {
        if (i==surface.tiles.size()) surface.tiles.emplace_back();
        surface.tiles[i]=tile(frame,x,y,std::min(side,frame.width-x),std::min(side,frame.height-y),surface.tiles[i]);
        ++i;
    }
    surface.tiles.resize(i);
}
}

Worker::Worker(const std::filesystem::path& pak) : worker(&Worker::run,this,pak) {}
Worker::~Worker() {
    { std::lock_guard guard(lock); closing=true; }
    changed.notify_one();
    worker.join();
}

std::shared_ptr<const Surface> Worker::update(const Sample& sample,const std::vector<InputEvent>& events,
                                              const std::vector<uint8_t>& values) {
    std::lock_guard guard(lock);
    if (latest.generation!=sample.generation || latest.slot!=sample.slot || (sample.state&3) ||
        latest.width!=sample.width || latest.height!=sample.height) input.clear();
    latest=sample;
    received=GetTickCount64();
    flags=values;
    if (input.size()+events.size()>512) input={{InputEvent::Cancel}};
    else input.insert(input.end(),events.begin(),events.end());
    pending=true;
    changed.notify_one();
    return published;
}

void Worker::run(const std::filesystem::path& pak) noexcept {
    try {
        Core core(pak);
        Surface surface;
        std::vector<char> keyBytes(160*1024);
        std::vector<InputEvent> events;
        std::vector<uint8_t> values;
        std::unique_lock guard(lock);
        while (true) {
            changed.wait(guard,[&]{return pending || closing;});
            if (closing) return;
            auto s=latest;
            auto age=GetTickCount64()-received;
            events.clear();
            input.swap(events);
            flags.swap(values);
            pending=false;
            guard.unlock();
            const auto started=std::chrono::steady_clock::now();
            s.eventCount=int(events.size());
            s.flagCount=int(values.size());
            s.flagAge+=int(std::min<uint64_t>(age,2000));
            Reply frame{};
            if (!core.frame(core.handle,&s,events.data(),values.data(),keyBytes.data(),int(keyBytes.size()),&frame))
                throw std::runtime_error("Map frame failed");
            if (frame.subscription!=surface.subscription) {
                if (frame.keyBytes<0 || size_t(frame.keyBytes)>keyBytes.size())
                    throw std::runtime_error("Invalid watch list");
                auto list=std::make_shared<std::vector<std::string>>();
                const auto end=keyBytes.begin()+frame.keyBytes;
                for (auto it=keyBytes.begin();it!=end;) {
                    auto zero=std::find(it,end,'\0');
                    if (zero==end || zero==it || list->size()>=3072) throw std::runtime_error("Invalid watch key");
                    list->emplace_back(it,zero);
                    it=zero+1;
                }
                surface.keys=list;
                surface.subscription=frame.subscription;
            }
            compose(surface,frame);
            surface.viewportWidth=s.width;
            surface.viewportHeight=s.height;
            surface.generation=s.generation;
            surface.heartbeat=GetTickCount64();
            auto snapshot=std::make_shared<Surface>(surface);
            guard.lock();
            published=std::move(snapshot);
            changed.wait_until(guard,started+(surface.expanded ? 40ms : 80ms),
                [&]{return closing || (!input.empty() && input.back().kind!=InputEvent::Move);});
        }
    } catch (const std::exception& ex) {
        OutputDebugStringA(ex.what());
    } catch (...) {
        OutputDebugStringW(L"[QueensMapNative] Worker stopped.\n");
    }
}
}
