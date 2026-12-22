// Copyright (c) 2026 whenix
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include "UE4SS.hpp"
#include "Map.hpp"
#include <atomic>
#include <condition_variable>
#include <cstring>
#include <optional>
#include <thread>

namespace {
using namespace RC::Unreal;
using namespace qm;
using namespace std::chrono_literals;

void log(const wchar_t* message) noexcept {
    OutputDebugStringW(message);
}

// The user can replace UE4SS after the mod was built. Check before calling
// the loader's C++ constructor or sharing any STL values across the DLL boundary.
bool compatibleLoader() {
    const auto module = GetModuleHandleW(L"UE4SS.dll");
    wchar_t path[32768];
    if (!module) return false;
    const auto n = GetModuleFileNameW(module,path,32768);
    if (!n || n>=32768) return false;
    const auto bytes = GetFileVersionInfoSizeW(path,nullptr);
    if (!bytes || bytes>1024*1024) return false;
    std::vector<unsigned char> info(bytes);
    if (!GetFileVersionInfoW(path,0,bytes,info.data())) return false;
    void* value = nullptr;
    UINT size = 0;
    if (!VerQueryValueW(info.data(),L"\\VarFileInfo\\Translation",&value,&size) || size<4) return false;
    auto ids = static_cast<const WORD*>(value);
    wchar_t key[64];
    swprintf_s(key,L"\\StringFileInfo\\%04x%04x\\ProductVersion",ids[0],ids[1]);
    return VerQueryValueW(info.data(),key,&value,&size) && size>=8 &&
        std::wstring_view(static_cast<const wchar_t*>(value),size-1)==L"fc089fb5";
}

// A worker owns the PAK and geometry. It receives numbers only, never game objects.
class Landscape {
    std::mutex lock;
    std::condition_variable changed;
    View requested{}, ready{};
    Mesh next;
    bool pending = false, closing = false;
    std::thread worker;

    void run(const std::filesystem::path& pak) noexcept {
        try {
            Terrain terrain;
            if (!terrain.load(pak)) {
                log(L"[QueensMapNative] Cannot read level navigation.\n");
                return;
            }
            Mesh scratch;
            std::unique_lock guard(lock);
            while (true) {
                changed.wait(guard,[&]{return pending || closing;});
                if (closing) return;
                const auto v = requested;
                pending = false;
                guard.unlock();
                landscape(terrain,v,scratch);
                guard.lock();
                next.swap(scratch);
                ready = v;
                changed.wait_for(guard,50ms,[&]{return closing;});
            }
        } catch (...) { log(L"[QueensMapNative] Map worker stopped.\n"); }
    }
public:
    explicit Landscape(const std::filesystem::path& pak) : worker(&Landscape::run,this,pak) {}
    ~Landscape() {
        { std::lock_guard guard(lock); closing=true; }
        changed.notify_one();
        worker.join();
    }
    void update(const View& v, View& displayed, Mesh& mesh) {
        std::unique_lock guard(lock,std::try_to_lock);
        if (!guard) return;
        if (!requested.matches(v,.15f)) {
            requested = v;
            pending = true;
            changed.notify_one();
        }
        if (!next.empty()) {
            displayed = ready;
            mesh.swap(next);
            next.clear();
        }
    }
};

template<class T>
T* find(const wchar_t* path) {
    return static_cast<T*>(UObjectGlobals::StaticFindObject_InternalSlow(nullptr,nullptr,path,false));
}

UObject* object(UObject* owner,const wchar_t* name) {
    auto prop = owner->GetPropertyByNameInChain(name);
    if (!prop || !prop->IsA(FObjectProperty::StaticClass()) || prop->GetElementSize()!=sizeof(void*)) return nullptr;
    auto value = owner->GetValuePtrByPropertyNameInChain(name);
    if (!value) return nullptr;
    auto result = static_cast<FObjectPropertyBase*>(prop)->GetObjectPropertyValue(value);
    return result && !result->IsUnreachable() ? result : nullptr;
}
bool flag(UObject* owner,const wchar_t* name) {
    auto prop = owner->GetPropertyByNameInChain(name);
    return prop && prop->IsA(FBoolProperty::StaticClass()) && prop->GetElementSize()==1 &&
        static_cast<FBoolProperty*>(prop)->GetPropertyValueInContainer(owner,0);
}

struct Size { int width, height; };
struct Rotation { float pitch,yaw,roll; };
struct Draw {
    UObject* texture;
    Face* data;
    int count, capacity;
    ~Draw() { if (data) FMemory::Free(data); }
};
static_assert(sizeof(Draw)==24);

// Keep references only to the permanent Engine classes and functions.
struct Engine {
    UClass* hud = find<UClass>(L"/Script/Engine.HUD");
    UFunction* event = find<UFunction>(L"/Script/Engine.HUD:ReceiveDrawHUD");
    UFunction* location = find<UFunction>(L"/Script/Engine.Actor:K2_GetActorLocation");
    UFunction* rotation = find<UFunction>(L"/Script/Engine.Controller:GetControlRotation");
    UFunction* triangles = find<UFunction>(L"/Script/Engine.Canvas:K2_DrawTriangle");
    UStruct* face = find<UStruct>(L"/Script/Engine.CanvasUVTri");
    UObject* statics = find<UObject>(L"/Script/Engine.Default__GameplayStatics");
    UFunction* paused = find<UFunction>(L"/Script/Engine.GameplayStatics:IsGamePaused");
    UFunction* dilation = find<UFunction>(L"/Script/Engine.GameplayStatics:GetGlobalTimeDilation");

    bool valid() const {
        return hud && event && event->GetParmsSize()==sizeof(Size) &&
            location && location->GetParmsSize()==sizeof(Point) &&
            rotation && rotation->GetParmsSize()==sizeof(Rotation) &&
            face && face->GetStructureSize()==sizeof(Face) &&
            triangles && triangles->GetParmsSize()==sizeof(Draw) &&
            statics && paused && paused->GetParmsSize()>=9 && paused->GetParmsSize()<=16 &&
            dilation && dilation->GetParmsSize()>=12 && dilation->GetParmsSize()<=16;
    }
    bool menu(UObject* pc, UObject* pawn) const {
        struct { UObject* world; bool value; } pause{pc,false};
        statics->ProcessEvent(paused,&pause);
        if (pause.value) return true;
        struct { UObject* world; float value; } speed{pc,1};
        statics->ProcessEvent(dilation,&speed);
        if (speed.value<.02f && !flag(pawn,L"DoingQuickInteraction")) return true;
        auto current = object(pawn,L"CurrentGameMenu");
        return current && flag(current,L"IsOpen");
    }
    void draw(UObject* canvas, const Mesh& base, const Mesh& marks) const {
        const auto n = base.size()+marks.size();
        if (!n || n>50000) return;
        Draw args{nullptr,static_cast<Face*>(FMemory::Malloc(n*sizeof(Face),16)),int(n),int(n)};
        if (!args.data) return;
        std::memcpy(args.data,base.data(),base.size()*sizeof(Face));
        std::memcpy(args.data+base.size(),marks.data(),marks.size()*sizeof(Face));
        canvas->ProcessEvent(triangles,&args);
    }
};

struct Controls {
    std::atomic_bool expanded{}, visible{true};
    std::atomic_int zoom{1};
};

struct Session {
    Engine ue;
    std::shared_ptr<Controls> keys;
    std::optional<Landscape> terrain;
    View displayed{};
    Mesh base, marks;
    PlayerMark player;
    uintptr_t lastPawn = 0;
    uint64_t lastTime = 0;
    std::atomic_bool disabled{};

    void render(UObject* hud,Size size) {
        const auto now = GetTickCount64();
        auto pc = object(hud,L"PlayerOwner");
        auto pawn = pc ? object(pc,L"Pawn") : nullptr;
        auto canvas = object(hud,L"Canvas");
        if (!pawn || !canvas || !keys->visible || ue.menu(pc,pawn)) {
            player.reset();
            return;
        }
        const auto identity = reinterpret_cast<uintptr_t>(pawn);
        if (identity!=lastPawn || now-lastTime>500) player.reset();
        lastPawn=identity;
        lastTime=now;
        Point p{};
        Rotation r{};
        pawn->ProcessEvent(ue.location,&p);
        pc->ProcessEvent(ue.rotation,&r);
        const bool expanded = keys->expanded;
        constexpr float ranges[] = {45,90,180};
        const View v{{p.y*.01f,-p.x*.01f,p.z*.01f},size.width,size.height,
                     expanded,expanded ? ranges[keys->zoom.load()] : 45};
        if (!v.valid() || !(std::abs(r.yaw)<100000)) { player.reset(); return; }
        terrain->update(v,displayed,base);
        if (!displayed.matches(v,3.f) || base.empty()) return;
        player.draw(v,r.yaw,now,marks);
        ue.draw(canvas,base,marks);
    }

    void event(UObject* hud,UFunction* fn,void* params) noexcept {
        // Blueprint overrides have their own UFunction but share the engine event's name.
        if (!fn || !params || !hud) return;
        try {
            if (fn!=ue.event && !fn->GetNamePrivate().Equals(ue.event->GetNamePrivate())) return;
            if (!IsInGameThread() || disabled || fn->GetParmsSize()!=sizeof(Size) || !hud->IsA(ue.hud)) return;
            Size size;
            std::memcpy(&size,params,sizeof(size));
            render(hud,size);
        } catch (...) {
            log(L"[QueensMapNative] HUD callback failed. Drawing stopped.\n");
            disabled = true;
        }
    }
};

class NativeMap final : public RC::CppUserModBase {
    std::optional<uint64_t> hook;
    std::shared_ptr<Controls> keys = std::make_shared<Controls>();
public:
    NativeMap() {
        ModName=L"QueensMapNative";
        ModAuthors=L"whenix";
        ModVersion=L"1.6.2-dev";
        ModDescription=L"Queen's Domain native HUD prototype";
    }
    void on_unreal_init() override {
        if (hook || !Version::IsEqual(4,27) || !RC::UE4SSRuntime::IsProcessEventAvailable()) return;
        try {
            wchar_t path[32768];
            const auto n = GetModuleFileNameW(nullptr,path,32768);
            if (!n || n>=32768) return;
            const std::filesystem::path exe(path);
            if (exe.filename()!=L"QueensDomain-Win64-Shipping.exe") return;
            auto session = std::make_shared<Session>();
            if (!session->ue.valid()) {
                log(L"[QueensMapNative] Incompatible HUD or Canvas signatures.\n");
                return;
            }
            session->keys = keys;
            session->terrain.emplace(exe.parent_path()/L"../../Content/Paks/QueensDomain-WindowsNoEditor.pak");
            const auto id=Hook::RegisterProcessEventPostCallback(
                [session](auto&,UObject* hud,UFunction* fn,void* params){session->event(hud,fn,params);},
                {false,false,ModName,L"ReceiveDrawHUD"});
            if (id==Hook::ERROR_ID) {
                log(L"[QueensMapNative] Cannot register HUD callback.\n");
                return;
            }
            hook=id;
            using RC::Input::Key;
            register_keydown_event(Key::M,[k=keys]{ k->expanded=!k->expanded; });
            register_keydown_event(Key::ESCAPE,[k=keys]{ k->expanded=false; });
            register_keydown_event(Key::F8,[k=keys]{ k->visible=!k->visible; });
            register_keydown_event(Key::ADD,[k=keys]{ if (k->expanded && k->zoom>0) --k->zoom; });
            register_keydown_event(Key::SUBTRACT,[k=keys]{ if (k->expanded && k->zoom<2) ++k->zoom; });
        } catch (...) { log(L"[QueensMapNative] Initialization failed.\n"); }
    }
    ~NativeMap() override {
        if (hook && !Hook::UnregisterCallback(*hook))
            log(L"[QueensMapNative] Could not unregister HUD callback.\n");
    }
};
}

extern "C" __declspec(dllexport) RC::CppUserModBase* start_mod() {
    if (compatibleLoader()) return new NativeMap;
    log(L"[QueensMapNative] Requires UE4SS fc089fb5.\n");
    return nullptr;
}
extern "C" __declspec(dllexport) void uninstall_mod(RC::CppUserModBase* mod) { delete mod; }
