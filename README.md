# QueensMap · 女王魔域地图

在《女王魔域》里按 **M** 打开可拖动的大地图，再按一次回到右上角的小地图。地图显示角色朝向、附近楼层、升降机和走过的路。

| 下载 | 适合谁 |
| --- | --- |
| **[全整合版 1.3.1](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.1/QueensMap-1.3.1.zip)**（约 149 MB） | 第一次安装，或不确定电脑上有没有装过运行库的玩家 |
| **[仅插件版 1.3.1](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.1/QueensMap-1.3.1-Plugin.zip)**（约 85 KB） | 已装好 UE4SS 和运行库，只想添加地图的玩家 |
| **[一键更新包](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.1/QueensMap-Updater.zip)**（约 6.4 KB） | 已经装过 QueensMap 的玩家。[查看更新步骤](#一键更新) |

[安装和操作](使用说明.md)　·　[从源码构建](构建.md)

![右上角小地图，金色箭头指示角色朝向](小地图预览.png)

## 安装

1. 退出游戏，右键点击下载的 ZIP，选择“全部解压”。
2. 首次使用全整合版时，打开“运行库”，依次安装两个程序。提示已安装就跳过。
3. 双击 **一键安装.cmd**，确认游戏目录。如果没有自动找到，选择 Steam 里“管理” → “浏览本地文件”打开的目录。
4. 启动游戏并读档，按 **M** 打开地图。

安装程序会保留已有的 UE4SS 和其他模组。需要替换的文件会备份到游戏的 `Win64\QueensMap-backups`。

也可以[手动安装](使用说明.md#手动安装)。如果系统询问文件覆盖，请自行做好文件备份。

安装包内有 UE4SS 脚本和独立的 Windows 绘图程序。脚本启动 `QueensMap.exe`，通过本机管道发送角色位置、朝向和菜单状态。开启物品提示后，脚本还会同步地图物品的拾取状态。地图程序从本机已安装的游戏读取地图，运行时不联网。模组不会改写游戏资源和游戏存档。

## 一键更新

1. 第一次更新时，下载[一键更新包](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.3.1/QueensMap-Updater.zip)，右键点击 ZIP，选择“全部解压”。
2. 退出游戏和 QueensMap，双击解压后的 **一键更新.cmd**。游戏目录正确就点“是”，点“否”可以手动选择。
3. 看到“已更新到”或“已是最新版本”后，就可以启动游戏了。

**保留解压后的文件夹。** 下次退出游戏后，直接双击里面的 **一键更新.cmd**。请把它和 `Install.ps1` 放在一起。

脚本只在双击时连接 GitHub。发现新正式版后，它会下载仅插件版，校验通过后把旧文件备份到 `Win64\QueensMap-backups`，再更新地图程序和脚本。设置、足迹、标记和其他模组都会保留。

## 走过的路和隐藏提示

NPC 图标代表可能出现的位置，是否在场取决于剧情。

![默认大地图，隐藏 NPC 和物品](大地图预览.png)

适配 Steam 版 1.01.08a。游戏更新后的排查方法见[使用说明](使用说明.md#游戏更新后)。

QueensMap 采用 [MIT 许可证](LICENSE)。全整合版已附 [UE4SS](https://github.com/UE4SS-RE/RE-UE4SS)、[.NET Framework 4.8](https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)，请自行安装游戏。
