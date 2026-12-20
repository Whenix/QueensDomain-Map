# QueensMap · 女王魔域地图

在《女王魔域》里按 **M** 打开可拖动的大地图，再按一次回到右上角的小地图。地图显示角色朝向、附近楼层、升降机和走过的路。

| 下载 | 适合谁 |
| --- | --- |
| **[全整合版 1.3.1](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.1/QueensMap-1.3.1.zip)**（约 149 MB） | 第一次安装，或不确定电脑上有没有装过运行库的玩家 |
| **[仅插件版 1.3.1](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.1/QueensMap-1.3.1-Plugin.zip)**（约 87 KB） | 已装好 UE4SS 和运行库，或想给旧版补上更新工具的玩家 |

两个安装包都带有 **一键安装.cmd** 和 **一键更新.cmd**，选一个下载即可。

[安装和操作](使用说明.md)　·　[一键更新](#一键更新)　·　[技术架构](#技术架构)　·　[从源码构建](构建.md)

![右上角小地图，金色箭头指示角色朝向](小地图预览.png)

## 安装

1. 退出游戏，右键点击下载的 ZIP，选择“全部解压”。
2. 首次使用全整合版时，打开“运行库”，依次安装两个程序。提示已安装就跳过。
3. 双击 **一键安装.cmd**，确认游戏目录。如果没有自动找到，选择 Steam 里“管理” → “浏览本地文件”打开的目录。
4. 启动游戏并读档，按 **M** 打开地图。

安装程序会保留已有的 UE4SS 和其他模组。需要替换的文件会备份到游戏的 `Win64\QueensMap-backups`。

也可以[手动安装](使用说明.md#手动安装)。如果系统询问文件覆盖，请自行做好文件备份。

地图在本机运行，游戏过程中无需联网。模组不会改写游戏资源和游戏存档。

## 一键更新

旧安装包里找不到 **一键更新.cmd** 时，下载上面的仅插件版，右键点击 ZIP，选择“全部解压”。

1. 退出游戏和 QueensMap，双击解压目录里的 **一键更新.cmd**。
2. 确认游戏目录。路径正确就点“是”，点“否”可以手动选择。
3. 看到“已更新到”或“已是最新版本”后，就可以启动游戏了。

**保留解压后的文件夹。** 下次退出游戏后，直接双击里面的 **一键更新.cmd**。请把它和 `Install.ps1` 放在一起。

脚本只在双击时连接 GitHub。发现新正式版后，它会下载仅插件版，校验通过后把旧文件备份到 `Win64\QueensMap-backups`，再更新地图程序和脚本。设置、足迹、标记和其他模组都会保留。

## 走过的路和隐藏提示

NPC 图标代表可能出现的位置，是否在场取决于剧情。

![默认大地图，隐藏 NPC 和物品](大地图预览.png)

适配 Steam 版 1.01.08a。游戏更新后的排查方法见[使用说明](使用说明.md#游戏更新后)。

## 技术架构

下面介绍 `main` 分支的实现。下载区提供的是 [1.3.1 正式版](https://github.com/Whenix/QueensDomain-Map/releases/tag/v1.3.1)，后续的分层和绘制优化还在开发中。

```mermaid
flowchart LR
    Lua["游戏内的 UE4SS 脚本"] -->|本机命名管道| Session["角色状态与存档匹配"]
    Pak["本机游戏包 .pak"] --> World["导航网格、地表与地标"]
    World --> Route["A* 寻路"]
    Session --> Route
    World --> Draw["分层与绘制"]
    Session --> Draw
    Route --> Draw
    Draw --> Mini["小地图"]
    Draw --> Large["大地图"]
```

### 游戏和地图怎样通信

[Lua 脚本](Mods/QueensMap/scripts/main.lua)在游戏里启动独立的 Windows 程序 `QueensMap.exe`。[接收端](src/Player.cs)先核对管道另一端的游戏进程 ID，再读取角色位置、朝向、菜单状态和存档槽位。开启物品提示后，脚本还会同步拾取状态。

[MapSession](src/MapSession.cs) 在后台核对存档，切换角色或读档时丢弃上一轮未返回的结果。归属未确认时，地图先单独保存[足迹和标记](src/TrailStore.cs)。传送时，[足迹](src/Trail.cs)会在起点和落点之间断开，避免画出一条穿墙的直线。

### 道路、楼层和寻路

[WorldLoader](src/WorldLoader.cs) 从本机游戏包读取[导航网格](src/Navigation.cs)、[地表材质](src/Surfaces.cs)和地标。[Route](src/Route.cs) 用 A* 搜索可通行的相邻网格，沿公共边生成路线。绘图用的水面和装饰面不参与寻路。

有一条传送回廊的两端相差约 60 米。若把脚下往上 12 米以外的地形全部裁掉，落地后就看不到来路了。[Floors](src/Floors.cs) 用附近相连的道路确定本层取景范围。[DepthRange](src/DepthRange.cs) 结合[水面数据](src/Water.cs)计算自动显示的高度范围。绘制时，高差大的地形先画，当前楼层最后画。道路重叠时，靠近当前楼层的路盖在上面，旁边没被遮住的路仍然可见。

### 按 M、缩放和拖动时重画什么

| 操作 | 绘制过程 |
| --- | --- |
| 按 M 展开或收起 | [两个窗口](src/App.cs)共用世界数据和角色状态，各自保留中心、比例尺和底图缓存。再次展开时，只要视角和图层仍符合缓存条件，就能沿用上次的底图。 |
| 拖动 | [MapArt](src/MapArt.cs) 在视口外多画一圈地形。移动量落在这圈余量内时，直接平移底图。越界后重新绘制，把余量扩到 96 像素。 |
| 滚轮缩放或调整高度 | 比例尺或显示范围变化后，按新视角重新投影地形。路线、地标和角色箭头单独叠加。开启足迹保留且超过 2,048 个采样点时，大地图把已有足迹画进底图，再补画新增的线段。 |

[World](src/World.cs) 按原始顺序把地形面分批，预先算好每批的边界。广角下，绘图程序能整批跳过视野外的地形，同时保留同一高度下的遮挡顺序。

海面和街道的绘制开销相差很大。[MapArt](src/MapArt.cs) 根据各行预计可见的地形面数量，把画面横向分成最多四个区域并行绘制。每个区域都有独立的缓冲区。[TerrainInk](src/TerrainInk.cs) 先在整幅图的坐标系里把顶点取整，再减去区域的纵向偏移，避免拼接处错开一个像素。最后用 Windows GDI 的 `GradientFill` 批量填充三角形，再合成底图。

## 许可与依赖

QueensMap 采用 [MIT 许可证](LICENSE)。全整合版已附 [UE4SS](https://github.com/UE4SS-RE/RE-UE4SS)、[.NET Framework 4.8](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)，请自行安装游戏。
