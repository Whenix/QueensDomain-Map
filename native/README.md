# QueensMapNative 游戏内地图

开发版 `1.6.2-dev.4` 在游戏 HUD 上显示地图。UE4SS 加载 `main.dll`，它再从同一目录加载 `QueensMapCore.dll`。两个 DLL 必须配套使用。运行时无需启动 QueensMap.exe，也不需要地图的 Lua 脚本、命名管道或更新工具。

## 地图操作

| 操作 | 效果 |
| --- | --- |
| M | 展开大地图或回到右上角小地图 |
| Esc | 取消正在进行的选择或收起大地图 |
| 逗号 | 切换 2D 和 3D。在小地图上操作只切换小地图。在 2D 大地图左侧可以改键 |
| F8 | 隐藏或恢复地图。若把切换视图改成 F8，优先切换视图 |
| 左键单击、右键单击 | 选中目的地寻路、清除路线 |
| Ctrl + 左键 | 添加或移除手动标记 |
| Shift + 左键 | 在 2D 地图预览回廊另一端 |
| 左键拖动、右键拖动 | 平移地图、旋转 3D 视角 |
| 滚轮、小键盘 + 或 − | 缩放地图 |
| Shift + 滚轮 | 调整 3D 地图的显示高度上限 |

2D 大地图可以定位晶石碑和飞翼祭坛，切换本层、自动分层和全游戏地图，也可以拖动深度范围。窗口较矮时，把鼠标移到左侧面板上滚动即可看到下方选项。3D 地图可调整显示半径、深度和通道透视。

## 本次游玩保留哪些内容

- 默认显示最近 10 秒的足迹。勾选「延长本局足迹」可显示最近 2 公里，传送不计距离。足迹和手动标记在大小地图、2D 和 3D 视图间共用。切档、重新读档或退出时清空。
- 快捷键、足迹长度、物品筛选和「小地图不剧透」等偏好在本次运行期间有效。重新启动后恢复默认。每次启动后首次开启 NPC 和物品提示，都要在地图里确认两次。
- 地图从本机游戏包读取地形，从游戏状态和存档读取进度。不会修改游戏存档，也不会读取、改写或删除旧版在 `%LOCALAPPDATA%\QueensMap` 下的记录。

## 切换到 DLL 版

先退出游戏和旧地图，备份 `Win64/ue4ss/Mods/mods.txt` 和原有地图目录。以下路径相对于 `QueensDomain/Binaries/Win64/ue4ss/Mods`。

1. 将旧版 `QueensMap` 目录移到 `Mods` 外暂存，把 `mods.txt` 中原有的 `QueensMap : 1` 改为 `QueensMap : 0`。旧目录中的 `enabled.txt` 也可能启用旧版。
2. 将同一次构建的两个 DLL 放入 `QueensMapNative/dlls/`，在 `mods.txt` 中设置 `QueensMapNative : 1`。每次只启用一个地图版本。
3. 完整重启游戏。更换 DLL 时也要先退出游戏，热重载无法替换已经载入的地图核心。

要恢复稳定版，退出游戏，移出 `QueensMapNative`，放回原有的 `QueensMap` 目录并恢复备份的启用配置。

## 构建

目标环境为 Windows x64、游戏 1.01.08a、UE 4.27 和 UE4SS 实验版 `fc089fb5`。准备支持 C++20 的 MSVC x64 工具链、Windows SDK、CMake 3.22 或更高版本、Ninja 和 .NET 10 SDK。首次构建需要从 NuGet 还原 NativeAOT 编译器和 System.Drawing.Common 等依赖。

解压 [UE4SS 对应提交的源码 ZIP](https://github.com/UE4SS-RE/RE-UE4SS/archive/fc089fb50b2629513ed8bb2786c0c9ea26ba40b7.zip)，保留原始行尾，另备同版本的游戏用 `UE4SS.dll`。无需编译 UE4SS 或下载其私有子模块。

在 Visual Studio 的 x64 开发者 PowerShell 中进入仓库根目录，将下面的路径换成本机路径。

```powershell
cmake -S native -B .cache/native -G Ninja -DCMAKE_BUILD_TYPE=Release `
  "-DUE4SS_SOURCE=D:/src/RE-UE4SS-fc089fb5" `
  "-DUE4SS_DLL=D:/Games/QueensDomain/QueensDomain/Binaries/Win64/ue4ss/UE4SS.dll"
cmake --build .cache/native
```

取用 `.cache/native/main.dll` 和 `.cache/native/QueensMapCore.dll`。仓库根目录的 `build.ps1` 用于构建 EXE 版。

构建时会核对加载器和基类头文件的 SHA-256，再根据加载器导出表生成导入库。更换 UE4SS 版本前需重新核对 `UE4SS.hpp` 的类型布局和函数签名。

## 渲染和验证范围

游戏线程在 [ReceiveDrawHUD](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/AHUD/ReceiveDrawHUD) 中采样角色和进度。后台线程使用 NativeAOT 编译的地图核心完成寻路和绘图，将变化的图块在内存中编码为每通道 8 位的 PNG。游戏线程通过 [RenderingLibrary](https://dev.epicgames.com/documentation/en-us/unreal-engine/python-api/class/RenderingLibrary?application_version=4.27) 导入纹理，再用 [Canvas](https://dev.epicgames.com/documentation/en-us/unreal-engine/python-api/class/Canvas?application_version=4.27) 绘制。

如果进入存档后仍没有小地图，可在 `ue4ss/UE4SS.log` 中搜索 `[QueensMapNative]`。`Player detected` 表示已检测到角色，`First HUD frame submitted` 表示首帧已经交给游戏绘制。出现 `PNG import failed` 时，地图会释放输入，半秒后重试。日志不包含位置、足迹、手动标记或偏好。

大地图按窗口比例缩放，绘制分辨率最高为 1920 × 1080。连续拖动时会临时降低预览分辨率，停下后恢复清晰。若引擎迟迟没有回收旧纹理，地图会降低刷新频率，达到上限时可能暂时收起或隐藏，等回收后再恢复绘制。

已用本机游戏包、隔离桌面和模拟 HUD 验证地图操作、切档、内存状态与纹理回收。游戏内的图层遮挡、输入冲突、稳定性和帧率仍待实机验证。
