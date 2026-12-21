# Sinophone

[English](README.en.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.md)

一个 [Dalamud](https://github.com/goatcorp/Dalamud) 插件，为 **Final Fantasy XIV**（FFXIV / FF14）国际服显示游戏文字的官方简体（CN／简中）或繁体（TC／繁中）中文翻译（中文化／汉化）。

Sinophone 在**组件**分页中将 41 个组件分为三大类（10 个可展开分组与 6 个独立项目）：

- **剧情与对话**：剧情对话、过场字幕、战斗台词、NPC 头顶对话气泡、选择对话框，以及任务、日志、人物志与野外活动。
- **名称与世界**：NPC、敌人、互动目标、宠物与坐骑名称、道具提示／商店／分类／制作笔记、技能与状态、地图／地名与远征，并提供**显示英文**开关以并排显示双语名称（`中文 (English)`）。
- **系统与界面**：菜单与教学、副本与成就、聊天记录、社交／房屋／肖像／金碟游乐场，以及其他游戏文字。

各组件在不同模式下的完整对应窗口、表格范围与**显示英文**行为，请见 [Component Coverage Reference](docs/component-coverage.md)（英文）。

每个组件都可选择三种显示模式（或直接套用 4 组快速预设）：

- **完全原生**：直接替换游戏自身的数据页面，覆盖范围最广、速度最快。需要中文字体。点击**应用游戏页面**即可立即切换尚未加载和延迟加载的表格；游戏启动时已加载的表格仍需重启游戏更新。
- **兼容原生**：在画面绘制时将中文写入游戏原本的窗口，不改动游戏数据，其他插件仍会读到原文。需要中文字体。
- **覆盖窗口**：由插件自行绘制窗口并使用 Windows 字体显示中文，无需设置游戏字体。

## 安装

Sinophone 不在 Dalamud 官方插件列表中。请把它加入自定义插件源：

1. 打开 Dalamud 设置（`/xlsettings`），前往 **Experimental** → **Custom Plugin Repositories**。
2. 加入 `https://raw.githubusercontent.com/raydenhui/Sinophone/main/pluginmaster.json` 并保存。
3. 打开插件安装器（`/xlplugins`），搜索 **Sinophone** 并安装。

首次加载时会打开设置向导，引导你完成：

1. **设置界面语言**（简体中文、繁体中文、英文或日文）。
2. **实时游戏字体检查**，可直接一键下载并实时热重载 Sinophone 内置中文字体包（无需重启游戏；或选择仅覆盖窗口，不改动游戏字体）。
3. **中文文本来源**：官方简体中文（CN）或繁体中文（TC），并可选用备用版本与 OpenCC 简繁转换。
4. **显示模式预设**：**兼容模式**（默认）、**剧情优先（插件兼容）**、**全中文**或**仅覆盖窗口**。

完成设置后，Sinophone 会自动从 [ixion](https://github.com/thewakingsands/ixion) 下载官方 CN/TC 游戏数据并在后台建立索引。如果下载失败，运行 `/sinophone`，前往**数据**分页，点击 **下载 / 更新数据**。

## 字体设置

覆盖窗口不需要这一步：它会直接从 Windows 加载中文字体（或使用**外观**分页中指定的 `.ttf`/`.ttc`/`.otf` 字体文件）。

原生模式会把中文直接写入游戏本身的窗口。由于国际服原版字体没有中文字形，需要安装中文字体包。

### Sinophone 中文字体包（推荐）

Sinophone 内置一键下载的中文字体包，基于 [Source Han Sans（思源黑体）](https://github.com/adobe-fonts/source-han-sans)（SIL 开放字体许可证）制作。单个字体包同时覆盖简体和繁体中文，完整支持对话、窗口标题、分页标签、名称、提示文字和标题画面。

1. 在首次设置向导中直接下载，或运行 `/sinophone`，前往**游戏字体**分页并点击**下载 Sinophone 中文字体**。
2. 点击**应用并重载字体**即可立即加载——无需重启游戏。

不需要任何模组管理器。如果想随时切回原版字体，在**游戏字体**中选择**使用游戏原字体**并点击**应用并重载字体**即可。

### 使用自定义字体包或模组（可选）

如果你想使用自己的 `.ttmp2` 中文字体包：

- **内置加载**：运行 `/sinophone`，打开**游戏字体**分页，点击**添加 .ttmp2 字体包**，选中后点击**应用并重载字体**（无需重启游戏）。
- **Penumbra 或 TexTools**：如果你已经通过 [Penumbra](https://github.com/xivdev/Penumbra) 或 [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) 安装了中文字体模组，将 Sinophone 的内置字体保持为**使用游戏原字体**即可。

## 兼容性

- **覆盖窗口**和**兼容原生**（**兼容模式**和**剧情优先**预设）会保留插件敏感的游戏原始数据，因此其他 Dalamud 插件仍会读到游戏原文。
- **完全原生**（**全中文**预设）会直接替换游戏的表格页面以实现完整的界面与剧情翻译；其他读取这些表格的插件会看到中文。

你随时可以在 `/sinophone` → **组件**中切换预设方案，或按分类与单个组件分别调整模式（各组件覆盖范围与插件兼容说明见 [Component Coverage Reference](docs/component-coverage.md)）。更改**完全原生**页面设置后，点击**应用游戏页面**（仅在有待应用的更改时显示）即可立即应用尚未加载和延迟加载的表格；游戏启动时已加载的表格仍需重启游戏才会刷新。

## 游戏语言支持

游戏客户端可使用 **英文、日文、德文或法文**，翻译一律为中文（CN 或 TC）。

表格文字、名称、物品、过场字幕和脚本台词都会直接匹配当前客户端语言的游戏数据。仅有少数从画面文字解析的动态选择对话框数值（例如日期或时间）依赖英文或日文格式，因此德文或法文客户端上的这类提示可能保持原文。

设置窗口默认跟随 Dalamud 界面语言，并支持简体中文、繁体中文、英文和日文。

## 需求

- Windows 版 **Final Fantasy XIV** 国际服客户端与 **XIVLauncher / Dalamud**（API 15）
- 可选：原生模式需要的中文字体（可在插件内一键下载，见[字体设置](#字体设置)）

## 状态

Sinophone 已可日常正常使用。由于 CN 和 TC 游戏版本进度落后于国际服更新，新增或改写的台词在 CN/TC 数据更新前可能会保持原文。设置和缓存格式在版本之间仍可能变动。

如果发现未翻译的台词、显示异常，或有功能建议，欢迎打开 [issue](https://github.com/raydenhui/Sinophone/issues)。

## 致谢

Sinophone 建立在他人的成果之上。感谢：

- [Dalamud](https://github.com/goatcorp/Dalamud)：插件框架、addon 生命周期事件和 ImGui 封装。
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)：原生模式读写的游戏结构。
- [ImGui](https://github.com/ocornut/imgui)：覆盖窗口和设置界面。
- [ixion](https://github.com/thewakingsands/ixion)：官方 CN 和 TC 游戏数据归档。
- [Source Han Sans](https://github.com/adobe-fonts/source-han-sans)：Sinophone 中文字体包使用的字体。
- [OpenCC](https://github.com/BYVoid/OpenCC)：简繁转换表。见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) 和 [Penumbra](https://github.com/xivdev/Penumbra)：可选的自定义字体模组安装方式。
- [FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP)：工作表列表，以及哪些游戏文字值得翻译的参考。
- [Echoglossian](https://github.com/lokinmodar/Echoglossian)：这个插件的想法来源。
- [fftrans](https://github.com/raydocs/fftrans)：另一个独立的 Talk 处理器，确认了相同的重新写入方式。

中文文字本身来自游戏官方的简体与繁体本地化内容。

## 授权

Apache-2.0 — 见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。
