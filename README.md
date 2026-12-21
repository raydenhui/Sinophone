# Sinophone

[English](README.en.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.md)

> **FFXIV (Final Fantasy XIV) Dalamud Chinese translation plugin** — official Simplified (CN) and Traditional (TC) Chinese localization for the global client, with overlay and native in-game UI modes.

一個 [Dalamud](https://github.com/goatcorp/Dalamud) 插件，為 **Final Fantasy XIV**（FFXIV / FF14）國際服顯示遊戲文字的官方繁體（TC／繁中）或簡體（CN／簡中）中文翻譯（中文化／漢化）。

Sinophone 在**組件**分頁中將 41 個組件分為三大類（10 個可展開群組與 6 個獨立項目）：

- **劇情與對話**：劇情對話、過場字幕、戰鬥台詞、NPC 頭上對話氣泡、選擇對話框，以及任務、日誌、人物誌與野外活動。
- **名稱與世界**：NPC、敵人、互動目標、寵物與坐騎名稱、道具提示／商店／分類／製作筆記、技能與狀態、地圖／地名與遠征，並提供**顯示英文**開關以並排顯示雙語名稱（`中文 (English)`）。
- **系統與介面**：選單與教學、副本與成就、聊天記錄、社交／房屋／肖像／金碟遊樂場，以及其他遊戲文字。

各組件在不同模式下的完整對應視窗、表格範圍與**顯示英文**行為，請見 [Component Coverage Reference](docs/component-coverage.md)（英文）。

每個元件都可選擇三種顯示模式（或直接套用 4 組快速預設）：

- **完全原生**：直接替換遊戲自身的資料頁面，涵蓋範圍最廣、速度最快。需要中文字型。點一下**套用遊戲頁面**即可立即切換尚未載入與延遲載入的表格；遊戲啟動時已載入的表格仍需重新啟動遊戲更新。
- **相容原生**：在畫面繪製時將中文寫入遊戲原本的視窗，不改動遊戲資料，其他插件仍會讀到原文。需要中文字型。
- **覆蓋視窗**：由插件自行繪製視窗並使用 Windows 字型顯示中文，不需設定遊戲字型。

## 安裝

Sinophone 不在 Dalamud 官方插件清單中。請把它加入自訂插件來源：

1. 開啟 Dalamud 設定（`/xlsettings`），前往 **Experimental** → **Custom Plugin Repositories**。
2. 加入 `https://raw.githubusercontent.com/raydenhui/Sinophone/main/pluginmaster.json` 並儲存。
3. 開啟插件安裝程式（`/xlplugins`），搜尋 **Sinophone** 並安裝。

第一次載入時會開啟設定精靈，引導你完成：

1. **設定介面語言**（繁體中文、簡體中文、英文或日文）。
2. **即時遊戲字型檢查**，可直接一鍵下載並即時熱重載 Sinophone 內建中文字型包（無需重新啟動遊戲；或選擇僅覆蓋視窗，不更動遊戲字型）。
3. **中文文字來源**：官方繁體中文（TC）或簡體中文（CN），並可選用備援版本與 OpenCC 簡繁轉換。
4. **顯示模式預設**：**相容模式**（預設）、**劇情優先（插件相容）**、**全中文**或**僅覆蓋視窗**。

完成設定後，Sinophone 會自動從 [ixion](https://github.com/thewakingsands/ixion) 下載官方 CN/TC 遊戲資料並在背景建立索引。若下載失敗，執行 `/sinophone`，前往**資料**分頁，點一下 **下載 / 更新資料**。

## 字型設定

覆蓋視窗不需要這一步：它會直接從 Windows 載入中文字型（或使用**外觀**分頁中指定的 `.ttf`/`.ttc`/`.otf` 字型檔）。

原生模式會把中文直接寫入遊戲本身的視窗。由於國際服原版字型沒有中文字元，需要安裝中文字型包。

### Sinophone 中文字型包（建議）

Sinophone 內建一鍵下載的中文字型包，以 [Source Han Sans（思源黑體）](https://github.com/adobe-fonts/source-han-sans)（SIL 開放字型授權）製作。單一字型包同時涵蓋繁體與簡體中文，完整支援對話、視窗標題、分頁標籤、名稱、提示文字與標題畫面。

1. 在首次設定精靈中直接下載，或執行 `/sinophone`，前往**遊戲字型**分頁並點一下**下載 Sinophone 中文字型**。
2. 點一下**套用並重載字型**即可立即載入——無需重新啟動遊戲。

不需要任何模組管理器。若要隨時切回原版字型，在**遊戲字型**中選取**使用遊戲原字型**並點一下**套用並重載字型**即可。

### 使用自訂字型包或模組（選用）

如果你想使用自己的 `.ttmp2` 中文字型包：

- **內建載入**：執行 `/sinophone`，開啟**遊戲字型**分頁，點一下**新增 .ttmp2 字型包**，選取後點一下**套用並重載字型**（無需重新啟動遊戲）。
- **Penumbra 或 TexTools**：若你已透過 [Penumbra](https://github.com/xivdev/Penumbra) 或 [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) 安裝中文字型模組，將 Sinophone 的內建字型維持在**使用遊戲原字型**即可。

## 相容性

- **覆蓋視窗**與**相容原生**（**相容模式**與**劇情優先**預設）會保留插件敏感的遊戲原始資料，因此其他 Dalamud 插件仍會讀到遊戲原文。
- **完全原生**（**全中文**預設）會直接替換遊戲的表格頁面以達到完整介面與劇情翻譯；其他讀取這些表格的插件會看到中文。

你隨時可以在 `/sinophone` → **組件**中切換預設方案，或按分類與單一組件個別調整模式（各組件覆蓋範圍與插件相容說明見 [Component Coverage Reference](docs/component-coverage.md)）。變更**完全原生**頁面設定後，點一下**套用遊戲頁面**（僅在有待套用的變更時顯示）即可立即套用尚未載入與延遲載入的表格；遊戲啟動時已載入的表格仍需重新啟動遊戲才會重新整理。

## 遊戲語言支援

遊戲客戶端可使用 **英文、日文、德文或法文**，翻譯一律為中文（TC 或 CN）。

表格文字、名稱、道具、過場字幕與腳本台詞都會直接比對目前客戶端語言的遊戲資料。僅有少數從畫面文字解析的動態選擇對話框數值（例如日期或時間）仰賴英文或日文格式，因此德文或法文客戶端上的這類提示可能保持原文。

設定視窗預設跟隨 Dalamud 介面語言，並支援繁體中文、簡體中文、英文和日文。

## 需求

- Windows 版 **Final Fantasy XIV** 國際服客戶端與 **XIVLauncher / Dalamud**（API 15）
- 選用：原生模式需要的中文字型（可於插件內一鍵下載，見[字型設定](#字型設定)）

## 狀態

Sinophone 已可日常正常使用。由於 CN 與 TC 遊戲版本進度落後於國際服更新，新增或改寫的台詞在 CN/TC 資料更新前可能會維持原文。設定與快取格式在版本之間仍可能變動。

若發現未翻譯的台詞、顯示異常，或有功能建議，歡迎開啟 [issue](https://github.com/raydenhui/Sinophone/issues)。

## 致謝

Sinophone 建立在他人的成果之上。感謝：

- [Dalamud](https://github.com/goatcorp/Dalamud)：插件框架、addon 生命週期事件與 ImGui 封裝。
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)：原生模式讀寫的遊戲結構。
- [ImGui](https://github.com/ocornut/imgui)：覆蓋視窗與設定介面。
- [ixion](https://github.com/thewakingsands/ixion)：官方 CN 與 TC 遊戲資料封存檔。
- [Source Han Sans](https://github.com/adobe-fonts/source-han-sans)：Sinophone 中文字型包使用的字型。
- [OpenCC](https://github.com/BYVoid/OpenCC)：簡繁轉換表。見 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) 與 [Penumbra](https://github.com/xivdev/Penumbra)：選用的自訂字型模組安裝方式。
- [FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP)：工作表清單，以及哪些遊戲文字值得翻譯的參考。
- [Echoglossian](https://github.com/lokinmodar/Echoglossian)：這個插件的想法來源。
- [fftrans](https://github.com/raydocs/fftrans)：另一個獨立的 Talk 處理器，確認了相同的重新寫入方式。

中文文字本身來自遊戲官方的簡體與繁體在地化內容。

## 授權

Apache-2.0 — 見 [LICENSE](LICENSE) 與 [NOTICE](NOTICE)。
