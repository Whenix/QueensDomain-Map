// Copyright (c) 2026 whenix
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include "UE4SS.hpp"
#include "Presenter.hpp"
#include "Progress.hpp"
#include <cmath>
#include <atomic>
#include <cstring>
#include <optional>

namespace {
using namespace RC::Unreal;
using namespace qm;

void log(const wchar_t* message) noexcept {
    try { RC::Output::send(message); }
    catch (...) { OutputDebugStringW(message); }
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
struct Point { float x,y,z; };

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

    Presenter presenter{find<UObject>(L"/Script/Engine.Default__KismetRenderingLibrary"),
        find<UFunction>(L"/Script/Engine.KismetRenderingLibrary:ImportBufferAsTexture2D"),triangles};

    bool valid() const {
        return hud && event && event->GetParmsSize()==sizeof(Size) &&
            location && location->GetParmsSize()==sizeof(Point) &&
            rotation && rotation->GetParmsSize()==sizeof(Rotation) &&
            face && face->GetStructureSize()==96 && presenter.valid() &&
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
};

struct Session {
    Engine ue;
    std::filesystem::path pak;
    std::optional<Worker> worker;
    Input input;
    LiveProgress progress;
    std::shared_ptr<const Surface> displayed;
    Point position{};
    Rotation rotation{};
    uint32_t subscription{};
    bool consent=false, accepting=false, cancelPending=false;
    bool submitted=false, failedImport=false, stalled=false;
    uint64_t retryAfter{},started{};
    std::atomic_bool disabled{};

    void render(UObject* hud,Size size) {
        const auto now=GetTickCount64();
        auto pc=object(hud,L"PlayerOwner");
        auto pawn=pc ? object(pc,L"Pawn") : nullptr;
        auto canvas=object(hud,L"Canvas");
        if (size.width<480 || size.height<360 || size.width>16384 || size.height>16384) {
            input.poll(0,0,false,false);
            cancelPending=true;
            accepting=false;
            return;
        }
        Sample sample{};
        sample.width=size.width;
        sample.height=size.height;
        if (displayed && displayed->subscription!=subscription) {
            subscription=displayed->subscription;
            consent=displayed->keys && progress.watch(*displayed->keys);
        }
        if (pawn) {
            // Sample the position and save identity together, even when a pawn
            // is reused across a reload. Never append a new point to an old slot.
            if (progress.due(pawn,now)) {
                position={}; rotation={};
                pawn->ProcessEvent(ue.location,&position);
                pc->ProcessEvent(ue.rotation,&rotation);
            }
            const auto& p=position;
            if (!(std::abs(p.x)<200000 && std::abs(p.y)<200000 && std::abs(p.z)<100000 &&
                  std::abs(rotation.yaw)<100000 && p.x*p.x+p.y*p.y+p.z*p.z>100)) pawn=nullptr;
            sample.x=p.x; sample.y=p.y; sample.z=p.z; sample.yaw=rotation.yaw;
        }
        if (!worker && !pawn) return;
        if (!worker) {
            worker.emplace(pak);
            started=now;
            log(L"[QueensMapNative] Player detected. Starting map worker.\n");
        }
        const bool responsive=displayed && now-displayed->heartbeat<500 &&
            displayed->viewportWidth==size.width && displayed->viewportHeight==size.height;
        const auto& live=progress.sample(pawn,now,consent && responsive);
        sample.state=!pawn ? 2 : (!canvas || ue.menu(pc,pawn) ? 1 : 0);
        const bool active=sample.state==0;
        if (live.dekanima) sample.state|=8;
        sample.generation=live.generation;
        sample.slot=live.slot;
        sample.subscription=subscription;
        sample.flagAge=live.flags.empty() ? 0 : int(now-live.updated);
        const bool ready=active && accepting && responsive &&
                         displayed->generation==live.generation;
        auto events=input.poll(size.width,size.height,ready,ready && displayed->expanded,
                               displayed ? displayed->shortcut : VK_OEM_COMMA);
        if (cancelPending || (!responsive && displayed && displayed->expanded)) {
            events={{InputEvent::Cancel}};
            cancelPending=false;
        }
        displayed=worker->update(sample,events,live.flags);
        if (!stalled && !submitted && now-started>10000) {
            stalled=true;
            if (!canvas) log(L"[QueensMapNative] Waiting for the HUD canvas.\n");
            else if (!active) log(L"[QueensMapNative] Map hidden while waiting for gameplay.\n");
            else if (!responsive) log(L"[QueensMapNative] Waiting for the map worker to produce a frame.\n");
        }
        accepting=active && displayed && displayed->generation==live.generation &&
                  displayed->viewportWidth==size.width && displayed->viewportHeight==size.height &&
                  GetTickCount64()-displayed->heartbeat<500;
        if (!accepting || !displayed->visible) return;
        if (now>=retryAfter && ue.presenter.present(hud,canvas,size.width,size.height,*displayed,now)) {
            if (!submitted) log(L"[QueensMapNative] First HUD frame submitted.\n");
            else if (failedImport) log(L"[QueensMapNative] Texture import recovered.\n");
            submitted=true;
            failedImport=false;
            return;
        }
        // A failed texture must not consume the player's input or be retried every game tick.
        if (now>=retryAfter && ue.presenter.importFailed()) {
            if (!failedImport) log(L"[QueensMapNative] PNG import failed. Retrying.\n");
            failedImport=true;
            retryAfter=now+500;
        }
        accepting=false;
        input.poll(0,0,false,false);
        if (displayed->expanded)
            worker->update(sample,{{InputEvent::Cancel}},live.flags);
    }

    void event(UObject* hud,UFunction* fn,void* params) noexcept {
        // Blueprint overrides have their own UFunction but share the engine event's name.
        if (disabled || !fn || !params || !hud) return;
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
    std::shared_ptr<Session> session;
public:
    NativeMap() {
        ModName=L"QueensMapNative";
        ModAuthors=L"whenix";
        ModVersion=L"1.6.2-dev.4";
        ModDescription=L"Queen's Domain native 2D / 3D HUD";
    }
    void on_unreal_init() override {
        if (hook || !Version::IsEqual(4,27) || !RC::UE4SSRuntime::IsProcessEventAvailable()) return;
        try {
            wchar_t path[32768];
            const auto n = GetModuleFileNameW(nullptr,path,32768);
            if (!n || n>=32768) return;
            const std::filesystem::path exe(path);
            if (exe.filename()!=L"QueensDomain-Win64-Shipping.exe") return;
            session=std::make_shared<Session>();
            if (!session->ue.valid()) {
                log(L"[QueensMapNative] Incompatible HUD or Canvas signatures.\n");
                return;
            }
            session->pak=exe.parent_path()/L"../../Content/Paks/QueensDomain-WindowsNoEditor.pak";
            const auto id=Hook::RegisterProcessEventPostCallback(
                [weak=std::weak_ptr(session)](auto&,UObject* hud,UFunction* fn,void* params){
                    if (auto current=weak.lock()) current->event(hud,fn,params);
                },
                {false,false,ModName,L"ReceiveDrawHUD"});
            if (id==Hook::ERROR_ID) {
                log(L"[QueensMapNative] Cannot register HUD callback.\n");
                return;
            }
            hook=id;
        } catch (...) { log(L"[QueensMapNative] Initialization failed.\n"); }
    }
    ~NativeMap() override {
        if (!hook) return;
        session->disabled=true;
        bool removed=false;
        try { removed=Hook::UnregisterCallback(*hook); } catch (...) {}
        if (!removed || session.use_count()>1) {
            // A queued or retained callback still needs its code after UE4SS unloads us.
            HMODULE keep{};
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                reinterpret_cast<LPCWSTR>(&compatibleLoader),&keep);
            log(L"[QueensMapNative] Outstanding HUD callback. Restart before replacing the DLL.\n");
        }
    }
};
}

extern "C" __declspec(dllexport) RC::CppUserModBase* start_mod() {
    if (compatibleLoader()) return new NativeMap;
    OutputDebugStringW(L"[QueensMapNative] Requires UE4SS fc089fb5.\n");
    return nullptr;
}
extern "C" __declspec(dllexport) void uninstall_mod(RC::CppUserModBase* mod) { delete mod; }
