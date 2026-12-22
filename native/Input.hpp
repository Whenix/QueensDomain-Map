#pragma once

#include <memory>
#include <vector>

namespace qm {

// Coordinates are pixels in ReceiveDrawHUD. key uses Windows virtual key codes.
// mods: Ctrl/Shift/Alt bits 1/2/4. buttons: left/right/middle bits 1/2/4 after the event.
struct InputEvent {
    enum Kind { Move=1, Down, Up, Wheel, KeyDown, KeyUp, Cancel };
    int kind, x, y, key, delta, mods, buttons;
};
static_assert(sizeof(InputEvent)==28);

class Input {
    struct Binding;
    std::shared_ptr<Binding> binding;
public:
    Input() = default;
    Input(const Input&) = delete;
    Input& operator=(const Input&) = delete;
    ~Input();

    // Call on the game thread, including frames on which the menu hides the map.
    std::vector<InputEvent> poll(int width, int height, bool active, bool expanded, int shortcut=0xbc);
    void reset() noexcept;
};

}
