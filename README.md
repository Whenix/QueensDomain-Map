# QueensMap · 女王魔域地图

在《女王魔域》里按 **M** 打开可拖动的大地图，再按一次回到右上角的小地图。地图显示角色朝向、附近楼层、升降机和走过的路。

**[下载 QueensMap-1.3.0.zip](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.0/QueensMap-1.3.0.zip)**　·　[安装和操作](使用说明.md)　·　[从源码构建](构建.md)　·　[性能测试与已知限制](审查记录.md)

![右上角小地图，金色箭头指示角色朝向](小地图预览.png)

## 安装

只下载上面的 ZIP。解压后打开“运行库”，依次双击里面的两个安装程序，提示已安装或有更新版本就跳过。

1. 退出游戏。在 Steam 库里右键《女王魔域》，点“管理” → “浏览本地文件”，打开 `QueensDomain\Binaries\Win64`。
2. 第一次装模组，把压缩包解压后 `Win64` 里的 `dwmapi.dll` 和 `ue4ss` 文件夹复制到这里。遇到同名文件请先取消，按[已有模组的安装步骤](使用说明.md#安装)操作。
3. 启动游戏并读档，按 **M** 打开地图。

**已有 UE4SS 或更新地图** 时，只复制包内 `Win64\ue4ss\Mods\QueensMap` 文件夹到游戏的 `ue4ss\Mods` 下。先把旧版 QueensMap 移到 Mods 之外备份，保留已有的加载器、其他模组和配置。

安装包内有 UE4SS 脚本和独立的 Windows 绘图程序。脚本启动 `QueensMap.exe`，通过本机管道发送角色位置、朝向和菜单状态。开启物品提示后，脚本还会同步地图物品的拾取状态。地图程序从本机已安装的游戏读取地图，运行时不联网。模组不会改写游戏资源和游戏存档。

## 走过的路和隐藏提示

NPC 图标代表可能出现的位置，是否在场取决于剧情。

![默认大地图，隐藏 NPC 和物品](大地图预览.png)

测试使用 Steam 版 1.01.08a。

QueensMap 采用 [MIT 许可证](LICENSE)。分享包已附 [UE4SS](https://github.com/UE4SS-RE/RE-UE4SS)、[.NET Framework 4.8](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)，请自行安装游戏。
