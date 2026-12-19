# QueensMap · 女王魔域地图

在《女王魔域》里按 **M** 打开可拖动的大地图，再按一次回到右上角的小地图。地图显示角色朝向、附近楼层、升降机和走过的路。

| 下载 1.3.0，任选一个 | 适合谁 |
| --- | --- |
| **[全整合版](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.0/QueensMap-1.3.0.zip)**（约 149 MB） | 第一次安装，或不确定电脑上有没有装过运行库的玩家 |
| **[仅插件版](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.0/QueensMap-1.3.0-Plugin.zip)**（约 64 KB） | 已装好 UE4SS 和运行库，只想添加或更新地图的玩家 |

[安装和操作](使用说明.md)　·　[从源码构建](构建.md)

![右上角小地图，金色箭头指示角色朝向](小地图预览.png)

## 安装

退出游戏，解压下载的 ZIP。在 Steam 库里右键《女王魔域》，点“管理” → “浏览本地文件”，打开 `QueensDomain\Binaries\Win64`。

- **全整合版**　打开解压后的“运行库”，依次双击两个安装程序，提示已安装就跳过。首次安装把解压后 `Win64` 里的 `dwmapi.dll` 和 `ue4ss` 复制到游戏的 `Win64`。已有 UE4SS 时，只取包内 `Win64\ue4ss\Mods\QueensMap`，按下面的方法安装。
- **仅插件版**　将解压得到的 `QueensMap` 文件夹复制到游戏的 `Win64\ue4ss\Mods`。更新前先把旧版 `QueensMap` 移到 `Mods` 之外备份，保留原有的加载器、配置和其他模组。

启动游戏并读档，按 **M** 打开地图。遇到同名文件请先取消，查看[详细安装步骤](使用说明.md#安装)。

安装包内有 UE4SS 脚本和独立的 Windows 绘图程序。脚本启动 `QueensMap.exe`，通过本机管道发送角色位置、朝向和菜单状态。开启物品提示后，脚本还会同步地图物品的拾取状态。地图程序从本机已安装的游戏读取地图，运行时不联网。模组不会改写游戏资源和游戏存档。

## 走过的路和隐藏提示

NPC 图标代表可能出现的位置，是否在场取决于剧情。

![默认大地图，隐藏 NPC 和物品](大地图预览.png)

测试使用 Steam 版 1.01.08a。

QueensMap 采用 [MIT 许可证](LICENSE)。全整合版已附 [UE4SS](https://github.com/UE4SS-RE/RE-UE4SS)、[.NET Framework 4.8](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)，请自行安装游戏。
