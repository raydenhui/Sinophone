# Sinophone

[English](README.en.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.md)

一个 [Dalamud](https://github.com/goatcorp/Dalamud) 插件，为 **Final Fantasy XIV（FFXIV / FF14）**国际服显示游戏文字的官方简体（CN／简中）或繁体（TC／繁中）中文翻译（中文化／汉化）。涵盖：

- 剧情对话由游戏自己的表格页面提供，或显示在覆盖窗口／原生文字中。
- 过场字幕在字幕栏上方显示，或直接写入游戏本身的字幕栏。
- 战斗台词：首领、副本旁白或任务 NPC 在画面顶部显示的大字。
- NPC 头上的对话气泡。
- 选择对话框，例如是/否、选项列表和图标选项。
- NPC 和物体上方的姓名板。
- 物品提示中的物品名称。

所有 16 个组件按“剧情与对话”、“名称与世界”、“系统与界面”（含覆盖剩余表格的“其他”）分为三大类，集中在**组件**分区中，提供 4 组快速预设方案、大类批量模式切换（完全原生、兼容原生、覆盖窗口、关闭），以及名称、物品、技能与地名的**显示英文**开关。

覆盖窗口不需要字体模组：它由插件自行绘制，并从 Windows 加载中文字体。只有原生模式需要中文字体，因为它会把中文写入游戏本身的窗口（见[字体设置](#字体设置)）。

## 游戏语言支持

游戏客户端可以使用 **英文、日文、德文或法文**，翻译一律为中文。

工作表文字、名称、物品名称与过场字幕都以游戏自己的数据行 ID 比对，因此在任何客户端语言下都能运作。任务脚本台词在游戏提供 ID 时会用 ID 比对；没有 ID 时，仍以英文脚本导出作为比对依据，所以日文、德文或法文客户端可能漏掉该行。选择对话框有少数数值是以英文或日文的格式从画面上读取，因此德文或法文的提示也可能保持原文。

设置窗口是独立的。它跟随 Dalamud 自己的界面语言，并提供英文、简体中文、繁体中文和日文。如果想让设置窗口使用其他语言，可以在插件设置中更改。

## 兼容性

覆盖窗口和原生文字模式保留游戏原始表格数据，因此其他插件仍会读到游戏自己的文字。原生页面模式会替换游戏的表格页面，其他插件读取这些表格时会看到中文。第一版设置会让敏感界面、名称、物品、技能和地图保持文字或覆盖窗口。脚本页面的兼容模式会在剧情覆盖率验证后加入。

## 需求

- Dalamud API 15（`Dalamud.NET.SDK/15.0.0`）
- .NET 10（`net10.0-windows7.0`）
- 可选：原生模式需要的中文字体（见[字体设置](#字体设置)）

## 安装

Sinophone 不在 Dalamud 官方插件列表中。请把它加入自定义插件源：

1. 打开 Dalamud 设置（`/xlsettings`），前往 **Experimental** → **Custom Plugin Repositories**。
2. 加入 `https://raw.githubusercontent.com/raydenhui/Sinophone/main/pluginmaster.json` 并保存。
3. 打开插件安装器，搜索 **Sinophone** 并安装。

首次加载时会打开设置向导。它会询问语言、字体选择、中文来源和四组预设之一：**全中文**、**兼容模式（剧情与名称）**、**仅看剧情（精简）**或**仅覆盖窗口（无需字体模组）**。默认是**兼容模式**。所有预设都需要官方 CN/TC 游戏数据，因此向导会下载这些数据（约 60 MB）并在后台建立索引。若下载失败，运行 `/sinophone` 并点击 **Download / update data**。

## 字体设置

覆盖窗口不需要这一步：它会从 Windows 加载中文字体（或使用插件设置中的字体路径）。以下设置只给原生模式使用：原生模式会把翻译写入游戏本身的窗口，需要游戏自己画出中文。

游戏的字体文件没有中文字形，因此要用覆盖所有游戏内文字字体表的字体包替换。

### Sinophone 中文字体包（推荐）

插件可以下载以 Source Han Sans 制成的字体包；Source Han Sans 采用 SIL 开放字体许可证。打开设置侧边栏中的 **“游戏字体”**，点击 **“下载 Sinophone 中文字体”**。单个字体包同时覆盖简体和繁体中文，涵盖对话、窗口标题、分页标签、名称和提示文字。字体包会下载一次到插件文件夹，并像其他字体包一样供选择；重新启动游戏即可应用。字体包内附许可证。

### 其他字体包（AtmoOmen/FFXIVFonts）

你也可以通过 TexTools、Penumbra 或插件的内置字体替换（见下文）使用自己的 `.ttmp2` 字体包。

[AtmoOmen/FFXIVFonts](https://github.com/AtmoOmen/FFXIVFonts) 的字体包在国际服上有两个限制：

- 只有四个文件夹提供 `(Global)` 版本（`FangZhengHeiTi Bold`、`Sarasa Mono SC Bold`、`SimHei Bold`、`Source Han Sans SC Bold`）。其余版本替换的是中国服的 `chnaxis_*` 和 `font_chn_*`，国际服不会加载这些文件，因此游戏字体不会改变。
- 这四个 `(Global)` 版本都只有简体中文，而且只在 `axis_*` 和 `_lobby` 字体表里放入了中文字形。游戏内的装饰字体表（`jupiter_*`、`miedingermid_*`、`trumpgothic_*`）仍是纯拉丁字符，所以对话和标题画面能正常显示中文，但窗口标题、分页标签和部分界面文字会显示缺字符号（`--`）。

如果想在安装前检查任何 `.ttmp2` 字体包是否覆盖所有文字字体表，可运行 `pwsh -File scripts/Test-FontPack.ps1 -Path <pack>.ttmp2`。

### TexTools

1. 安装 [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI/releases)。
2. 导入 `.ttmp2`，让它修改游戏文件。

### Penumbra

1. 安装 [Penumbra](https://github.com/xivdev/Penumbra) 并启用。
2. 导入同一个 `.ttmp2` 并启用。如果字体没有变化，打开 Penumbra 的 **Settings** 分页，前往 **Advanced**，点击 **Reload Fonts**，不用重启游戏。

Penumbra 的集合（collection）是按角色分开的。如果模组已启用但游戏仍缺中文字形，请检查当前角色使用的集合。

### 装好之后

完全原生页面模式默认关闭，直到某个预设或某个界面开启它。首次设置会询问你能否用当前游戏字体阅读中文、是否下载内置字体包，或选择仅覆盖窗口预设。它会显示实时字体预览，但不会自动检测字体，所以由你决定；之后可在 `/sinophone` 中逐项更改。如果没有字体包或模组，兼容原生模式的每一行都会显示缺字符号，而不是中文。

### 内置字体替换

插件可以自己提供字体，不需要模组管理器。运行 `/sinophone`，打开设置侧边栏中的 **“游戏字体”**，点击 **“添加 .ttmp2 字体包”**，选择 `.ttmp2`。字体包会复制到插件文件夹，之后可以删除下载的文件。在列表中选中该字体包（或 **“使用游戏原字体”**），重新启动游戏即可应用。插件不附带字体数据。默认关闭：在没有添加字体包时使用游戏原字体。

## 状态

Sinophone 现在已可正常使用。偶尔还是会遇到错误和缺漏：CN 与 TC 的数据导出进度落后于线上游戏，因此新增或改写的台词可能没有翻译，部分界面也仍是游戏原文。设置和翻译数据格式在版本之间仍可能变动。

如果某一行没有翻译，或发现显示异常，请打开 [issue](https://github.com/raydenhui/Sinophone/issues)。也欢迎在同一个地方提出功能需求。

## 致谢

Sinophone 建立在他人的成果之上。感谢：

- [Dalamud](https://github.com/goatcorp/Dalamud)：插件框架、addon 生命周期事件和 ImGui 封装。
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)：原生模式读写的游戏结构。
- [ImGui](https://github.com/ocornut/imgui)：覆盖窗口。
- [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn) 和
  [ffxiv-datamining-tc](https://github.com/thewakingsands/ffxiv-datamining-tc)：中文游戏数据。
- [xivapi/ffxiv-datamining](https://github.com/xivapi/ffxiv-datamining)：英文 CSV 和脚本导出。
- [OpenCC](https://github.com/BYVoid/OpenCC)：简繁转换表。见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- [AtmoOmen/FFXIVFonts](https://github.com/AtmoOmen/FFXIVFonts)：让游戏能画出中文字体的模组包。
- [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) 和
  [Penumbra](https://github.com/xivdev/Penumbra)：安装该字体模组包的方式。
- [FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP)：工作表列表，以及哪些游戏文字值得翻译的参考。
- [Echoglossian](https://github.com/lokinmodar/Echoglossian)：这个插件的想法来源。
- [fftrans](https://github.com/raydocs/fftrans)：另一个独立的 Talk 处理器，确认了相同的重新写入方式。

中文文字本身来自游戏官方的简体与繁体本地化内容。

## 授权

Apache-2.0 — 见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。
