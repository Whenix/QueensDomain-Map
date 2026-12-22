#pragma once

#include "Input.hpp"
#include <cstdint>

namespace qm {
// Same layout as core/Bridge.cs. Pointers are borrowed for one call only.
// The returned BGRA surface is owned by the core until the next frame.
struct Sample {
    float x,y,z,yaw;
    int width,height,slot;
    uint32_t generation;
    int state,flagCount,flagAge,eventCount;
    uint32_t subscription;
};
struct Reply {
    int width,height,expanded,visible,shortcut,keyBytes;
    uint32_t subscription;
    int changed;
    const uint32_t* pixels;
};
static_assert(sizeof(Sample)==52 && sizeof(Reply)==40);
using Open = void* (*)(const wchar_t*,const wchar_t*);
using Frame = int (*)(void*,const Sample*,const InputEvent*,const uint8_t*,char*,int,Reply*);
using Close = void (*)(void*);
}
