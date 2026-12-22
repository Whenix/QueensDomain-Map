#pragma once

#include "Core.hpp"
#include <condition_variable>
#include <filesystem>
#include <memory>
#include <mutex>
#include <thread>
#include <string>

namespace qm {

struct Tile {
    int x, y, width, height;
    std::vector<uint32_t> pixels;
    std::vector<uint8_t> png,preview;
    size_t textureBytes(bool reduced=false) const {
        return reduced ? size_t((width+3)/4)*((height+3)/4)*4 : size_t(width)*height*4;
    }
};
struct Surface {
    int width{}, height{}, shortcut{0xbc};
    int viewportWidth{}, viewportHeight{};
    bool expanded{}, visible{};
    uint32_t generation{}, subscription{};
    std::shared_ptr<const std::vector<std::string>> keys;
    std::vector<std::shared_ptr<const Tile>> tiles;
    uint64_t heartbeat{};
};

// This mailbox keeps the newest pose, but preserves the order of clicks.
class Worker {
    std::mutex lock;
    std::condition_variable changed;
    bool pending=false, closing=false;
    Sample latest{};
    uint64_t received{};
    std::vector<InputEvent> input;
    std::vector<uint8_t> flags;
    std::shared_ptr<const Surface> published;
    std::thread worker;
    void run(const std::filesystem::path& pak) noexcept;
public:
    explicit Worker(const std::filesystem::path& pak);
    ~Worker();
    std::shared_ptr<const Surface> update(const Sample&,const std::vector<InputEvent>&,
                                          const std::vector<uint8_t>&);
};
}
