namespace Sinophone.Localization;

internal static class JapaneseStrings
{
    public static readonly InterfaceStrings Value = new()
    {
        TabGeneral = "一般",
        TabComponents = "コンポーネント",
        TabData = "データ",
        TabLogs = "ログ",
        TabStatus = "ステータス",
        TabNativeUi = "ネイティブUI",
        NativeIntro =
            "Alpha。プラグインがネイティブパックからゲームのシートページを準備し、" +
            "ゲーム自身が中国語を描画します。ネイティブパックが必要です。" +
            "他のプラグインが読むゲームデータは英語のままです。",
        NativeMaster = "ネイティブページを使う",
        NativeMasterHint = "オフのときは各コンポーネントが従来の経路を使います。オンにするにはパックと再起動が必要です。",
        NativeActions = "アクション・ステータス名",
        NativeActionDescriptions = "アクション説明",
        NativeMap = "地名・マップ",
        NativeMenus = "キャラクター・システムメニュー",
        NativeBilingual = "短い名前は英語も表示",
        NativeBilingualHint = "名前、アイテム名、アクション名、地名を「中文 (English)」で表示します。会話は中国語のみです。",
        NativePrepare = "ページを準備",
        NativeApplyPages = "ゲームページを適用",
        NativeRebuildCache = "キャッシュを再構築",
        NativeClear = "準備したページを消去",
        NativePendingChangesHint = "ゲームページ設定が変更されました。「ゲームページを適用」をクリックすると未読込ページを切り替え、UIを更新します。",
        NativePackMissing = "翻訳データ（ixion）が見つかりません。「データ」タブからダウンロードしてください。",
        NativeStatus = "ステータス",
        NativeRestart = "新しい設定を適用するにはゲームを再起動してください。",
        NativeSummary = "{0} シート、{1} ページ。",
        NativeRawTitle = "生のEXDページ",
        NativeRawHint =
            "ixion が公開している簡体字・繁体字クライアントデータを使用し、オーバーレイとネイティブ表示の両方に使います。",
        NativeRawDownload = "生のEXDページをダウンロード",
        NativeRawClear = "生のEXDページを削除",
        NativeRawStatus = "生のEXDの状態",
        NativeRawVersion = "バージョン：{0}",

        SectionStoryPages = "ストーリーと会話ページ",
        StoryPagesAuto = "自動",
        StoryPagesAll = "すべてのストーリーと会話ページ",
        StoryPagesNone = "ストーリーページなし",
        StoryPagesHint = "メインストーリーだけでなく、すべての固定会話シートとスクリプトをゲーム自身のページで翻訳します。自動となしは後の互換モード用です。",
        PageSensitiveSheets = "互換性に影響するUIシートも置換（上級者向け）",
        PageSensitiveSheetsHint = "選択、アイテム、名前、アクション、マップ、メニューのシートも置換します。他のプラグインは中国語を読みます。",
        PageAllSheets = "すべてのシートを置換（中国語クライアントのテスト）",
        PageAllSheetsHint = "ゲームが読むすべてのシートに生の中国語ページを渡すので、クライアントは全体が中国語になります。テスト専用です。他のプラグインもこのページを読みます。",
        ModeOff = "オフ",
        ModeAuto = "自動",
        ModeNativePage = "完全ネイティブ（データ置換）",
        ModeCoveredByFullNative = "完全ネイティブで適用中",
        ModeMixed = "混在",
        ModeLegend = "完全ネイティブはデータ置換（最大範囲・要フォント・要再起動）。互換ネイティブは描画時のみ置換（他プラグインに安全）。",
        ComponentCoverageGuideHint = "各コンポーネントのモード別対応範囲：",
        OpenComponentCoverageGuide = "コンポーネント対応一覧",
        SectionPresets = "プリセット",
        PresetsHint = "基本構成を選んでから、下の分類や項目ごとに細かく調整できます。",
        PresetFullChinese = "完全中国語化",
        PresetFullChineseHint = "対応する全項目を完全ネイティブにし、ゲーム全体を中国語化します。英語文字列に依存するプラグインを使わない場合に最適です。CJK フォント必須。",
        PresetPluginSafe = "他プラグイン対応（ハイブリッド）",
        PresetPluginSafeHint = "会話・選択肢・名前・ツールチップ・説明・マップ・メニュー・チャットは互換ネイティブ、事典・ガイド・アチーブ・ハウジング・ソーシャル・ゴールドソーサーは安全なネイティブページで表示し、他プラグインが参照するデータは英語のまま保ちます。",
        PresetStoryOnly = "ストーリー重視（プラグイン対応）",
        PresetStoryOnlyHint = "会話・字幕・吹き出し・バトル台詞・事典・野外活動は完全ネイティブ、選択肢・クエスト・名前・アイテム・アクション・ステータス・マップ・コンテンツは互換ネイティブで表示し、他プラグインが参照するデータは英語のまま保ちます。",
        PresetOverlayOnly = "オーバーレイのみ（MOD 不要）",
        PresetOverlayOnlyHint = "会話・字幕・アイテム名をプラグインのウィンドウに表示します。フォント MOD は不要です。",
        CategoryStoryDialogue = "ストーリーと会話",
        CategoryNamesWorld = "名称とワールド",
        CategoryUiSystems = "システムと UI",
        GroupQuests = "クエストと日誌",
        GroupNames = "名称とキャラクター",
        GroupItems = "アイテムとショップ",
        GroupActions = "アクション",
        GroupStatuses = "ステータス",
        GroupMap = "マップと遠征",
        GroupMenus = "メニューとガイド",
        GroupDuties = "コンテンツ",
        GroupChatLog = "チャットログ",
        GroupSocial = "ソーシャル・生活",
        SurfaceQuests = "クエストと日誌",
        SurfaceQuestNames = "クエスト名",
        SurfaceQuestDetails = "日誌と目標",
        SurfaceCodexAndNotes = "人物事典・伝承・活動ノート",
        SurfaceOverworldActivities = "F.A.T.E.・リーヴ・野外活動",
        SurfaceNameplates = "NPC・エネミー名",
        SurfaceInteractables = "オブジェクト・ターゲット",
        SurfaceMinionsAndPets = "ミニオン・ペット",
        SurfaceCollectibleNames = "マウント・ファッション・称号",
        SurfaceItemNames = "アイテムツールチップ・ショップ名",
        SurfaceOtherItemNames = "全アイテム一覧・ウィンドウ",
        SurfaceItemDescriptions = "アイテムツールチップ説明",
        SurfaceItemCategories = "アイテム分類・染料・カタログ",
        SurfaceShops = "ショップ・交換",
        SurfaceCraftingLogs = "製作・採集手帳",
        SurfaceActionNames = "アクション名・ツールチップ",
        SurfaceActionDescriptions = "アクション説明",
        SurfaceActionExtraSystems = "ジョブ・属性・特殊コンテンツ用語",
        SurfaceStatusNames = "ステータス名",
        SurfaceStatusDescriptions = "ステータス説明",
        SurfaceMapExtras = "ワールド・移動・マーカー名称",
        SurfaceVoyages = "潜水艦・飛空艇ボイジャー",
        SurfaceOtherMenus = "その他のメニュー・UI・ロビー",
        SurfaceGuides = "チュートリアル・ヘルプ",
        SurfaceDuties = "コンテンツと申請",
        SurfaceDutyNames = "コンテンツ・ルーレット名",
        SurfaceDutyDescriptions = "コンテンツファインダー・攻略手帳説明",
        SurfaceDutyExtraDetails = "フィールド探索・コスモ・蒼天街・PvP",
        SurfaceAchievements = "アチーブメント",
        SurfaceChatLog = "システム・ストーリーチャット",
        SurfaceCombatAndLinkedChatLog = "バトルログ・リンク付き行・ログ設定",
        SurfaceSocial = "エモート・FC・グランドカンパニー",
        SurfaceHousing = "ハウジング・無人島",
        SurfacePortraits = "ポートレート・グルポ",
        SurfaceGoldSaucer = "ゴールドソーサー・ミニゲーム",
        SurfaceOthers = "その他（残りのシート）",
        TabOtherSurfaces = "その他の画面",
        OtherSurfacesHint = "これらの画面にはまだオーバーレイがありません。オフはゲームの原文、ゲームページはネイティブページを使います。",

        OpenSetup = "セットアップを再実行",
        FirstRunTitle = "Sinophone セットアップ",
        FirstRunIntro = "Sinophone が中国語を表示する方法を選んでください。後で変更できます。",
        FirstRunFontHint = "ネイティブ表示はゲームフォントで中国語を描画します。先に中国語フォント MOD を入れるか、オーバーレイを選んでください。",
        FirstRunNativeStory = "ネイティブストーリー（推奨）",
        FirstRunNativeStoryHint = "ストーリー会話はゲーム自身のページを使います。敏感な UI、名前、アイテム、アクション、マップはテキストまたはオーバーレイを使います。",
        FirstRunNativeText = "ネイティブテキスト",
        FirstRunNativeTextHint = "ゲームデータを元のままにし、ゲーム自身のウィンドウに中国語を書き込みます。",
        FirstRunOverlay = "オーバーレイ",
        FirstRunOverlayHint = "プラグインのオーバーレイを使います。Talk 以外のストーリー会話は英語のままです。",
        FirstRunApply = "適用",
        FirstRunLater = "後で",
        FirstRunWarning = "Questionable、AutoDuty、TextAdvance は翻訳されたスクリプトページを読む場合があります。互換プロファイルは後で追加します。",
        FirstRunRestart = "ネイティブページを適用した後、ゲームを再起動してください。",

        SetupSubtitle = "セットアップウィザード",
        SetupStepLanguage = "UI 言語",
        SetupStepFont = "ゲームフォント",
        SetupStepSource = "中国語の種類",
        SetupStepMode = "表示モード",
        SetupStepSummary = "確認",
        SetupBack = "戻る",
        SetupNext = "次へ",
        SetupFinish = "完了して適用",
        SetupSkip = "今はスキップ",
        SetupLanguageTitle = "設定ウィンドウの言語を選択",
        SetupLanguageIntro = "選ぶとすぐに切り替わります。翻訳データの種類（繁体字・簡体字）は次の手順で選べます。",
        SetupOverviewTitle = "Sinophone へようこそ",
        SetupOverviewBody = "ゲームフォントで中国語が表示できるかを確認し、翻訳データの種類と表示モードを設定します。",
        SetupFontPreviewTitle = "ゲーム内ネイティブウィンドウ表示テスト",
        SetupFontPreviewInstructions = "ゲーム画面に表示されている FFXIV ネイティブ通知ウィンドウと下の見本を見比べてください。",
        SetupFontReferenceLabel = "見本（「=」や四角ではなく漢字が表示される必要があります）：",
        SetupFontShowNative = "ゲーム内プレビューを表示",
        SetupFontTestNative = "ゲーム内でフォントをテスト",
        SetupFontLoginRequired = "ゲーム内のネイティブプレビューを表示するにはキャラクターでログインするか、下の自動判定結果を確認してください。",
        SetupFontQuestion = "FFXIV のネイティブウィンドウで中国語がはっきり読めますか？",
        SetupFontYes = "はい — 中国語が正しく表示されている",
        SetupFontYesHint = "中国語対応フォント MOD または Sinophone フォントパックがすでに有効です。",
        SetupFontNo = "いいえ — 「=」や四角になる（内蔵 CJK フォントを入れる）",
        SetupFontNoHint = "Sinophone の Source Han Sans フォントパックをダウンロードするか、.ttmp2 を読み込みます。",
        SetupFontOverlay = "ゲームフォントを変更せずオーバーレイのみ使う",
        SetupFontOverlayHint = "ゲームフォントは変更せず、Sinophone のオーバーレイウィンドウのみで表示します。",
        SetupFontInstallTitle = "ゲームフォント置換の導入と有効化",
        SetupFontDownloadButton = "Sinophone CJK フォントをダウンロードして有効化",
        SetupFontReadyPending = "フォントパック（{0}）の準備が完了しました。ゲーム再起動後に有効になります。",
        SetupFontPenumbraHint = "Penumbra がフォントを置換しているため、内蔵のフォント置換はオフのままになります。",
        SetupFontNextBlockedHint = "続けるにはフォントパックを導入するか、上の「オーバーレイのみ使う」を選んでください。",
        SetupSourceDataNote = "設定完了後、ixion の公式ゲーム翻訳データがバックグラウンドで自動ダウンロードされます。",
        SetupBadgeRecommended = "推奨",
        SetupBadgeNoRestart = "再起動不要",
        SetupBadgeRestartRequired = "要再起動",
        SetupShowEnglishShortNames = "短い名前に英語を併記する（中文 (English)）",
        SetupShowEnglishShortNamesHint = "ネームプレート・アイテム・アクション・ステータス・地名・クエスト・コンテンツ名に括弧付きで英語を残します。",
        SetupSummaryTitle = "設定の確認",
        SetupSummaryLanguage = "UI 言語",
        SetupSummaryFont = "ゲームフォント",
        SetupSummarySource = "中国語ソース",
        SetupSummaryMode = "表示モード",
        SetupSummaryBilingual = "英語併記",
        SetupSummaryData = "翻訳データ",
        SetupSummaryBilingualOn = "併記：中文 (English)",
        SetupSummaryBilingualOff = "中国語のみ",
        SetupSummaryFontExisting = "既存のゲームフォントを使用（中国語グリフ確認済み）",
        SetupSummaryFontPackPending = "フォントパック導入済み（{0}・再起動後に有効）",
        SetupSummaryFontOverlay = "オーバーレイのみ（ゲームフォント変更なし）",
        SetupSummaryRestartNote = "導入したフォントパックやフルネイティブページを反映するため、完了後にゲームを再起動してください。",

        TabTranslation = "翻訳",
        TabAppearance = "外観",
        TabGameFont = "ゲームのフォント",

        SectionInterface = "インターフェース",
        InterfaceLanguageLabel = "言語",
        InterfaceLanguageHint =
            "設定ウィンドウのみ変わります。翻訳は下の中国語テキストのソースに従います。",
        InterfaceLanguageAuto = "Dalamud に合わせる",
        LanguageEnglish = "英語",
        LanguageSimplifiedChinese = "簡体字中国語",
        LanguageTraditionalChinese = "繁体字中国語",
        LanguageJapanese = "日本語",

        GeneralEnable = "翻訳を有効にする",
        SectionChineseSource = "中国語テキストのソース",
        GeneralSourceHelp =
            "翻訳を提供する公式ゲームバージョンを選択します。" +
            "TC は台湾・香港向けの繁体字中国語版、CN は中国本土向けの簡体字中国語版です。",
        VariantTraditional = "繁体字中国語（TC）",
        VariantTraditionalHint = "台湾 / 香港のゲームバージョン",
        VariantSimplified = "簡体字中国語（CN）",
        VariantSimplifiedHint = "中国本土のゲームバージョン",
        GeneralFallback = "行がないときにもう一方のバージョンを使う",
        GeneralFallbackHint =
            "不足している行で繁体字と簡体字が混在することがあります。既定ではオフです。" +
            "2 つのデータファイルを読み込むため、わずかな行のために読み込み時間が倍になります。",
        SectionConversion = "表示テキストを変換",
        GeneralConversionHelp =
            "任意。参照後の文字だけを変え、翻訳を提供するゲームバージョンは変わりません。",
        ConversionNone = "変換しない（公式テキストのまま）",
        ConversionToTraditional = "簡体字から繁体字（CN → TC）",
        ConversionToSimplified = "繁体字から簡体字（TC → CN）",
        SectionFontOverlay = "フォントとオーバーレイ",
        FontSize = "フォントサイズ",
        OverlayOpacityDefault = "背景の不透明度（既定）",
        CustomFontPath = "カスタムフォントのパス（任意、.ttf/.ttc/.otf）",
        SectionColors = "色（既定）",
        ColorNpcName = "NPC 名",
        ColorTranslatedText = "翻訳テキスト",
        ColorOriginalText = "原文",
        GeneralColorHint =
            "各名前コンポーネントの「英語名も表示」スイッチは「コンポーネント」タブにあります。",
        SectionSharedActions = "共通の操作",
        UseDefaultColorsAll = "すべてのコンポーネントに既定の色を使う",
        ResetAll = "すべての設定をリセット",

        TabTalk = "会話",
        TabSubtitles = "字幕",
        TabChatBubbles = "チャットバブル",
        TabBattleTalk = "バトルテキスト",
        TabSelection = "選択",
        TabNameplates = "ネームプレート",
        TabItemName = "アイテム名",
        TabNames = "名前",

        TalkEnable = "会話ウィンドウの翻訳を有効にする",
        SectionMode = "モード",
        ModeOverlay = "オーバーレイ",
        ModeNative = "互換ネイティブ（他プラグイン対応）",
        TalkNativeWarning =
            "ネイティブモードはゲーム自身の会話ボックスと字幕帯に中国語を書き込みます。" +
            "ゲームのフォントには中国語の字形がないため、先に CJK フォント（フォント MOD、" +
            "または設定で追加したフォントパック）を導入してください。",
        OpenFontGuide = "フォント設定ガイドを開く",
        GameFontInGeneral = "ゲームのフォント設定は「一般」→「ゲームのフォント」にあります。",
        GameFontHint =
            "ネイティブモードは中国語の字形がないゲーム自身のフォントで描画します。" +
            "Penumbra か TexTools で中国語の字形を含むフォントを導入するか、" +
            "下からフォントパックを追加することもできます。" +
            "ゲームのフォントはすべてのネイティブ表示とゲーム全体で共有されます。",
        SectionFontPacks = "追加したフォントパック",
        FontPackHint =
            "グローバル版向けの .ttmp2 フォントパックを追加するか、上の Sinophone CJK フォントをダウンロードしてください。" +
            "追加したパックはプラグインフォルダーにコピーされるため、ダウンロードした .ttmp2 は削除できます。" +
            "ゲームは次回起動時に選択したパックを読み込みます。" +
            "プラグインはフォントデータを同梱しません。",
        UseOriginalFont = "ゲーム本来のフォントを使う",
        AddFontPack = ".ttmp2 フォントパックを追加",
        AddingFontPack = "フォントパックを追加しています...",
        RemoveFontPack = "削除",
        FontPacksEmpty = "追加したフォントパックはまだありません。",
        DownloadCjkFont = "Sinophone CJK フォントをダウンロード",
        DownloadingCjkFont = "フォントパックをダウンロードしています...",
        CjkFontHint =
            "Sinophone CJK フォントパックは Source Han Sans を基に SIL Open Font License で提供されます。\n" +
            "会話、ウィンドウのタイトル、タブ、名前、ツールチップをカバーします。" +
            "一度ダウンロードすれば、追加したパックと同じように選択できます。",
        CjkFontLicense = "フォントライセンス（SIL OFL）",
        FontPackPartialCoverage =
            "このパックはゲーム内の一部フォントファミリーが英数字のみです（{0}）。" +
            "ウィンドウのタイトル、タブ、一部の HUD 表示に欠字記号が出る場合があります。" +
            "すべて表示するには Sinophone CJK フォントをダウンロードしてください。",
        FontApplyReload = "フォントを適用して再読込",
        FontReloadNow = "ゲームフォントを再読込",
        FontPendingApplyHint = "フォント選択が変更されました。「フォントを適用して再読込」で今すぐ反映できます（再起動不要）。",
        SectionDisplay = "表示",
        ShowSpeakerName = "話者名を表示",
        ShowSpeakerNameEnglish = "話者の英語名も表示",
        ShowSpeakerNameHint = "中国語名は英語名とともに括弧内に表示されます。",
        HideWhenNoTranslation = "翻訳がないときは隠す",
        HideWhenNoTranslationHint =
            "オフのとき、翻訳のない行は英語の原文に戻ります。" +
            "オーバーレイは 2 言語を同時に表示しません。",
        SectionOtherReaders = "他の読み取り側が見る内容",
        OtherReadersHint =
            "画面には常に中国語が表示されます。「英語の原文」を選ぶと他のプラグインやゲームログは" +
            "英語のまま読み取り、「中国語訳」を選ぶと翻訳後のテキストを共有します。",
        ShareOriginal = "英語の原文",
        ShareTranslation = "中国語の翻訳",
        SectionOverlayPosition = "オーバーレイの位置",
        LockOverlay = "オーバーレイの位置を固定",
        Clickthrough = "クリックを透過",
        OverlayWidth = "幅",
        OverlayOffsetX = "横方向のオフセット（0 = 中央）",
        OffsetFromBottom = "画面下端からの距離",
        AnchorOverlayBottom = "テキストが増えたら最終行を固定",
        PreviewOverlay = "オーバーレイをプレビュー",
        ResetTalkLayout = "会話のレイアウトをリセット",
        SectionAppearance = "外観",
        UseDefaultAppearance = "既定の色と不透明度を使う",
        FollowingDefaults = "「一般」→「外観」の既定値に従っています。",
        ColorSpeakerName = "話者名",
        ColorUntranslatedFallback = "未翻訳のフォールバック",
        BackgroundOpacity = "背景の不透明度",

        SubtitleEnable = "会話の字幕の翻訳を有効にする",
        SubtitleHint = "字幕は会話オーバーレイの外観を使います。",
        ResetSubtitleLayout = "字幕のレイアウトをリセット",

        BubbleEnable = "NPC のチャットバブルを翻訳",
        BubbleHint = "中国語は NPC の頭上のゲーム自身のバブルに書き込まれます。",
        BubbleWarning =
            "チャットバブルはゲーム自身のフォントを使い、CJK フォント（フォント MOD、" +
            "または設定で追加したフォントパック）が必要です。" +
            "バブルのレイアウトはまだゲーム内で確認中のため、既定ではオフです。",

        BattleTalkEnable = "バトルテキストを翻訳",
        BattleTalkHint =
            "ボスの叫び、ダンジョンのナレーション、任務 NPC のセリフを、画面上部の" +
            "ゲーム自身のボックスに表示します。名前は「会話」タブの話者名設定に従います。",
        BattleTalkWarning =
            "バトルテキストはゲーム自身のフォントを使い、CJK フォント（フォント MOD、" +
            "または設定で追加したフォントパック）が必要です。" +
            "翻訳のない行は英語のままですが、スイッチを切ったときに画面に出ている行も" +
            "英語のままです。既定ではオフです。",

        SelectionEnable = "選択ダイアログの翻訳を有効にする",
        SelectionWarning =
            "選択ダイアログはオーバーレイなしでその場で翻訳されます。" +
            "CJK フォント（フォント MOD、または設定で追加したフォントパック）が必要で、" +
            "ないと中国語が欠字記号で表示されます。",
        SelectionHint = "プロンプトと選択肢のラベルはゲーム自身のダイアログ内で置き換えられます。",
        SelectionAdvanced = "詳細設定：ダイアログの種類を選ぶ",
        SelectionYesNo = "はい / いいえのプロンプト",
        SelectionString = "テキスト選択肢のリスト",
        SelectionIcon = "アイコン選択肢のリスト",
        SelectionOk = "OK のみのプロンプト",
        SelectionCutScene = "カットシーンの選択",

        NameplateWarning =
            "中国語名は、見えているすべての NPC やオブジェクト（召喚ベル、カンパニーチェスト、" +
            "扉など）の上のゲーム自身のネームプレートに書き込まれます。" +
            "CJK フォント（フォント MOD、または設定で追加したフォントパック）が必要で、" +
            "ないと名前が欠字記号で表示されます。ゲーム設定でネームプレートを表示しておく" +
            "必要があります。",
        NameplateEnable = "ネームプレートに中国語名を表示",
        NameplateHint =
            "ターゲットだけでなく、見えているすべてのネームプレートが翻訳されます。" +
            "プレイヤー名は翻訳されません。",
        NameplateShowEnglish = "英語名も表示",
        BilingualHint = "英語名は中国語名の後に括弧でくくられ、同じ行に表示されます。",
        NamesHint = "名前を表示するすべての画面です。行ごとにモードと英語表示のスイッチがあります。",
        NamesNativeWarning =
            "ネイティブモードはゲーム自身のウィンドウに中国語を書き込みます。ゲームのフォントには" +
            "中国語の字形がないため、先に CJK フォント（フォント MOD、または設定で追加した" +
            "フォントパック）を導入してください。",
        ShowEnglishColumn = "英語名も表示",

        ItemEnable = "マウスを合わせたアイテムの中国語名を表示",
        ItemNative = "ネイティブのアイテムツールチップ",
        ItemNativeWarning =
            "ネイティブモードはゲーム自身のアイテムツールチップに名前を書き込みます。" +
            "ゲームのフォントには中国語の字形がないため、先に CJK フォント（フォント MOD、" +
            "または設定で追加したフォントパック）を導入してください。",
        ItemNativeFallback = "プラグインが書き込めないツールチップはオーバーレイに戻ります。",
        ItemOverlayHint = "名前はマウスに追従し、アイテムツールチップの上に表示されます。",
        SectionLanguage = "言語",
        ItemChineseOnly = "中国語のみ",
        ItemBoth = "中国語と英語",
        ItemNativeAppearance = "ネイティブモードはゲーム自身の色とサイズで名前を描画します。",
        ColorTranslatedName = "翻訳名",
        ColorEnglishName = "英語名",

        DataDownloadOnLoad = "読み込み時にデータ更新をダウンロード",
        DataDownloadOnLoadHint =
            "バックグラウンドで実行します。新しいデータの準備ができるまで、古いデータを" +
            "使い続けます。",
        DataDownloadBoth = "両方の言語バリアントをダウンロード",
        DataDownloadBothHint =
            "オフでは選択したバリアントのみをダウンロードします。フォールバックは、" +
            "もう一方のバリアントがすでにディスクにある場合のみ使います。",
        Cancel = "キャンセル",
        DownloadUpdate = "更新をダウンロード",
        DownloadOrUpdate = "データをダウンロード / 更新",
        CheckForUpdates = "更新を確認",

        LogsIntro =
            "プラグイン自身のどのメッセージを Dalamud のプラグインログに表示するか選びます。" +
            "各スイッチは 1 つのグループの詳細メッセージを隠します。警告とエラーは常に表示されます。",
        ShowEveryGroup = "すべてのグループを表示",
        HideEveryDetail = "すべての詳細メッセージを隠す",
        SectionGroups = "グループ",
        LogDialogue = "会話の照合",
        LogDialogueHint = "会話と字幕の各行と、それを解決した照合。",
        LogNativeText = "ネイティブテキスト",
        LogNativeTextHint = "ゲーム自身のウィンドウへの書き込みと、ゲームフォントの置き換え。",
        LogSelection = "選択ダイアログ",
        LogSelectionHint = "プラグインが翻訳する各プロンプトと選択肢。",
        LogNameplates = "ネームプレート",
        LogNameplatesHint = "ネームプレートに書き込む名前ごとに 1 行。",
        LogItemNames = "アイテム名",
        LogItemNamesHint = "翻訳が見つからなかったアイテム名の照合。",
        LogData = "翻訳データ",
        LogDataHint = "読み込み、インデックス作成、ダウンロード確認。",
        LogPlugin = "プラグイン",
        LogPluginHint = "読み込み、読み込み解除、設定変更。",

        StatusWarning =
            "早期開発中です。一部の NPC 会話は検出されず、" +
            "どのゲームデータにもないテキストは翻訳されません。",
        StatusActive = "有効",
        StatusPaused = "停止中",

        StatusNoData =
            "翻訳データが読み込まれていません。設定で「データをダウンロード / 更新」を" +
            "使ってください。",
        StatusFont = "フォント：{0}",
        StatusFontMissing = "フォント：見つかりません（中国語が四角で表示される場合があります）。",
        StatusSystemFontSuffix = "（システムフォント）",
        StatusVariantSimplified = "簡体字",
        StatusVariantTraditional = "繁体字",
        StatusFallbackSuffix = " + フォールバック",
        StatusSummary = "{0}：会話 {1:N0} 件、名前 {2:N0} 件。\n{3}",
        DataSourceBuiltIn = "翻訳データがまだありません。下で ixion データをダウンロードしてください。",
        DataSourceMissingVariant = "ダウンロード済みの ixion データを使っています。もう一方のバリアントがありません。",
        DataSourceSelectedOnly = "ixion データ（{0}）を使っています（選択中のバリアントのみ）。",
        DataSourceBoth = "ixion データ（{0}）を使っています。",
        DataSourceUnknownVersion = "不明なバージョン",
        DataSourceVersion = "バージョン {0}",
        AboutText = "Sinophone {0}、作者 {1}",
    };
}
