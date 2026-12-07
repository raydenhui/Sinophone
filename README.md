# Sinophone

[English](README.en.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.md)

> **FFXIV (Final Fantasy XIV) Dalamud Chinese translation plugin** — official Simplified (CN) and Traditional (TC) Chinese localization for the global client, with overlay and native in-game UI modes.

一個 [Dalamud](https://github.com/goatcorp/Dalamud) 插件，為 **Final Fantasy XIV（FFXIV / FF14）**國際服顯示遊戲文字的官方繁體（TC／繁中）或簡體（CN／簡中）中文翻譯（中文化／漢化）。涵蓋：

- 劇情對話由遊戲自己的表格頁面提供，或顯示在覆蓋視窗／原生文字中。
- 過場字幕在字幕列上方顯示，或直接寫入遊戲本身的字幕列。
- 戰鬥台詞：首領、副本旁白或任務 NPC 在畫面頂端顯示的大字。
- NPC 頭上的對話氣泡。
- 選擇對話框，例如是／否、選項清單與圖示選項。
- NPC 與物件上方的姓名板。
- 道具提示中的道具名稱。

所有 16 個元件依「劇情與對話」、「名稱與世界」、「系統與介面」（含覆蓋剩餘表格的「其他」）分為三大類，集中在**元件**分區中，提供 4 組快速預設方案、大類批次模式切換（完全原生、相容原生、覆蓋視窗、關閉），以及名稱、道具、技能與地名的**顯示英文**開關。

覆蓋視窗不需要字型模組：它由插件自行繪製，並從 Windows 載入中文字型。只有原生模式需要中文字型，因為它會把中文寫入遊戲本身的視窗（見[字型設定](#字型設定)）。

## 遊戲語言支援

遊戲客戶端可以使用 **英文、日文、德文或法文**，翻譯一律為中文。

工作表文字、名稱、道具名稱與過場字幕都以遊戲自己的資料列 ID 比對，因此在任何客戶端語言下都能運作。任務腳本台詞在遊戲提供 ID 時會用 ID 比對；沒有 ID 時，仍以英文腳本匯出作為比對依據，所以日文、德文或法文客戶端可能漏掉該行。選擇對話框有少數數值是以英文或日文的格式從畫面上讀取，因此德文或法文的提示也可能保持原文。

設定視窗是獨立的。它跟隨 Dalamud 自己的介面語言，並提供英文、簡體中文、繁體中文和日文。若想讓設定視窗使用其他語言，可以在插件設定中更改。

## 相容性

覆蓋視窗與原生文字模式保留遊戲原始表格資料，因此其他插件仍會讀到遊戲自己的文字。原生頁面模式會替換遊戲的表格頁面，其他插件讀取這些表格時會看到中文。第一版設定會讓敏感介面、名稱、道具、技能與地圖維持文字或覆蓋視窗。腳本頁面的相容模式會在劇情覆蓋率驗證後加入。

## 需求

- Dalamud API 15（`Dalamud.NET.SDK/15.0.0`）
- .NET 10（`net10.0-windows7.0`）
- 選用：原生模式需要的中文字型（見[字型設定](#字型設定)）

## 安裝

Sinophone 不在 Dalamud 官方插件清單中。請把它加入自訂插件來源：

1. 開啟 Dalamud 設定（`/xlsettings`），前往 **Experimental** → **Custom Plugin Repositories**。
2. 加入 `https://raw.githubusercontent.com/raydenhui/Sinophone/main/pluginmaster.json` 並儲存。
3. 開啟插件安裝程式，搜尋 **Sinophone** 並安裝。

第一次載入時會開啟設定精靈。它會詢問語言、字型選擇、中文來源和四組預設之一：**全中文**、**相容模式（劇情與名稱）**、**僅看劇情（精簡）**或**僅覆蓋視窗（無需字型模組）**。預設是**相容模式**。所有預設都需要官方 CN/TC 遊戲資料，因此精靈會下載這些資料（約 60 MB）並在背景建立索引。若下載失敗，執行 `/sinophone` 並點一下 **Download / update data**。

## 字型設定

覆蓋視窗不需要這一步：它會從 Windows 載入中文字型（或使用插件設定中的字型路徑）。以下設定只給原生模式使用：原生模式會把翻譯寫入遊戲本身的視窗，需要遊戲自己畫出中文。

遊戲的字型檔沒有中文字元，因此要用涵蓋所有遊戲內文字字型表的字型包取代。

### Sinophone 中文字型包（建議）

插件可以下載以 Source Han Sans 製作的字型包；Source Han Sans 採用 SIL 開放字型授權。開啟設定側邊欄中的 **「遊戲字型」**，點一下 **「下載 Sinophone 中文字型」**。單一字型包同時涵蓋繁體與簡體中文，並支援對話、視窗標題、分頁標籤、名稱和提示文字。字型包會下載一次到插件資料夾，並像其他字型包一樣供選取；重新啟動遊戲即可套用。字型包內附授權條款。

### 其他字型包（AtmoOmen/FFXIVFonts）

你也可以透過 TexTools、Penumbra 或插件的內建字型替換（見下文）使用自己的 `.ttmp2` 字型包。

[AtmoOmen/FFXIVFonts](https://github.com/AtmoOmen/FFXIVFonts) 的字型包在國際服上有兩個限制：

- 只有四個資料夾提供 `(Global)` 版本（`FangZhengHeiTi Bold`、`Sarasa Mono SC Bold`、`SimHei Bold`、`Source Han Sans SC Bold`）。其餘版本替換的是中國服的 `chnaxis_*` 與 `font_chn_*`，國際服不會載入這些檔案，因此遊戲字型不會改變。
- 這四個 `(Global)` 版本都只有簡體中文，而且只在 `axis_*` 與 `_lobby` 字型表裡放入中文字形。遊戲內的裝飾字型表（`jupiter_*`、`miedingermid_*`、`trumpgothic_*`）仍是純拉丁字元，所以對話和標題畫面能正常顯示中文，但視窗標題、分頁標籤和部分介面文字會顯示缺字符號（`--`）。

如果想在安裝前檢查任何 `.ttmp2` 字型包是否涵蓋所有文字字型表，可執行 `pwsh -File scripts/Test-FontPack.ps1 -Path <pack>.ttmp2`。

### TexTools

1. 安裝 [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI/releases)。
2. 匯入 `.ttmp2`，讓它修改遊戲檔案。

### Penumbra

1. 安裝 [Penumbra](https://github.com/xivdev/Penumbra) 並啟用。
2. 匯入同一個 `.ttmp2` 並啟用。若字型沒有改變，開啟 Penumbra 的 **Settings** 分頁，前往 **Advanced**，點一下 **Reload Fonts**，不需重啟遊戲。

Penumbra 的集合（collection）是按角色分開的。若模組已啟用但遊戲仍缺少中文字形，請檢查目前角色使用的集合。

### 裝好之後

完全原生頁面模式預設為關閉，直到某個預設或某個介面開啟它。首次設定會詢問你能否用目前遊戲字型閱讀中文、是否下載內建字型包，或選擇僅覆蓋視窗預設。它會顯示即時字型預覽，但不會自動偵測字型，所以由你決定；之後可在 `/sinophone` 中逐項更改。若沒有字型包或模組，相容原生模式的每一行都會顯示缺字符號，而不是中文。

### 內建字型替換

插件可以自己提供字型，不需要模組管理器。執行 `/sinophone`，開啟設定側邊欄中的 **「遊戲字型」**，點一下 **「新增 .ttmp2 字型包」**，選擇 `.ttmp2`。字型包會複製到插件資料夾，之後可以刪除下載的檔案。在清單中選取該字型包（或 **「使用遊戲原字型」**），重新啟動遊戲即可套用。插件不附帶字型資料。預設為關閉：尚未新增字型包時會使用遊戲原字型。

## 狀態

Sinophone 現在已可正常使用。偶爾還是會遇到錯誤與缺漏：CN 與 TC 的資料匯出進度落後於線上遊戲，因此新增或改寫的台詞可能沒有翻譯，部分介面也仍是遊戲原文。設定與翻譯資料格式在版本之間仍可能變動。

若某一行沒有翻譯，或發現顯示異常，請開啟 [issue](https://github.com/raydenhui/Sinophone/issues)。也歡迎在同一個地方提出功能需求。

## 致謝

Sinophone 建立在他人的成果之上。感謝：

- [Dalamud](https://github.com/goatcorp/Dalamud)：插件框架、addon 生命週期事件與 ImGui 封裝。
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs)：原生模式讀寫的遊戲結構。
- [ImGui](https://github.com/ocornut/imgui)：覆蓋視窗。
- [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn) 與
  [ffxiv-datamining-tc](https://github.com/thewakingsands/ffxiv-datamining-tc)：中文遊戲資料。
- [xivapi/ffxiv-datamining](https://github.com/xivapi/ffxiv-datamining)：英文 CSV 與腳本匯出。
- [OpenCC](https://github.com/BYVoid/OpenCC)：簡繁轉換表。見 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- [AtmoOmen/FFXIVFonts](https://github.com/AtmoOmen/FFXIVFonts)：讓遊戲能畫出中文的字型模組包。
- [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) 與
  [Penumbra](https://github.com/xivdev/Penumbra)：安裝該字型模組包的方式。
- [FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP)：工作表清單，以及哪些遊戲文字值得翻譯的參考。
- [Echoglossian](https://github.com/lokinmodar/Echoglossian)：這個插件的想法來源。
- [fftrans](https://github.com/raydocs/fftrans)：另一個獨立的 Talk 處理器，確認了相同的重新寫入方式。

中文文字本身來自遊戲官方的簡體與繁體在地化內容。

## 授權

Apache-2.0 — 見 [LICENSE](LICENSE) 與 [NOTICE](NOTICE)。
