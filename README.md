# QueensMap · 女王魔域地图

在《女王魔域》里按 **M** 打开可拖动的大地图，再按一次回到右上角的小地图。地图显示角色朝向、附近楼层、升降机和走过的路。

**[下载 Windows 版 Mod](https://github.com/Whenix/QueensDomain-Map/releases/latest)**　·　[安装和操作](使用说明.md)　·　[从源码构建](构建.md)　·　[性能测试与已知限制](审查记录.md)

![右上角小地图，金色箭头指示角色朝向](小地图预览.png)

## 第一次安装

1. 退出游戏。准备 64 位 Windows、.NET Framework 4.8 和 [UE4SS](https://github.com/UE4SS-RE/RE-UE4SS/releases/tag/experimental-latest)。推荐使用无边框窗口。
2. 解压 [QueensMap-UE4SS-1.2.1.zip](https://github.com/Whenix/QueensDomain-Map/releases/download/v1.2.1/QueensMap-UE4SS-1.2.1.zip)，把整个 `QueensMap` 文件夹放到游戏目录下的 `QueensDomain\Binaries\Win64\ue4ss\Mods\`。保留原有模组和 `shared\UEHelpers`。
3. 在 UE4SS 的 `Mods\mods.txt` 里确认有一行 `QueensMap : 1`。不要替换其他模组的配置。启动游戏并读档。

安装包内有 UE4SS 脚本和独立的 Windows 绘图程序。脚本启动 `QueensMap.exe`，通过本机管道发送角色位置、朝向和菜单状态。开启物品提示后，脚本还会同步地图物品的拾取状态。地图程序从本机已安装的游戏读取地图，运行时不联网。模组不会改写游戏资源和游戏存档。

## 走过的路和隐藏提示

默认只显示最近 10 秒的足迹。勾选 **开启足迹保留** 后，长期记录会按存档分开保存。随时可以关闭，之前保存的足迹和手动标记都会留下。

NPC 和物品提示默认关闭。首次开启需要确认两次，之后本机会记住总开关和所选分类。可以单独选择 NPC、宝箱与暗格，以及六类散落物品。NPC 图标代表可能出现的位置，是否在场取决于剧情。

![默认大地图，隐藏 NPC 和物品](大地图预览.png)

地面颜色依据关卡材质绘制，接近当前高度的路面保持原色。按 **Alt + L** 在自动分层和查看本层之间切换。测试使用 Steam 版 1.01.08a。游戏更新后如遇异常，请提供游戏版本、UE4SS 版本和故障现象，避免上传存档或个人轨迹。

项目采用 [MIT 许可证](LICENSE)。游戏和 UE4SS 需要另行安装。
