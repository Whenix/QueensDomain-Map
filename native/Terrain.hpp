#pragma once

#include <cmath>
#include <filesystem>
#include <map>
#include <utility>
#include <vector>

namespace qm {

// Map metres, east and south positive. Z is elevation.
struct Point { float x, y, z; };
struct Triangle { Point a, b, c; };

class Terrain {
    // The game's Recast tiles are 10 m across. Floors share the same XY bucket.
    std::map<std::pair<int, int>, std::vector<Triangle>> tiles;

public:
    bool load(const std::filesystem::path& pak) noexcept;

    // XY viewport candidates only. The renderer chooses the visible floor and clips the rim.
    template<class F>
    void nearby(Point center, float radius, F callback) const {
        if (!(std::abs(center.x) < 4000 && std::abs(center.y) < 4000 &&
              radius >= 0 && std::isfinite(radius))) return;
        if (radius > 8000) radius = 8000;
        const float left = center.x - radius, right = center.x + radius;
        const float top = center.y - radius, bottom = center.y + radius;
        // Include the tile on either side when the viewport touches a seam.
        const int x0 = int(std::floor((left - 0.001f) / 10)), x1 = int(std::floor((right + 0.001f) / 10));
        const int y0 = int(std::floor((top - 0.001f) / 10)), y1 = int(std::floor((bottom + 0.001f) / 10));
        for (int x = x0; x <= x1; ++x) {
            auto it = tiles.lower_bound({x, y0});
            for (; it != tiles.end() && it->first.first == x && it->first.second <= y1; ++it) {
                for (const auto& t : it->second) {
                    if ((t.a.x < left && t.b.x < left && t.c.x < left) ||
                        (t.a.x > right && t.b.x > right && t.c.x > right) ||
                        (t.a.y < top && t.b.y < top && t.c.y < top) ||
                        (t.a.y > bottom && t.b.y > bottom && t.c.y > bottom)) continue;
                    callback(t);
                }
            }
        }
    }
};

}
