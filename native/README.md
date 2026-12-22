# QueensMapNative 游戏内地图

这个分支用 UE4SS C++ 模组在游戏 HUD 上画地图。原型只需要 `dlls/main.dll` 和 UE4SS，不会启动 QueensMap.exe，也不需要 Lua 脚本或命名管道。根目录的 `build.ps1` 仍用于构建 EXE 版。

## 目前能看到什么

小地图以玩家为中心，北向朝上，半径 45 米。金色箭头跟随视角，绿色足迹保留 10 秒。浅色表示脚下附近的可走地面，暗色表示有高度差的路。地形来自本机游戏包的导航网格，按相对高度分色。地图不会读写玩家的存档和设置。

| 按键 | 操作 |
| --- | --- |
| M | 在右上角小地图和屏幕中央的放大地图之间切换 |
| 小键盘 + / − | 调整放大地图的半径，可选 45、90、180 米 |
| Esc | 收起放大地图，游戏也可能响应这个按键 |
| F8 | 隐藏或恢复地图 |

放大地图仍以玩家为中心。拖动选点、寻路、精细分层、3D 透视、NPC 和物品标记、拾取进度、长期足迹尚未移植。已用本机游戏包验证地形读取，用模拟 HUD 检查回调。实际游戏里的图层遮挡、输入冲突和帧率还需要验证。

## 构建

目标环境为 Windows x64、游戏 1.01.08a、UE 4.27 和 UE4SS 实验版 `fc089fb5`。使用 Visual Studio 2022 的 MSVC x64 工具链、Windows SDK、CMake 3.22 或更高版本和 Ninja。解压 [UE4SS 对应提交的源码 ZIP](https://github.com/UE4SS-RE/RE-UE4SS/archive/fc089fb50b2629513ed8bb2786c0c9ea26ba40b7.zip)，保留原始行尾，另备同版本的游戏用 `UE4SS.dll`。无需编译 UE4SS 或下载其私有子模块。

在 Visual Studio 的 x64 开发者 PowerShell 中进入仓库根目录。以下路径请换成本机路径。

```powershell
cmake -S native -B .cache/native -G Ninja -DCMAKE_BUILD_TYPE=Release `
  "-DUE4SS_SOURCE=D:/src/RE-UE4SS-fc089fb5" `
  "-DUE4SS_DLL=D:/Games/QueensDomain/QueensDomain/Binaries/Win64/ue4ss/UE4SS.dll"
cmake --build .cache/native
```

构建会核对加载器和基类头文件的 SHA-256，根据加载器导出表生成导入库。C++ 接口与版本有关，换用其他 UE4SS 版本前需要重新核对 `UE4SS.hpp` 中的类型布局和函数签名。不要把生成的 DLL 混用到其他加载器版本。

## 切换测试版

退出游戏和地图后，在游戏的 `Win64/ue4ss/Mods` 下操作。先备份 `mods.txt` 和原有模组。

1. 把旧版 `QueensMap` 文件夹移到 Mods 目录外暂存，将 `mods.txt` 中的 `QueensMap : 1` 改为 `QueensMap : 0`。只改这一行可能仍会由 `enabled.txt` 启动旧版。
2. 把生成的 `.cache/native/main.dll` 放到 `QueensMapNative/dlls/main.dll`，在 `mods.txt` 添加 `QueensMapNative : 1`。不要同时启用两个地图。
3. 重启游戏。要恢复稳定版，退出游戏，移出 `QueensMapNative`，放回旧版目录并恢复原来的模组启用项。

## 运行方式

后台线程读取导航网格，按玩家位置查询附近地块并裁剪到圆形范围。视野发生变化时，后台最多每 50 毫秒生成一次地形。游戏线程只在 [ReceiveDrawHUD](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/AHUD/ReceiveDrawHUD) 期间取得当前画布，合并地形、足迹和箭头，再交给 [Canvas](https://dev.epicgames.com/documentation/en-us/unreal-engine/python-api/class/Canvas?application_version=4.27) 绘制。游戏对象和画布都留在游戏线程。
