// Copyright (c) 2026 whenix
#include "Presenter.hpp"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <numbers>

namespace qm {
namespace {
using namespace RC::Unreal;
struct Vec { float x,y; };
struct Vertex { Vec position,uv; float color[4]={1,1,1,1}; };
struct Face { Vertex a,b,c; };
struct Draw {
    UObject* texture;
    Face* data;
    int count,capacity;
    ~Draw() { if (data) FMemory::Free(data); }
};
struct Import {
    UObject* context;
    uint8_t* buffer;
    int count,capacity;
    UObject* result;
    ~Import() { if (buffer) FMemory::Free(buffer); }
};
static_assert(sizeof(Face)==96 && sizeof(Draw)==24 && sizeof(Import)==32);

void project(Face* faces,const Tile& t,const Surface& s,int width,int height) {
    if (s.expanded) {
        const float scale=std::min(float(width)/s.width,float(height)/s.height);
        const float x=(width-s.width*scale)*.5f, y=(height-s.height*scale)*.5f;
        auto corner=[&](float u,float v) -> Vertex {
            return {{x+(t.x+u*t.width)*scale,y+(t.y+v*t.height)*scale},{u,v}};
        };
        const auto a=corner(0,0), b=corner(1,0), c=corner(1,1), d=corner(0,1);
        faces[0]={a,b,c};
        faces[1]={a,c,d};
    } else {
        const float r=std::max(103.5f,height*.11f), inset=r+height/120.f;
        const Vec center{width-inset,inset};
        auto edge=[&](int i) -> Vertex {
            float angle=i*(std::numbers::pi_v<float>/48);
            float x=std::cos(angle),y=std::sin(angle);
            return {{center.x+r*x,center.y+r*y},{.5f+.5f*x,.5f+.5f*y}};
        };
        for (int i=0;i<96;++i) faces[i]={{center,{.5f,.5f}},edge(i),edge(i+1)};
    }
}
}

Presenter::Presenter(Object* lib, Function* importer, Function* triangles)
    : library(lib),importTexture(importer),draw(triangles) {}
bool Presenter::valid() const {
    return library && importTexture && importTexture->GetNumParms()==3 &&
        importTexture->GetParmsSize()==sizeof(Import) && importTexture->GetReturnValueOffset()==offsetof(Import,result) &&
        draw && draw->GetParmsSize()==sizeof(Draw);
}
RC::Unreal::UObject* Presenter::upload(Object* hud,const std::vector<uint8_t>& png) {
    const auto n=png.size();
    Import args{hud,static_cast<uint8_t*>(FMemory::Malloc(n,16)),int(n),int(n),nullptr};
    if (!args.buffer) return nullptr;
    std::memcpy(args.buffer,png.data(),n);
    library->ProcessEvent(importTexture,&args);
    return args.result;
}

bool Presenter::present(Object* hud,Object* canvas,int width,int height,const Surface& s,uint64_t now) {
    failed=false;
    if (!s.visible || s.tiles.empty()) return false;
    // Textures are transient. Never root them or assume they survive the next GC.
    constexpr size_t MiB=1024*1024;
    while (!allocated.empty() && !allocated.front().texture.Get()) {
        bytes-=allocated.front().bytes;
        allocated.pop_front();
    }
    const bool first=cache.size()!=s.tiles.size() || generation!=s.generation ||
                     s.width!=cachedWidth || s.height!=cachedHeight;
    size_t changes=0,full=0;
    for (size_t i=0;i<s.tiles.size();++i) {
        full+=s.tiles[i]->textureBytes();
        if (!first && cache[i].tile && cache[i].tile!=s.tiles[i]) ++changes;
    }
    if (s.expanded && changes>3) lastMotion=now;
    const bool moving=s.expanded && !first && now-lastMotion<180;
    // Limit imports while panning. Restore sharp labels as soon as the view settles.
    const uint64_t delay=bytes>=160*MiB ? 150 : moving ? 70 : 0;
    const bool refresh=first || now-lastUpload>=delay;
    auto cached=[&](size_t i) -> Object* {
        if (first) return nullptr;
        const auto& entry=cache[i];
        if (refresh && (entry.tile!=s.tiles[i] || (entry.preview && !moving))) return nullptr;
        return entry.texture ? entry.texture->Get() : nullptr;
    };
    auto usePreview=[&](const Tile& t) { return moving && !t.preview.empty(); };
    // Check the entire frame before changing the cache or drawing any tiles.
    const size_t limit=(s.expanded?320:384)*MiB;
    if (bytes+full>limit) {
        size_t total=bytes;
        for (size_t i=0;i<s.tiles.size();++i) {
            if (cached(i)) continue;
            const auto& t=*s.tiles[i];
            total+=t.textureBytes(usePreview(t));
            if (total>limit) return false;
        }
    }
    if (first) {
        generation=s.generation;
        cachedWidth=s.width;
        cachedHeight=s.height;
        lastMotion=0;
        cache.clear();
        cache.resize(s.tiles.size());
    }
    for (size_t i=0;i<s.tiles.size();++i) {
        auto& entry=cache[i];
        const auto& tile=s.tiles[i];
        auto texture=cached(i);
        if (!texture) {
            const bool preview=usePreview(*tile);
            texture=upload(hud,preview ? tile->preview : tile->png);
            if (!texture) { failed=true; return false; }
            entry.texture.emplace(texture);
            entry.tile=tile;
            entry.preview=preview;
            const auto size=tile->textureBytes(preview);
            allocated.push_back({*entry.texture,size});
            bytes+=size;
            lastUpload=now;
        }
        const int n=s.expanded ? 2 : 96;
        Draw command{texture,static_cast<Face*>(FMemory::Malloc(n*sizeof(Face),16)),n,n};
        if (!command.data) return false;
        project(command.data,*entry.tile,s,width,height);
        canvas->ProcessEvent(draw,&command);
    }
    return true;
}
}
