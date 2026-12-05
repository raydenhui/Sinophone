namespace Sinophone.Localization;

internal static class TraditionalChineseStrings
{
    public static readonly InterfaceStrings Value = new()
    {
        TabGeneral = "一般",
        TabComponents = "組件",
        TabData = "資料",
        TabLogs = "記錄",
        TabStatus = "狀態",
        TabNativeUi = "原生介面",
        NativeIntro =
            "Alpha。外掛用原生資料包準備遊戲自己的表格頁面，讓遊戲直接繪製中文，而不是覆蓋視窗。" +
            "需要原生資料包。其他外掛讀取的仍是英文遊戲資料。",
        NativeMaster = "使用原生頁面",
        NativeMasterHint = "關閉時所有元件保持原有路徑。開啟需要原生資料包，準備頁面後重啟一次遊戲。",
        NativeActions = "技能與狀態名稱",
        NativeActionDescriptions = "技能說明",
        NativeMap = "地名",
        NativeMenus = "選單與介面文字",
        NativeBilingual = "短名稱同時顯示英文",
        NativeBilingualHint = "名稱、道具名、技能名和地名顯示為「中文 (English)」。劇情台詞仍只顯示中文。",
        NativePrepare = "準備頁面",
        NativeClear = "清除已準備頁面",
        NativePackMissing =
            "找不到原生資料包。請把 Sinophone.native.cn.json.gz 或 " +
            "Sinophone.native.tc.json.gz 放到外掛設定目錄的 native 資料夾。",
        NativeStatus = "狀態",
        NativeRestart = "請重新啟動遊戲以套用新設定。",
        NativeSummary = "{0} 個表格，{1} 個頁面。",
        NativeRawTitle = "原始 EXD 頁面",
        NativeRawHint =
            "選用。啟動時檢查 ixion 是否有更新的 CN/TC 原始表格頁，並在背景下載。" +
            "原始頁包含文字包無法編碼的巨集，因此對話和選單可以達到 100%。" +
            "下載完成前繼續使用文字包。",
        NativeRawDownload = "下載原始 EXD 頁面",
        NativeRawClear = "刪除原始 EXD 頁面",
        NativeRawStatus = "原始 EXD 狀態",
        NativeRawVersion = "版本：{0}",

        SectionStoryPages = "劇情與對話頁面",
        StoryPagesAuto = "自動",
        StoryPagesAll = "所有劇情與對話頁面",
        StoryPagesNone = "不使用劇情頁面",
        StoryPagesHint = "使用遊戲自己的表格頁面翻譯所有靜態對話表格與腳本頁面，不只主線劇情。自動與不使用保留給之後的相容模式。",
        PageSensitiveSheets = "同時替換敏感介面表格（進階）",
        PageSensitiveSheetsHint = "選擇、道具、名稱、技能、地圖與選單表格也會被替換，其他外掛會讀到中文。",
        PageAllSheets = "替換所有表格（中文客戶端測試）",
        PageAllSheetsHint = "遊戲讀取的每個表格都提供原始中文頁面，客戶端會全部顯示中文。僅供測試：其他外掛也會讀到這些頁面。",
        ModeOff = "關閉",
        ModeAuto = "自動",
        ModeNativePage = "完全原生（替換遊戲資料）",
        ModeMixed = "混合",
        ModeLegend = "完全原生直接替換遊戲頁面（覆蓋最全，需字型並重啟）。相容原生僅在繪製時替換（其他外掛仍讀取原文）。",
        SectionPresets = "預設方案",
        PresetsHint = "選擇一個起始方案，之後可按大類或單項自由調整。",
        PresetFullChinese = "全中文",
        PresetFullChineseHint = "所有支援的介面均使用完全原生模式，接近全客戶端中文化。需中文字型。",
        PresetPluginSafe = "相容模式（劇情與名稱）",
        PresetPluginSafeHint = "對話、氣泡、戰鬥台詞、選擇、姓名板和道具在原視窗顯示中文，同時為其他外掛保留英文原資料。",
        PresetStoryOnly = "僅看劇情（精簡）",
        PresetStoryOnlyHint = "僅對劇情對話與任務使用完全原生模式，選單和系統介面保持英文。",
        PresetOverlayOnly = "僅覆蓋視窗（無需字型模組）",
        PresetOverlayOnlyHint = "在獨立覆蓋視窗顯示對話、字幕與懸停道具名，無需安裝遊戲字型包。",
        CategoryStoryDialogue = "劇情與對話",
        CategoryNamesWorld = "名稱與世界",
        CategoryUiSystems = "系統與介面",
        SurfaceQuests = "任務與日誌",
        SurfaceDuties = "副本與任務搜尋器",
        SurfaceChatLog = "系統與戰鬥訊息",
        SurfaceSocial = "社交與好友",
        SurfaceOthers = "其他（剩餘本地化表格）",
        TabOtherSurfaces = "其他介面",
        OtherSurfacesHint = "這些介面目前沒有覆蓋視窗。關閉時保持遊戲原文；遊戲頁面會使用原生頁面。",

        OpenSetup = "再次執行設定",
        FirstRunTitle = "Sinophone 設定",
        FirstRunIntro = "選擇 Sinophone 顯示中文的方式。之後可以隨時變更。",
        FirstRunFontHint = "原生模式使用遊戲字型繪製中文。請先安裝中文字型模組，或選擇覆蓋視窗。",
        FirstRunNativeStory = "原生劇情（建議）",
        FirstRunNativeStoryHint = "劇情對話使用遊戲自己的頁面。敏感介面、名稱、道具、技能與地圖使用文字或覆蓋視窗。",
        FirstRunNativeText = "原生文字",
        FirstRunNativeTextHint = "保留遊戲原始資料，把中文寫入遊戲自己的視窗。",
        FirstRunOverlay = "覆蓋視窗",
        FirstRunOverlayHint = "使用外掛自己的覆蓋視窗。Talk 以外的劇情對話會保持英文。",
        FirstRunApply = "套用",
        FirstRunLater = "稍後",
        FirstRunWarning = "Questionable、AutoDuty 或 TextAdvance 可能讀取翻譯後的腳本頁面。相容模式會在之後加入。",
        FirstRunRestart = "套用原生頁面模式後請重啟遊戲。",

        TabTranslation = "翻譯",
        TabAppearance = "外觀",
        TabGameFont = "遊戲字型",

        SectionInterface = "介面",
        InterfaceLanguageLabel = "語言",
        InterfaceLanguageHint = "只會變更設定視窗。翻譯仍由下方的中文文字來源決定。",
        InterfaceLanguageAuto = "跟隨 Dalamud",
        LanguageEnglish = "英文",
        LanguageSimplifiedChinese = "簡體中文",
        LanguageTraditionalChinese = "繁體中文",
        LanguageJapanese = "日文",

        GeneralEnable = "啟用翻譯",
        SectionChineseSource = "中文文字來源",
        GeneralSourceHelp =
            "選擇提供翻譯的官方遊戲版本。TC 是台灣與香港的繁體中文版本，" +
            "CN 是中國大陸的簡體中文版本。",
        VariantTraditional = "繁體中文（TC）",
        VariantTraditionalHint = "台灣 / 香港遊戲版本",
        VariantSimplified = "簡體中文（CN）",
        VariantSimplifiedHint = "中國大陸遊戲版本",
        GeneralFallback = "缺少該行時使用另一個版本",
        GeneralFallbackHint =
            "缺少的行可能混用繁體和簡體字。預設關閉：它會載入兩個資料檔案，" +
            "為了少量額外的行而讓載入時間加倍。",
        SectionConversion = "轉換顯示的文字",
        GeneralConversionHelp = "選用。只改變查找後顯示的字形，不改變提供翻譯的遊戲版本。",
        ConversionNone = "不轉換（保留官方文字）",
        ConversionToTraditional = "簡體轉繁體（CN 轉 TC）",
        ConversionToSimplified = "繁體轉簡體（TC 轉 CN）",
        SectionFontOverlay = "字型與覆蓋視窗",
        FontSize = "字型大小",
        OverlayOpacityDefault = "背景不透明度（預設）",
        CustomFontPath = "自訂字型路徑（選用，.ttf/.ttc/.otf）",
        SectionColors = "顏色（預設）",
        ColorNpcName = "NPC 名稱",
        ColorTranslatedText = "翻譯文字",
        ColorOriginalText = "原文",
        GeneralColorHint = "每個名稱介面的語言開關都在「組件 → 名稱」分頁。",
        SectionSharedActions = "共用動作",
        UseDefaultColorsAll = "所有組件使用預設顏色",
        ResetAll = "重設所有設定",

        TabTalk = "對話",
        TabSubtitles = "字幕",
        TabChatBubbles = "聊天氣泡",
        TabBattleTalk = "戰鬥台詞",
        TabSelection = "選擇",
        TabNameplates = "姓名板",
        TabItemName = "道具名稱",
        TabNames = "名稱",

        TalkEnable = "在對話視窗中啟用翻譯",
        SectionMode = "模式",
        ModeOverlay = "覆蓋視窗",
        ModeNative = "相容原生（不干擾其他外掛）",
        TalkNativeWarning =
            "原生模式會把中文寫入遊戲自己的對話框和字幕列。" +
            "遊戲字型沒有中文字形，請先安裝 CJK 字型（字型模組，或設定中新增的字型包）。",
        OpenFontGuide = "開啟字型設定指南",
        GameFontInGeneral = "遊戲字型設定位於「一般」→「遊戲字型」。",
        GameFontHint =
            "原生模式用遊戲自己的字型顯示中文，而遊戲字型沒有中文字形。" +
            "請用 Penumbra 或 TexTools 安裝含中文字形的字型，" +
            "也可以在下面新增字型包。" +
            "遊戲字型由所有原生介面與遊戲其他部分共用。",
        SectionFontPacks = "已新增的字型包",
        FontPackHint =
            "國際服請使用字型包的 (Global) 版本。" +
            "新增的字型包會複製到外掛資料夾，下載的 .ttmp2 可以刪除。" +
            "遊戲會在下次啟動時讀取選取的字型包。外掛不附帶字型資料。",
        UseOriginalFont = "使用遊戲原字型",
        AddFontPack = "新增 .ttmp2 字型包",
        AddingFontPack = "正在新增字型包...",
        RemoveFontPack = "移除",
        FontPacksEmpty = "還沒有新增字型包。",
        DownloadCjkFont = "下載 Sinophone 中文字型",
        DownloadingCjkFont = "正在下載字型包...",
        CjkFontHint =
            "Sinophone 中文字型包基於 Source Han Sans 製作，採用 SIL 開放字型授權。" +
            "它涵蓋對話、視窗標題、分頁標籤、名稱和提示文字。" +
            "字型包下載一次後會像其他字型包一樣供選取。",
        CjkFontLicense = "字型授權（SIL OFL）",
        FontPackPartialCoverage =
            "此字型包有部分遊戲內字型族僅含拉丁字元（{0}）。" +
            "視窗標題、分頁標籤和部分介面文字可能顯示缺字符號。" +
            "如需完整覆蓋，請下載 Sinophone 中文字型。",
        SectionDisplay = "顯示",
        ShowSpeakerName = "顯示說話者名稱",
        ShowSpeakerNameHint = "中文名稱會和英文名稱一起顯示在括號中。",
        HideWhenNoTranslation = "找不到翻譯時隱藏",
        HideWhenNoTranslationHint =
            "關閉時，沒有翻譯的行會回退為英文原文。" +
            "覆蓋視窗不會同時顯示兩種語言。",
        SectionOtherReaders = "其他讀取者看到的內容",
        OtherReadersHint =
            "螢幕上始終顯示中文。選擇「英文原文」可讓其他外掛和遊戲記錄繼續讀取英文，選擇「中文翻譯」則會共享翻譯後的文字。",
        ShareOriginal = "英文原文",
        ShareTranslation = "中文翻譯",
        SectionOverlayPosition = "覆蓋視窗位置",
        LockOverlay = "鎖定覆蓋視窗位置",
        Clickthrough = "滑鼠穿透",
        OverlayWidth = "寬度",
        OverlayOffsetX = "水平位移（0 = 置中）",
        OffsetFromBottom = "距螢幕底部距離",
        AnchorOverlayBottom = "文字變多時固定底行",
        PreviewOverlay = "預覽覆蓋視窗",
        ResetTalkLayout = "重設對話版面",
        SectionAppearance = "外觀",
        UseDefaultAppearance = "使用預設顏色和不透明度",
        FollowingDefaults = "跟隨「一般」→「外觀」中的預設值。",
        ColorSpeakerName = "說話者名稱",
        ColorUntranslatedFallback = "未翻譯回退",
        BackgroundOpacity = "背景不透明度",

        SubtitleEnable = "在對話字幕中啟用翻譯",
        SubtitleHint = "字幕使用對話覆蓋視窗的外觀。",
        ResetSubtitleLayout = "重設字幕版面",

        BubbleEnable = "翻譯 NPC 聊天氣泡",
        BubbleHint = "中文會寫入 NPC 頭頂遊戲自己的氣泡中。",
        BubbleWarning =
            "聊天氣泡使用遊戲自己的字型，需要 CJK 字型（字型模組，或設定中新增的字型包）。" +
            "氣泡版面仍在遊戲內檢查，因此預設關閉。",

        BattleTalkEnable = "翻譯戰鬥台詞",
        BattleTalkHint =
            "首領喊話、副本旁白和任務 NPC 台詞，顯示在螢幕上方的遊戲自己的框中。" +
            "名稱跟隨「對話」分頁的說話者名稱設定。",
        BattleTalkWarning =
            "戰鬥台詞使用遊戲自己的字型，需要 CJK 字型（字型模組，或設定中新增的字型包）。" +
            "沒有翻譯的行保持英文，關閉開關時已經在螢幕上的行也保持英文。預設關閉。",

        SelectionEnable = "在選擇對話框中啟用翻譯",
        SelectionWarning =
            "選擇對話框原地翻譯，沒有覆蓋視窗。" +
            "這需要 CJK 字型（字型模組，或設定中新增的字型包），否則中文會顯示缺字符號。",
        SelectionHint = "提示和選項文字會在遊戲自己的對話框中取代。",
        SelectionAdvanced = "進階：選擇對話框類型",
        SelectionYesNo = "是 / 否提示",
        SelectionString = "文字選項清單",
        SelectionIcon = "圖示選項清單",
        SelectionOk = "單一確定提示",
        SelectionCutScene = "過場選項",

        NameplateWarning =
            "中文名稱會寫入每個可見 NPC 和物件（例如召喚鈴、部隊置物櫃或門）上方" +
            "遊戲自己的姓名板。需要 CJK 字型（字型模組，或設定中新增的字型包），" +
            "否則名稱會顯示缺字符號。遊戲設定中必須顯示姓名板。",
        NameplateEnable = "在姓名板上顯示中文名稱",
        NameplateHint = "每個可見的姓名板都會翻譯，不只是目標。玩家名稱不翻譯。",
        NameplateShowEnglish = "同時顯示英文名稱",
        BilingualHint = "英文名稱跟在中文名稱後面，放在括號中，同一行顯示。",
        NamesHint = "所有顯示名稱的介面。每一列都有各自的模式和英文開關。",
        NamesNativeWarning =
            "原生模式會把中文寫入遊戲自己的視窗。遊戲字型沒有中文字形，請先安裝 CJK 字型：" +
            "字型模組，或設定中新增的字型包。",
        ShowEnglishColumn = "顯示英文",

        ItemEnable = "顯示滑鼠所指道具的中文名稱",
        ItemNative = "原生道具提示",
        ItemNativeWarning =
            "原生模式會把名稱寫入遊戲自己的道具提示。" +
            "遊戲字型沒有中文字形，請先安裝 CJK 字型（字型模組，或設定中新增的字型包）。",
        ItemNativeFallback = "外掛無法寫入的提示會回退到覆蓋視窗。",
        ItemOverlayHint = "名稱跟隨滑鼠，顯示在道具提示上方。",
        SectionLanguage = "語言",
        ItemChineseOnly = "僅中文",
        ItemBoth = "中文和英文",
        ItemNativeAppearance = "原生模式使用遊戲自己的顏色和字級繪製名稱。",
        ColorTranslatedName = "翻譯名稱",
        ColorEnglishName = "英文名稱",

        DataDownloadOnLoad = "載入時下載資料更新",
        DataDownloadOnLoadHint = "在背景執行。新資料準備好之前，舊資料會繼續使用。",
        DataDownloadBoth = "下載兩種語言版本",
        DataDownloadBothHint =
            "關閉時只下載所選的版本。" +
            "回退僅在另一個版本已在磁碟上時使用它。",
        Cancel = "取消",
        DownloadUpdate = "下載更新",
        DownloadOrUpdate = "下載 / 更新資料",
        CheckForUpdates = "檢查更新",

        LogsIntro =
            "選擇外掛的哪些訊息出現在 Dalamud 外掛記錄中。" +
            "每個開關隱藏一個群組的詳細訊息。警告和錯誤始終顯示。",
        ShowEveryGroup = "顯示所有群組",
        HideEveryDetail = "隱藏所有詳細訊息",
        SectionGroups = "群組",
        LogDialogue = "對話查找",
        LogDialogueHint = "每一行對話和字幕，以及回答它的查找。",
        LogNativeText = "原生文字",
        LogNativeTextHint = "寫入遊戲自己的視窗，以及遊戲字型替換。",
        LogSelection = "選擇對話框",
        LogSelectionHint = "外掛翻譯的每個提示和選項。",
        LogNameplates = "姓名板",
        LogNameplatesHint = "每個寫入姓名板的名稱一行。",
        LogItemNames = "道具名稱",
        LogItemNamesHint = "沒有找到翻譯的道具名稱查找。",
        LogData = "翻譯資料",
        LogDataHint = "載入、索引和下載檢查。",
        LogPlugin = "外掛",
        LogPluginHint = "載入、卸載和設定變更。",

        StatusWarning =
            "早期開發階段。部分 NPC 對話無法辨識，" +
            "任何遊戲資料匯出中都不存在的文字保持未翻譯。",
        StatusActive = "已啟用",
        StatusPaused = "已暫停",

        StatusNoData = "沒有載入翻譯資料。請在設定中使用「下載 / 更新資料」。",
        StatusFont = "字型：{0}",
        StatusFontMissing = "字型：找不到（中文可能顯示為方框）。",
        StatusSystemFontSuffix = "（系統字型）",
        StatusVariantSimplified = "簡體",
        StatusVariantTraditional = "繁體",
        StatusFallbackSuffix = " + 後備",
        StatusSummary = "{0}：{1:N0} 條對話項目，{2:N0} 條名稱項目。\n{3}",
        DataSourceBuiltIn = "使用外掛內建的翻譯資料。",
        DataSourceMissingVariant = "使用已下載的資料。缺少一個版本，使用內建副本。",
        DataSourceSelectedOnly = "使用已下載的資料（{0}），僅限所選版本。",
        DataSourceBoth = "使用已下載的資料（{0}）。",
        DataSourceUnknownVersion = "未知版本",
        DataSourceVersion = "版本 {0}",
        AboutText = "Sinophone {0}，作者 {1}",
    };
}
