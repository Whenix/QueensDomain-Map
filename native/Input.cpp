#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include <CommCtrl.h>
#include <windowsx.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <bitset>
#include "Input.hpp"

namespace qm {
namespace {
using E = InputEvent;
constexpr ULONGLONG frameTimeout = 500;

// The engine creates and pumps UnrealWindow on its game thread. Never subclass
// another process, a dialog, or an engine window owned by a different thread.
HWND gameWindow() {
    HWND window=GetForegroundWindow();
    if (!window || window!=GetFocus() || IsIconic(window)) return nullptr;
    DWORD process{};
    if (GetWindowThreadProcessId(window,&process)!=GetCurrentThreadId() ||
        process!=GetCurrentProcessId()) return nullptr;
    wchar_t name[64]{};
    return GetClassNameW(window,name,64) && wcscmp(name,L"UnrealWindow")==0 ? window : nullptr;
}

int modifiers() {
    return (GetKeyState(VK_CONTROL)<0 ? 1 : 0) |
           (GetKeyState(VK_SHIFT)<0 ? 2 : 0) |
           (GetKeyState(VK_MENU)<0 ? 4 : 0);
}
}

struct Input::Binding {
    const HWND window;
    const DWORD owner=GetCurrentThreadId();
    HMODULE module{};
    std::atomic_bool stopping{};
    // The window owns this reference until the subclass is removed on its thread.
    std::shared_ptr<Binding> installed;
    std::array<E,128> events{};
    size_t count{};
    std::bitset<256> caught;
    ULONGLONG lastFrame{};
    int width{},height{},clientWidth{},clientHeight{},shortcut{};
    int x{},y{},buttons{};
    bool active{},expanded{},relative{};

    explicit Binding(HWND hwnd) : window(hwnd) {}
    UINT_PTR id() const { return reinterpret_cast<UINT_PTR>(this); }

    void cancel() {
        if (!active) return;
        active=expanded=relative=false;
        buttons=0;
        caught.reset();
        count=1;
        events[0]={E::Cancel,x,y,0,0,0,0};
    }

    void push(int kind,int key=0,int delta=0) {
        if (kind==E::Move && count && events[count-1].kind==E::Move) --count;
        if (count==events.size()) { cancel(); return; }
        events[count++]={kind,x,y,key,delta,modifiers(),buttons};
    }

    void move(int px,int py) {
        x=std::clamp(px,0,width-1);
        y=std::clamp(py,0,height-1);
        push(E::Move);
    }

    void position(UINT msg,LPARAM param) {
        if (relative) return;
        POINT pt{GET_X_LPARAM(param),GET_Y_LPARAM(param)};
        if (msg==WM_MOUSEWHEEL && !ScreenToClient(window,&pt)) return;
        move(MulDiv(pt.x,width,clientWidth),MulDiv(pt.y,height,clientHeight));
    }

    bool keyEvent(UINT msg,WPARAM key,LPARAM info) {
        if (key>=caught.size()) return false;
        if (msg==WM_KEYUP || msg==WM_SYSKEYUP) {
            // A key held before expansion still needs its release delivered to UE.
            if (!caught[key]) return false;
            caught.reset(key);
            push(E::KeyUp,int(key));
            return true;
        }
        // F10 is a valid map shortcut but Windows classifies it as a system key.
        if ((msg==WM_SYSKEYDOWN && (key!=VK_F10 || (info & (1L<<29)))) ||
            key==VK_LWIN || key==VK_RWIN) return false;
        const bool capture=expanded || key=='M' || int(key)==shortcut || key==VK_F8;
        if (!capture && !caught[key]) return false;
        if (!(info & (1L<<30))) {
            caught.set(key);
            push(E::KeyDown,int(key));
        }
        return true;
    }

    bool buttonEvent(UINT msg,WPARAM wp,LPARAM pos) {
        const int key=msg<=WM_LBUTTONDBLCLK ? VK_LBUTTON : msg<=WM_RBUTTONDBLCLK ? VK_RBUTTON :
            msg<=WM_MBUTTONDBLCLK ? VK_MBUTTON : GET_XBUTTON_WPARAM(wp)==XBUTTON1 ? VK_XBUTTON1 : VK_XBUTTON2;
        const bool up=msg==WM_LBUTTONUP || msg==WM_RBUTTONUP || msg==WM_MBUTTONUP || msg==WM_XBUTTONUP;
        if (up ? !caught[key] : !expanded) return false;
        if (!expanded) { caught.reset(key); return true; }
        position(msg,pos);
        if (!active) return true;
        caught.set(key,!up);
        const int bit=key==VK_LBUTTON ? 1 : key==VK_RBUTTON ? 2 : key==VK_MBUTTON ? 4 : 0;
        buttons=up ? buttons&~bit : buttons|bit;
        push(up ? E::Up : E::Down,key);
        return true;
    }

    bool intercept(UINT msg,WPARAM wp,LPARAM lp) {
        if (!active) return false;
        if (GetTickCount64()-lastFrame>frameTimeout || msg==WM_KILLFOCUS ||
            msg==WM_CANCELMODE || (msg==WM_ACTIVATEAPP && !wp) ||
            (msg==WM_ACTIVATE && LOWORD(wp)==WA_INACTIVE) ||
            (msg==WM_CAPTURECHANGED && buttons)) {
            cancel();
            return false;
        }
        switch (msg) {
        case WM_KEYDOWN: case WM_KEYUP: case WM_SYSKEYDOWN: case WM_SYSKEYUP:
            return keyEvent(msg,wp,lp);
        case WM_CHAR: case WM_DEADCHAR: {
            const auto vk=MapVirtualKeyW((lp>>16)&255,MAPVK_VSC_TO_VK);
            return expanded || (vk<caught.size() && caught[vk]);
        }
        case WM_LBUTTONDOWN: case WM_LBUTTONDBLCLK: case WM_LBUTTONUP:
        case WM_RBUTTONDOWN: case WM_RBUTTONDBLCLK: case WM_RBUTTONUP:
        case WM_MBUTTONDOWN: case WM_MBUTTONDBLCLK: case WM_MBUTTONUP:
        case WM_XBUTTONDOWN: case WM_XBUTTONDBLCLK: case WM_XBUTTONUP:
            return buttonEvent(msg,wp,lp);
        case WM_MOUSEMOVE: case WM_MOUSEWHEEL: case WM_MOUSEHWHEEL:
            if (!expanded) return false;
            if (msg==WM_MOUSEHWHEEL) return true;
            position(msg,lp);
            if (active && msg==WM_MOUSEWHEEL) push(E::Wheel,0,GET_WHEEL_DELTA_WPARAM(wp));
            return true;
        case WM_INPUT: {
            // UE can lock the hardware pointer. Maintain the HUD cursor from raw
            // motion without changing the player's cursor, confinement or capture.
            if (!expanded || GET_RAWINPUT_CODE_WPARAM(wp)!=RIM_INPUT) return false;
            RAWINPUT raw{};
            UINT size=sizeof(raw);
            const auto bytes=GetRawInputData(reinterpret_cast<HRAWINPUT>(lp),RID_INPUT,&raw,&size,sizeof(raw.header));
            if (bytes<offsetof(RAWINPUT,data)+sizeof(RAWMOUSE) || bytes>sizeof(raw) ||
                raw.header.dwType!=RIM_TYPEMOUSE) return false;
            const auto& m=raw.data.mouse;
            if (!(m.usFlags&MOUSE_MOVE_ABSOLUTE) && (m.lLastX || m.lLastY)) {
                relative=true;
                move(x+std::clamp<LONG>(m.lLastX,-width,width),y+std::clamp<LONG>(m.lLastY,-height,height));
            }
            return true;
        }
        default: return false;
        }
    }

    bool detach() {
        if (!installed) return true;
        if (!RemoveWindowSubclass(window,proc,id())) return false;
        installed.reset();
        return true;
    }

    static LRESULT CALLBACK proc(HWND hwnd,UINT msg,WPARAM wp,LPARAM lp,UINT_PTR id,DWORD_PTR ref) {
        auto& state=*reinterpret_cast<Binding*>(ref);
        if (msg==WM_NCDESTROY || (state.stopping && msg==WM_NULL && wp==id)) {
            const auto hold=state.installed;
            state.cancel();
            const bool removed=state.detach();
            if (msg==WM_NULL) return removed;
        } else if (!state.stopping && state.intercept(msg,wp,lp)) {
            if (msg==WM_INPUT) return DefWindowProcW(hwnd,msg,wp,lp);
            return msg>=WM_XBUTTONDOWN && msg<=WM_XBUTTONDBLCLK ? TRUE : 0;
        }
        return DefSubclassProc(hwnd,msg,wp,lp);
    }
};

std::vector<InputEvent> Input::poll(int width,int height,bool active,bool expanded,int shortcut) {
    const HWND hwnd=active && width>0 && height>0 ? gameWindow() : nullptr;
    RECT client{};
    if (!hwnd || !GetClientRect(hwnd,&client) || client.right<=0 || client.bottom<=0) {
        if (!binding) return {};
        binding->cancel();
    } else {
        if (binding && (binding->window!=hwnd || !binding->installed)) {
            reset();
            return {{E::Cancel,0,0,0,0,0,0}};
        }
        if (!binding) {
            auto b=std::make_shared<Binding>(hwnd);
            if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                reinterpret_cast<LPCWSTR>(&Binding::proc),&b->module)) return {};
            if (!SetWindowSubclass(hwnd,Binding::proc,b->id(),b->id())) {
                FreeLibrary(b->module);
                return {};
            }
            b->installed=b;
            binding=std::move(b);
        }
        auto& b=*binding;
        const auto now=GetTickCount64();
        if (now-b.lastFrame>frameTimeout) b.cancel();
        b.lastFrame=now;
        b.active=true;
        b.shortcut=shortcut;
        b.clientWidth=client.right;
        b.clientHeight=client.bottom;
        const bool center=expanded && (!b.expanded || b.width!=width || b.height!=height);
        b.width=width;
        b.height=height;
        if (center) b.move(width/2,height/2);
        if (!expanded) { b.buttons=0; b.relative=false; }
        b.expanded=expanded;
    }
    auto& b=*binding;
    std::vector<InputEvent> events(b.events.begin(),b.events.begin()+b.count);
    b.count=0;
    return events;
}

void Input::reset() noexcept {
    auto b=std::move(binding);
    if (!b) return;
    b->stopping=true;
    if (b->owner==GetCurrentThreadId()) {
        if (b->detach()) FreeLibrary(b->module);
        return;
    }
    // Uninstall can run on the loader thread. Only the owner may remove its
    // subclass. If it has stopped pumping, keep the module alive for the
    // pending callback and pass input through until removal.
    DWORD_PTR removed{};
    if (SendMessageTimeoutW(b->window,WM_NULL,b->id(),0,
            SMTO_BLOCK|SMTO_ABORTIFHUNG|SMTO_ERRORONEXIT,200,&removed) && removed)
        FreeLibrary(b->module);
    else if (IsWindow(b->window))
        PostMessageW(b->window,WM_NULL,b->id(),0);
}

Input::~Input() { reset(); }

}
