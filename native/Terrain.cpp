#include "Terrain.hpp"

#include <cstdint>
#include <cstring>
#include <fstream>
#include <string>
#include <string_view>

namespace qm {
namespace {
using View = std::string_view;
struct InvalidPak {};

template<class T = int32_t>
T field(View bytes, size_t p) {
    if (p > bytes.size() || bytes.size() - p < sizeof(T)) throw InvalidPak{};
    T value;
    std::memcpy(&value, bytes.data() + p, sizeof(T));
    return value;
}

// Only the ASCII path to the main level is needed. Skip other Unreal strings in place.
View name(View bytes, size_t& p) {
    const int n = field(bytes, p);
    p += 4;
    if (n < -100000 || n > 100000) throw InvalidPak{};
    const size_t length = n < 0 ? -2 * n : n;
    if (length > bytes.size() - p || (length && bytes[p + length - 1] != '\0') ||
        (n < 0 && bytes[p + length - 2] != '\0')) throw InvalidPak{};
    p += length;
    return n > 0 ? bytes.substr(p - length, length - 1) : View{};
}

// Same unencrypted Pak v11 format as GamePak.cs. Only read the index and navigation level.
std::string level(const std::filesystem::path& path) {
    std::ifstream file(path, std::ios::binary | std::ios::ate);
    const int64_t size = file.tellg();
    auto read = [&](int64_t offset, int64_t length) {
        if (offset < 0 || length <= 0 || length > 128 * 1024 * 1024 || offset > size - length)
            throw InvalidPak{};
        std::string bytes(size_t(length), '\0');
        if (!file.seekg(offset).read(bytes.data(), length)) throw InvalidPak{};
        return bytes;
    };
    const auto footer = read(size - 221, 221);
    if (footer[16] || field(footer, 17) != 0x5a6f12e1 || field(footer, 21) != 11)
        throw InvalidPak{};
    const auto indexOffset = field<int64_t>(footer, 25);
    const auto index = read(indexOffset, field<int64_t>(footer, 33));
    size_t pos = 0;
    name(index, pos);
    pos += 12;
    const int pathHash = field(index, pos);
    if (pathHash == 1) pos += 36;
    else if (pathHash != 0) throw InvalidPak{};
    if (field(index, pos + 4) != 1) throw InvalidPak{};
    const auto dir = read(field<int64_t>(index, pos + 8), field<int64_t>(index, pos + 16));
    const size_t length = field<uint32_t>(index, pos + 44);
    if (length > index.size() - (pos + 48)) throw InvalidPak{};
    const auto entries = View(index).substr(pos + 48, length);
    size_t p = 4;
    for (int folders = field(dir, 0); folders > 0; --folders) {
        const auto folder = name(dir, p);
        int files = field(dir, p);
        p += 4;
        if (files < 0 || size_t(files) > (dir.size() - p) / 8) throw InvalidPak{};
        for (; files > 0; --files) {
            const auto filename = name(dir, p);
            const int entry = field(dir, p);
            p += 4;
            if (folder != "QueensDomain/Content/RuinsLevel/Maps/" || filename != "Ruins_Level_00.uexp")
                continue;
            if (entry < 0 || field<uint32_t>(entries, entry) != 0xe0000000u) throw InvalidPak{};
            const auto offset = field<uint32_t>(entries, entry + 4);
            const auto bytes = field<uint32_t>(entries, entry + 8);
            // A stale directory must not make us scan another file or index bytes as navigation data.
            const auto header = read(offset, 53);
            if (int64_t(offset) + 53 + bytes > indexOffset || field<int64_t>(header, 8) != bytes ||
                field<int64_t>(header, 16) != bytes || field(header, 24) != 0 || header[48])
                throw InvalidPak{};
            return read(int64_t(offset) + 53, bytes);
        }
    }
    throw InvalidPak{};
}
}

bool Terrain::load(const std::filesystem::path& pak) noexcept {
    try {
        const auto data = level(pak);
        decltype(tiles) result;
        size_t triangles = 0;
        for (size_t t = 0; (t = data.find("VAND", t)) != std::string::npos; ) {
            if (field(data, t + 4) != 7 || field<float>(data, t + 64) != 36) {
                t += 4;
                continue;
            }
            const int x = field(data, t + 12), y = field(data, t + 8);
            const int polygons = field(data, t + 24), vertices = field(data, t + 28);
            const int ground = field(data, t + 56);
            if (x < -400 || x >= 400 || y < -400 || y >= 400 ||
                vertices < 3 || vertices > 65535 || ground < 1 || polygons < ground || polygons > 65535)
                throw InvalidPak{};
            const size_t base = t + 116, faces = base + 12 * vertices;
            t = faces + 32 * polygons;
            if (t > data.size()) throw InvalidPak{};
            // Recast tile Y runs opposite to map X. Ignore off-mesh links beyond the ground faces.
            auto& bucket = result[{-x - 1, y}];
            for (int i = 0; i < ground; ++i) {
                const size_t q = faces + 32 * i;
                const int count = data[q + 30];
                if (count < 3 || count > 6 || (triangles += count - 2) > 1000000) throw InvalidPak{};
                Point v[6];
                for (int j = 0; j < count; ++j) {
                    const auto k = field<uint16_t>(data, q + 4 + 2 * j);
                    if (k >= vertices) throw InvalidPak{};
                    const size_t p = base + 12 * k;
                    const Point point{-field<float>(data, p + 8) * .01f, field<float>(data, p) * .01f,
                                      field<float>(data, p + 4) * .01f};
                    if (!(std::abs(point.x + x * 10.0f + 5) <= 5.001f &&
                          std::abs(point.y - y * 10.0f - 5) <= 5.001f && std::abs(point.z) < 4000))
                        throw InvalidPak{};
                    v[j] = point;
                }
                for (int j = 2; j < count; ++j) bucket.push_back({v[0], v[j - 1], v[j]});
            }
        }
        if (result.empty()) return false;
        tiles.swap(result);
        return true;
    } catch (...) {
        return false;
    }
}

}
