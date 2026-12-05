namespace Sinophone.Localization;

internal static class SimplifiedChineseStrings
{
    public static readonly InterfaceStrings Value = new()
    {
        TabGeneral = "常规",
        TabComponents = "组件",
        TabData = "数据",
        TabLogs = "日志",
        TabStatus = "状态",
        TabNativeUi = "原生界面",
        NativeIntro =
            "Alpha。插件用原生数据包准备好游戏自己的表格页面，让游戏直接绘制中文，而不是覆盖窗口。" +
            "需要原生数据包。其他插件读取的仍是英文游戏数据。",
        NativeMaster = "使用原生页面",
        NativeMasterHint = "关闭时所有组件保持原有路径。开启需要原生数据包，准备页面后重启一次游戏。",
        NativeActions = "技能与状态名称",
        NativeActionDescriptions = "技能说明",
        NativeMap = "地名",
        NativeMenus = "菜单与界面文字",
        NativeBilingual = "短名称同时显示英文",
        NativeBilingualHint = "名称、道具名、技能名和地名显示为“中文 (English)”。剧情台词仍只显示中文。",
        NativePrepare = "准备页面",
        NativeClear = "清除已准备页面",
        NativePackMissing =
            "未找到原生数据包。请把 Sinophone.native.cn.json.gz 或 " +
            "Sinophone.native.tc.json.gz 放到插件配置目录的 native 文件夹。",
        NativeStatus = "状态",
        NativeRestart = "请重启游戏以应用新设置。",
        NativeSummary = "{0} 个表格，{1} 个页面。",
        NativeRawTitle = "原始 EXD 页面",
        NativeRawHint =
            "可选。启动时检查 ixion 是否有更新的 CN/TC 原始表格页，并在后台下载。" +
            "原始页包含文本包无法编码的宏，因此对话和菜单可以达到 100%。" +
            "下载完成前继续使用文本包。",
        NativeRawDownload = "下载原始 EXD 页面",
        NativeRawClear = "删除原始 EXD 页面",
        NativeRawStatus = "原始 EXD 状态",
        NativeRawVersion = "版本：{0}",

        SectionStoryPages = "剧情与对话页面",
        StoryPagesAuto = "自动",
        StoryPagesAll = "所有剧情与对话页面",
        StoryPagesNone = "不使用剧情页面",
        StoryPagesHint = "使用游戏自己的表格页面翻译所有静态对话表格与脚本页面，不只主线剧情。自动与不使用保留给之后的兼容模式。",
        PageSensitiveSheets = "同时替换敏感界面表格（高级）",
        PageSensitiveSheetsHint = "选择、道具、名称、技能、地图与菜单表格也会被替换，其他插件会读到中文。",
        PageAllSheets = "替换所有表格（中文客户端测试）",
        PageAllSheetsHint = "游戏读取的每个表格都提供原始中文页面，客户端会全部显示中文。仅供测试：其他插件也会读到这些页面。",
        ModeOff = "关闭",
        ModeAuto = "自动",
        ModeNativePage = "完全原生（替换游戏数据）",
        ModeMixed = "混合",
        ModeLegend = "完全原生直接替换游戏页面（覆盖最全，需字体并重启）。兼容原生仅在绘制时替换（其他插件仍读取原文）。",
        SectionPresets = "预设方案",
        PresetsHint = "选择一个起始方案，之后可按大类或单项自由调整。",
        PresetFullChinese = "全中文",
        PresetFullChineseHint = "所有支持的界面均使用完全原生模式，接近全客户端汉化。需中文字体。",
        PresetPluginSafe = "兼容模式（剧情与名称）",
        PresetPluginSafeHint = "对话、气泡、战斗台词、选择、姓名板和道具在原窗格显示中文，同时为其他插件保留英文原数据。",
        PresetStoryOnly = "仅看剧情（精简）",
        PresetStoryOnlyHint = "仅对剧情对话与任务使用完全原生模式，菜单和系统界面保持英文。",
        PresetOverlayOnly = "仅覆盖窗口（无需字体模组）",
        PresetOverlayOnlyHint = "在独立覆盖窗口显示对话、字幕与悬停道具名，无需安装游戏字体包。",
        CategoryStoryDialogue = "剧情与对话",
        CategoryNamesWorld = "名称与世界",
        CategoryUiSystems = "系统与界面",
        SurfaceQuests = "任务与日志",
        SurfaceDuties = "副本与任务搜索器",
        SurfaceChatLog = "系统与战斗消息",
        SurfaceSocial = "社交与好友",
        SurfaceOthers = "其他（剩余本地化表格）",
        TabOtherSurfaces = "其他界面",
        OtherSurfacesHint = "这些界面目前没有覆盖窗口。关闭时保持游戏原文；游戏页面会使用原生页面。",

        OpenSetup = "再次运行设置",
        FirstRunTitle = "Sinophone 设置",
        FirstRunIntro = "选择 Sinophone 显示中文的方式。之后可以随时更改。",
        FirstRunFontHint = "原生模式使用游戏字体绘制中文。请先安装中文字体模组，或选择覆盖窗口。",
        FirstRunNativeStory = "原生剧情（推荐）",
        FirstRunNativeStoryHint = "剧情对话使用游戏自己的页面。敏感界面、名称、道具、技能与地图使用文字或覆盖窗口。",
        FirstRunNativeText = "原生文字",
        FirstRunNativeTextHint = "保留游戏原始数据，把中文写入游戏自己的窗口。",
        FirstRunOverlay = "覆盖窗口",
        FirstRunOverlayHint = "使用插件自己的覆盖窗口。Talk 以外的剧情对话会保持英文。",
        FirstRunApply = "应用",
        FirstRunLater = "稍后",
        FirstRunWarning = "Questionable、AutoDuty 或 TextAdvance 可能读取翻译后的脚本页面。兼容模式会在之后加入。",
        FirstRunRestart = "应用原生页面模式后请重启游戏。",

        TabTranslation = "翻译",
        TabAppearance = "外观",
        TabGameFont = "游戏字体",

        SectionInterface = "界面",
        InterfaceLanguageLabel = "语言",
        InterfaceLanguageHint = "只改变设置窗口。翻译仍由下方的中文文本来源决定。",
        InterfaceLanguageAuto = "跟随 Dalamud",
        LanguageEnglish = "英文",
        LanguageSimplifiedChinese = "简体中文",
        LanguageTraditionalChinese = "繁体中文",
        LanguageJapanese = "日文",

        GeneralEnable = "启用翻译",
        SectionChineseSource = "中文文本来源",
        GeneralSourceHelp =
            "选择提供翻译的官方游戏版本。TC 是台湾和香港的繁体中文版本，" +
            "CN 是中国大陆的简体中文版本。",
        VariantTraditional = "繁体中文（TC）",
        VariantTraditionalHint = "台湾 / 香港游戏版本",
        VariantSimplified = "简体中文（CN）",
        VariantSimplifiedHint = "中国大陆游戏版本",
        GeneralFallback = "缺少该行时使用另一个版本",
        GeneralFallbackHint =
            "缺失的行可能混用繁体和简体字。默认关闭：它会加载两个数据文件，" +
            "为少量额外的行让加载时间翻倍。",
        SectionConversion = "转换显示的文字",
        GeneralConversionHelp = "可选。只改变查找后显示的字形，不改变提供翻译的游戏版本。",
        ConversionNone = "不转换（保留官方文字）",
        ConversionToTraditional = "简体转繁体（CN 转 TC）",
        ConversionToSimplified = "繁体转简体（TC 转 CN）",
        SectionFontOverlay = "字体与覆盖窗口",
        FontSize = "字体大小",
        OverlayOpacityDefault = "背景不透明度（默认）",
        CustomFontPath = "自定义字体路径（可选，.ttf/.ttc/.otf）",
        SectionColors = "颜色（默认）",
        ColorNpcName = "NPC 名称",
        ColorTranslatedText = "翻译文字",
        ColorOriginalText = "原文",
        GeneralColorHint = "每个名称界面的语言开关都在“组件 → 名称”标签页。",
        SectionSharedActions = "共用操作",
        UseDefaultColorsAll = "所有组件使用默认颜色",
        ResetAll = "重置所有设置",

        TabTalk = "对话",
        TabSubtitles = "字幕",
        TabChatBubbles = "聊天气泡",
        TabBattleTalk = "战斗台词",
        TabSelection = "选择",
        TabNameplates = "姓名板",
        TabItemName = "道具名称",
        TabNames = "名称",

        TalkEnable = "在对话窗口中启用翻译",
        SectionMode = "模式",
        ModeOverlay = "覆盖窗口",
        ModeNative = "兼容原生（不干扰其他插件）",
        TalkNativeWarning =
            "原生模式会把中文写入游戏自己的对话框和字幕栏。" +
            "游戏字体没有中文字形，请先安装 CJK 字体（字体模组，或设置中添加的字体包）。",
        OpenFontGuide = "打开字体设置指南",
        GameFontInGeneral = "游戏字体设置位于“常规”→“游戏字体”。",
        GameFontHint =
            "原生模式用游戏自己的字体显示中文，而游戏字体没有中文字形。" +
            "请用 Penumbra 或 TexTools 安装含中文字形的字体，" +
            "也可以在下面添加字体包。" +
            "游戏字体由所有原生界面与游戏其他部分共用。",
        SectionFontPacks = "已添加的字体包",
        FontPackHint =
            "国际服请使用字体包的 (Global) 版本。" +
            "添加的字体包会复制到插件文件夹，下载的 .ttmp2 可以删除。" +
            "游戏会在下次启动时读取选中的字体包。插件不附带字体数据。",
        UseOriginalFont = "使用游戏原字体",
        AddFontPack = "添加 .ttmp2 字体包",
        AddingFontPack = "正在添加字体包...",
        RemoveFontPack = "移除",
        FontPacksEmpty = "还没有添加字体包。",
        DownloadCjkFont = "下载 Sinophone 中文字体",
        DownloadingCjkFont = "正在下载字体包...",
        CjkFontHint =
            "Sinophone 中文字体包基于 Source Han Sans 制作，采用 SIL 开放字体许可证。" +
            "它覆盖对话、窗口标题、分页标签、名称和提示文字。" +
            "字体包下载一次后会像其他字体包一样供选择。",
        CjkFontLicense = "字体许可证（SIL OFL）",
        FontPackPartialCoverage =
            "此字体包有部分游戏内字体族仅含拉丁字符（{0}）。" +
            "窗口标题、分页标签和部分界面文字可能显示缺字符号。" +
            "如需完整覆盖，请下载 Sinophone 中文字体。",
        SectionDisplay = "显示",
        ShowSpeakerName = "显示说话者名称",
        ShowSpeakerNameHint = "中文名称会和英文名称一起显示在括号中。",
        HideWhenNoTranslation = "找不到翻译时隐藏",
        HideWhenNoTranslationHint =
            "关闭时，没有翻译的行会回退为英文原文。" +
            "覆盖窗口不会同时显示两种语言。",
        SectionOtherReaders = "其他读取者看到的内容",
        OtherReadersHint =
            "屏幕上始终显示中文。选择“英文原文”可让其他插件和游戏日志继续读取英文，选择“中文翻译”则会共享翻译后的文本。",
        ShareOriginal = "英文原文",
        ShareTranslation = "中文翻译",
        SectionOverlayPosition = "覆盖窗口位置",
        LockOverlay = "锁定覆盖窗口位置",
        Clickthrough = "鼠标穿透",
        OverlayWidth = "宽度",
        OverlayOffsetX = "水平偏移（0 = 居中）",
        OffsetFromBottom = "距屏幕底部距离",
        AnchorOverlayBottom = "文字变多时固定底行",
        PreviewOverlay = "预览覆盖窗口",
        ResetTalkLayout = "重置对话布局",
        SectionAppearance = "外观",
        UseDefaultAppearance = "使用默认颜色和不透明度",
        FollowingDefaults = "跟随“常规”→“外观”中的默认值。",
        ColorSpeakerName = "说话者名称",
        ColorUntranslatedFallback = "未翻译回退",
        BackgroundOpacity = "背景不透明度",

        SubtitleEnable = "在对话字幕中启用翻译",
        SubtitleHint = "字幕使用对话覆盖窗口的外观。",
        ResetSubtitleLayout = "重置字幕布局",

        BubbleEnable = "翻译 NPC 聊天气泡",
        BubbleHint = "中文会写入 NPC 头顶游戏自己的气泡中。",
        BubbleWarning =
            "聊天气泡使用游戏自己的字体，需要 CJK 字体（字体模组，或设置中添加的字体包）。" +
            "气泡布局仍在游戏内检查，因此默认关闭。",

        BattleTalkEnable = "翻译战斗台词",
        BattleTalkHint =
            "首领喊话、副本旁白和任务 NPC 台词，显示在屏幕上方的游戏自己的框中。" +
            "名称跟随“对话”标签页的说话者名称设置。",
        BattleTalkWarning =
            "战斗台词使用游戏自己的字体，需要 CJK 字体（字体模组，或设置中添加的字体包）。" +
            "没有翻译的行保持英文，关闭开关时已经在屏幕上的行也保持英文。默认关闭。",

        SelectionEnable = "在选择对话框中启用翻译",
        SelectionWarning =
            "选择对话框原地翻译，没有覆盖窗口。" +
            "这需要 CJK 字体（字体模组，或设置中添加的字体包），否则中文会显示缺字符号。",
        SelectionHint = "提示和选项文字会在游戏自己的对话框中替换。",
        SelectionAdvanced = "高级：选择对话框类型",
        SelectionYesNo = "是 / 否提示",
        SelectionString = "文字选项列表",
        SelectionIcon = "图标选项列表",
        SelectionOk = "单一确定提示",
        SelectionCutScene = "过场选项",

        NameplateWarning =
            "中文名称会写入每个可见 NPC 和物件（例如召唤铃、部队储物柜或门）上方" +
            "游戏自己的姓名板。需要 CJK 字体（字体模组，或设置中添加的字体包），" +
            "否则名称会显示缺字符号。游戏设置中必须显示姓名板。",
        NameplateEnable = "在姓名板上显示中文名称",
        NameplateHint = "每个可见的姓名板都会翻译，不只是目标。玩家名称不翻译。",
        NameplateShowEnglish = "同时显示英文名称",
        BilingualHint = "英文名称跟在中文名称后面，放在括号中，同一行显示。",
        NamesHint = "所有显示名称的界面。每一行都有各自的模式和英文开关。",
        NamesNativeWarning =
            "原生模式会把中文写入游戏自己的窗口。游戏字体没有中文字形，请先安装 CJK 字体：" +
            "字体模组，或设置中添加的字体包。",
        ShowEnglishColumn = "显示英文",

        ItemEnable = "显示鼠标所指道具的中文名称",
        ItemNative = "原生道具提示",
        ItemNativeWarning =
            "原生模式会把名称写入游戏自己的道具提示。" +
            "游戏字体没有中文字形，请先安装 CJK 字体（字体模组，或设置中添加的字体包）。",
        ItemNativeFallback = "插件无法写入的提示会回退到覆盖窗口。",
        ItemOverlayHint = "名称跟随鼠标，显示在道具提示上方。",
        SectionLanguage = "语言",
        ItemChineseOnly = "仅中文",
        ItemBoth = "中文和英文",
        ItemNativeAppearance = "原生模式使用游戏自己的颜色和字号绘制名称。",
        ColorTranslatedName = "翻译名称",
        ColorEnglishName = "英文名称",

        DataDownloadOnLoad = "加载时下载数据更新",
        DataDownloadOnLoadHint = "在后台运行。新数据准备好之前，旧数据会继续使用。",
        DataDownloadBoth = "下载两种语言版本",
        DataDownloadBothHint =
            "关闭时只下载所选的版本。" +
            "回退仅在另一个版本已在磁盘上时使用它。",
        Cancel = "取消",
        DownloadUpdate = "下载更新",
        DownloadOrUpdate = "下载 / 更新数据",
        CheckForUpdates = "检查更新",

        LogsIntro =
            "选择插件的哪些消息出现在 Dalamud 插件日志中。" +
            "每个开关隐藏一个组的详细消息。警告和错误始终显示。",
        ShowEveryGroup = "显示所有组",
        HideEveryDetail = "隐藏所有详细消息",
        SectionGroups = "组",
        LogDialogue = "对话查找",
        LogDialogueHint = "每一行对话和字幕，以及回答它的查找。",
        LogNativeText = "原生文字",
        LogNativeTextHint = "写入游戏自己的窗口，以及游戏字体替换。",
        LogSelection = "选择对话框",
        LogSelectionHint = "插件翻译的每个提示和选项。",
        LogNameplates = "姓名板",
        LogNameplatesHint = "每个写入姓名板的名称一行。",
        LogItemNames = "道具名称",
        LogItemNamesHint = "没有找到翻译的道具名称查找。",
        LogData = "翻译数据",
        LogDataHint = "加载、索引和下载检查。",
        LogPlugin = "插件",
        LogPluginHint = "加载、卸载和设置变更。",

        StatusWarning =
            "早期开发阶段。部分 NPC 对话无法识别，" +
            "任何游戏数据导出中都不存在的文字保持未翻译。",
        StatusActive = "已启用",
        StatusPaused = "已暂停",

        StatusNoData = "没有加载翻译数据。请在设置中使用“下载 / 更新数据”。",
        StatusFont = "字体：{0}",
        StatusFontMissing = "字体：未找到（中文可能显示为方框）。",
        StatusSystemFontSuffix = "（系统字体）",
        StatusVariantSimplified = "简体",
        StatusVariantTraditional = "繁体",
        StatusFallbackSuffix = " + 后备",
        StatusSummary = "{0}：{1:N0} 条对话条目，{2:N0} 条名称条目。\n{3}",
        DataSourceBuiltIn = "使用插件内置的翻译数据。",
        DataSourceMissingVariant = "使用已下载的数据。缺少一个版本，使用内置副本。",
        DataSourceSelectedOnly = "使用已下载的数据（{0}），仅限所选版本。",
        DataSourceBoth = "使用已下载的数据（{0}）。",
        DataSourceUnknownVersion = "未知版本",
        DataSourceVersion = "版本 {0}",
        AboutText = "Sinophone {0}，作者 {1}",
    };
}
