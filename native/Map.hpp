#pragma once

#include "Terrain.hpp"
#include <cstdint>
#include <deque>

namespace qm {

struct Vec2 { float x, y; };
struct Tint { float r, g, b, a = 1; };
// UE 4.27 FCanvasUVTri, in screen pixels and linear RGB.
struct Vertex { Vec2 position, uv; Tint color; };
struct Face { Vertex a, b, c; };
static_assert(sizeof(Face) == 96);
using Mesh = std::vector<Face>;

struct View {
    Point player;
    int width, height;
    bool expanded;
    float range;
    bool valid() const;
    bool matches(const View& other, float tolerance) const;
    float radius() const;
    Vec2 center() const;
};

void landscape(const Terrain& terrain, const View& view, Mesh& mesh);

class PlayerMark {
    struct Step { Point p; uint64_t time; };
    std::deque<Step> steps;
public:
    void reset() { steps.clear(); }
    void draw(const View& view, float yaw, uint64_t now, Mesh& mesh);
};

}
