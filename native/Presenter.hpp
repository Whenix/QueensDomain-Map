#pragma once
#include "Worker.hpp"
#include "UE4SS.hpp"
#include <deque>
#include <optional>

namespace qm {
class Presenter {
    using Object = RC::Unreal::UObject;
    using Function = RC::Unreal::UFunction;
    using Weak = RC::Unreal::FWeakObjectPtr;
    struct Cached {
        std::shared_ptr<const Tile> tile;
        std::optional<Weak> texture;
        bool preview{};
    };
    struct Allocation { Weak texture; size_t bytes; };
    std::vector<Cached> cache;
    std::deque<Allocation> allocated;
    size_t bytes{};
    uint64_t lastUpload{},lastMotion{};
    uint32_t generation{};
    int cachedWidth{},cachedHeight{};
    Object* library;
    Function* importTexture;
    Function* draw;
    bool failed{};
    Object* upload(Object* hud,const std::vector<uint8_t>& png);
public:
    Presenter(Object* lib, Function* importer, Function* triangles);
    bool valid() const;
    bool importFailed() const { return failed; }
    bool present(Object* hud,Object* canvas,int width,int height,const Surface& surface,uint64_t now);
};
}
