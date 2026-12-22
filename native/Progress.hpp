#pragma once

#include <array>
#include <cstdint>
#include <map>
#include <span>
#include <string>
#include <vector>

namespace RC::Unreal { class UObject; }

namespace qm {

struct LiveSample {
    int slot = -2; // -2 no save, -1 provisional save
    uint32_t generation = 0;
    bool dekanima = false;
    uint64_t updated = 0;
    // Watch order. 0 and 1 override disk, 2 is an unavailable optional key.
    std::vector<uint8_t> flags;
};

class LiveProgress {
    using Guid = std::array<uint8_t,16>;
    std::map<Guid,size_t> actors;
    std::map<std::wstring,size_t> names;
    LiveSample state;
    uintptr_t saveKey = 0, pawnKey = 0;
    uint64_t nextSample = 0, nextFlags = 0, nextTerrain = 0;
    int prevCount = -1, skips = 0;

    void clearFlags() noexcept;
    void read(RC::Unreal::UObject* save, uint64_t now, bool consent);
public:
    // Game thread only. Invalid or empty subscriptions also discard old flags.
    bool watch(std::span<const std::string> keys);
    void reset() noexcept;
    bool due(RC::Unreal::UObject* pawn,uint64_t now) const noexcept {
        return reinterpret_cast<uintptr_t>(pawn)!=pawnKey || now>=nextSample;
    }
    const LiveSample& sample(RC::Unreal::UObject* pawn, uint64_t nowMs, bool consent) noexcept;
};

}
