# 以撒模組管理器 Isaac Mod Manager

《The Binding of Isaac: Repentance / Repentance+》的模組管理器，Windows 用，介面有繁體中文、簡體中文和英文。
模組很多、常常要換一組來玩的人，可以用它存組合、一鍵切換。

[English](#english)｜[简体中文](#简体中文)

![深色主題](docs/dark.png)

（圖中的模組都是示範用的，不是真的模組。）

## 功能

- **組合**：把目前開著的模組存成一組，之後一鍵切換。還沒套用的變更、存好組合之後才加入的模組，切換時都會先問你。也能幫每個組合建立桌面捷徑。
- **分享代碼**：把模組清單變成一串英文數字，貼給別人就能套用。對方貼上後會列出哪些模組沒裝，可以逐一打開工作坊頁面訂閱，也能存成組合。代碼只有清單名稱和工作坊編號，不含模組設定，不在工作坊的模組也不會放進去。
- **自動判斷類型**：看模組的檔案和說明，分成新內容、功能、美化、音樂音效、翻譯、前置工具，並寫出理由。不用連網，也不會執行模組的程式。沒把握的會加「？」，分錯了按右鍵就能改。
- **資料夾**：用拖曳分類，或依類型和工作坊標籤自動分類。
- **前置檢查**：從工作坊頁面讀取「必要項目」，標出哪些前置沒開、沒訂閱。可以把某些前置標成「可選」。
- **原版也能用**：不需要懺悔龍（REPENTOGON）。要開的模組需要它、但遊戲還沒安裝時，會提醒並打開官網的安裝說明。
- **排序**：名稱、開關狀態、上次更新、加入時間、前置狀態、資料夾、類型，或自己拖曳排順序。
- **變動摘要**：啟動時如果有模組更新、新增或移除，會列出是哪些；重新掃描（F5）時也會。可以在「工具」關掉啟動時的提示。
- **最近更新**：列出新加入和更新過的模組。自己改過模組檔案的人，可以知道哪些可能被更新蓋掉了。
- **模組設定**：不用進遊戲就能改模組的設定，有名稱、說明和開關。每次儲存前自動備份，遊戲開著時不能儲存。哪些模組能用，看下面的[模組設定](#模組設定)。
- **開始遊戲**：有裝 [REPENTOGON](https://repentogon.com/)（懺悔龍）啟動器的話，會自動按下它的「Launch game」。找不到啟動器時可以自己指定位置。
- **自動偵測**：自動找到遊戲（包含裝在其他硬碟的），遊戲搬家後會重新找。管理器開著時，模組新增、消失、更新、資料夾改名都會自己更新清單。
- **三種語言**：第一次啟動時選繁體中文、简体中文或 English，之後可以在「工具」→「語言」更換。
- **檢查新版**：大約每天問一次 GitHub 有沒有新版管理器，有才提醒，不會自己下載或替換檔案。可以在「工具」關掉。
- 自訂名稱與備註、搜尋、復原上次套用、深色與淺色主題。

<details>
<summary>淺色主題</summary>

![淺色主題](docs/light.png)

</details>

## 模組設定

![模組設定](docs/config.png)

（圖中是道具說明模組 External Item Descriptions 的設定，中文是該模組作者寫的，簡體轉成繁體。）

名稱和說明是從模組自己的程式碼讀出來的，只當成文字讀，不會執行。看得懂這三種選單：

- Mod Config Menu
- Dead Sea Scrolls
- REPENTOGON 的 ImGui 選單

中文的來源依序是：

1. 模組作者自己寫的中文（簡體會轉成繁體）。
2. 內附的中文說明，寫在 `src/guide-zh.txt`，例如 Co-op Enhanced、MinimapAPI、Fiend Folio、Enhanced Boss Bars。
3. 你有裝的漢化模組。
4. 都沒有的話，顯示作者寫的原文，多半是英文。

簡體介面會把這些中文轉成簡體。英文介面優先用作者寫的英文，缺的用 `src/guide-en.txt` 補。

**不是每個模組都能用。** 作者的寫法太特別時會讀不到，或只讀到一部分，沒列出來的請在遊戲裡調整。按「進階」可以看存檔的原始內容。

## 安裝

需要 Windows 10 或 11，不用另外安裝任何東西。

1. 到 [Releases](https://github.com/player5566/isaac-mod-manager/releases/latest) 下載 `ModManager.exe`。
2. 建立一個資料夾把它放進去，例如遊戲資料夾裡的 `ModManager`。組合和設定會存在同一個資料夾，所以不要直接丟在桌面或「下載」裡。
3. 點兩下打開。它會自己找到遊戲；真的找不到時，會請你選遊戲資料夾。

- 請不要放進 `mods` 資料夾，遊戲會把它當成模組。
- 程式沒有數位簽章，第一次打開時 Windows 可能會跳出「Windows 已保護您的電腦」。不放心的話，可以照下面的方法自己編譯。
- 更新時關掉管理器，用新的 `ModManager.exe` 蓋掉舊的就好，組合和設定會留著。

### 自己編譯

下載原始碼，對 `src\build.bat` 點兩下，`src` 的上一層就會出現 `ModManager.exe`。用的是 Windows 內建的 .NET Framework 編譯器。

## 使用時要知道的事

- **改完模組要整個重開遊戲才會生效。**
- 開關模組的方式和遊戲本身一樣：在模組資料夾裡放或刪 `disable.it`。跟遊戲內的模組選單不衝突。
- 每次套用前都會自動備份，按「復原上次套用」就能回到之前的狀態。
- Steam 對查詢的限制很嚴，大約查 20 個模組就會被擋幾分鐘。第一次檢查前置會在背景慢慢查完，不影響操作。
- 前置只認作者有在工作坊列出來的項目，懺悔龍也一樣。
- 裝好懺悔龍後，管理器不用重開，會自己發現；遊戲如果開著，要整個關掉，再按「開始遊戲」。
- 「進階」裡的模組存檔可能混著遊戲進度，看不懂的值不要亂改。

## 資料與隱私

- 組合、分類等資料都存在 `ModManager` 資料夾裡，不會上傳。
- 會連線到 Steam，用來讀取模組的標籤、縮圖和前置。查詢時會把你裝的工作坊模組編號送給 Steam，設定和其他內容不會送出。貼上分享代碼時，也會用裡面的編號向 Steam 查模組名稱。
- 會連線到 GitHub，用來查管理器的最新版本號，大約每天一次，可以在「工具」關掉。模組清單和設定都不會送給 GitHub。
- 除此之外不會自己連線。
- 會讀取 Steam 的安裝位置和遊戲庫清單，用來找到遊戲。
- 按「開始遊戲」時，會讀取 Steam 啟動選項來找 REPENTOGON 啟動器。沒設定的話，會看硬碟根目錄的 `REPENTOGONLauncher`、遊戲資料夾、桌面和「下載」裡有沒有，找到了會先問你。
- 會看正在執行的以撒和 REPENTOGON 啟動器放在哪裡，用來分辨是不是同一份遊戲。
- 以上都只讀取，不會修改。
- 加上 `--offline` 參數啟動，就完全不會自己連線。

## 原始碼

C# 5、WinForms，沒有外部套件。

| 檔案 | 內容 |
|---|---|
| `Core.cs` | 讀取模組、組合、前置判斷、套用 |
| `MainForm.cs` | 主視窗 |
| `Kinds.cs` | 自動判斷模組的類型 |
| `Share.cs` | 產生和讀取分享代碼 |
| `Online.cs` | 向 Steam 查詢 |
| `Update.cs` | 檢查管理器新版 |
| `Launcher.cs` | 開始遊戲 |
| `Locate.cs` | 尋找遊戲和啟動器的位置 |
| `ConfigForm.cs` | 模組設定視窗、存檔讀寫 |
| `HintList.cs` | 模組設定的清單畫面 |
| `Guide.cs` | 從模組的程式碼讀出設定的名稱和說明 |
| `Companions.cs` | 借用漢化模組寫的中文 |
| `guide-zh.txt`、`guide-en.txt` | 內附的設定說明（中文、英文） |
| `Lang.cs` | 介面語言、簡繁轉換 |
| `lang-en.txt`、`lang-zh-CN.txt` | 介面的英文和簡體翻譯，兩行一組：原文、譯文 |
| `Ui.cs` | 主題和共用元件 |
| `Windows.cs` | 查執行中程式的位置、建立桌面捷徑 |
| `Program.cs` | 進入點、命令列參數 |

程式是用 [Claude Code](https://claude.com/claude-code) 協助寫成的。

翻譯有錯或想改得更好，歡迎開 issue 或直接改 `lang-*.txt`。

## 作者與授權

作者：夜特 (yeetle)

[MIT](LICENSE)。可以自由使用、修改和再發布，只要保留原本的授權聲明。

## 聲明

這是玩家自製的非官方工具，和遊戲開發商、Steam、REPENTOGON 團隊、各模組的作者都沒有關係。

---

## English

A mod manager for The Binding of Isaac: Repentance / Repentance+ on Windows 10 and 11.

- **Presets**: save the mods you have on now, switch back with one click, or from a desktop shortcut. It asks first about unapplied changes and about mods you added after saving the preset.
- **Share codes**: turn a mod list into a short code others can paste. It lists the mods they don't have, with a button to open each Workshop page, and can be saved as a preset. Mod settings and mods that aren't on the Workshop are not included.
- **Automatic types**: tells new content, QoL & tweaks, cosmetic, music & sound, translation and library mods apart by reading their files and descriptions. It works offline and never runs mod code. Guesses are marked with "?", and a right-click corrects them.
- **Folders, sorting, search**: drag mods into folders, or let it sort them by type and Workshop tags.
- **Requirement checks**: shows which required mods are turned off or not subscribed. Works with or without REPENTOGON.
- **Mod settings**: change settings without starting the game, for mods that use Mod Config Menu, Dead Sea Scrolls or REPENTOGON's ImGui menu. Not every mod can be read.
- **Change summary, undo, automatic backups, light and dark themes.**

**Install**: download `ModManager.exe` from [Releases](https://github.com/player5566/isaac-mod-manager/releases/latest), put it in a folder of its own (not inside `mods`) and open it. Choose English at the first start. You can change it later under Tools > Language.

- Close the game completely and start it again after changing mods.
- The program isn't digitally signed, so Windows may show a warning the first time. You can also build it yourself with `src\build.bat`.
- It connects to Steam (tags, thumbnails, requirements) and GitHub (version number, about once a day). To look those up, it sends the Workshop IDs of your installed mods, and those in a share code you paste, to Steam. Your settings are never sent, and GitHub gets nothing about your mods. Start it with `--offline` and it won't connect on its own.

This is an unofficial fan-made tool.

## 简体中文

《以撒的结合：忏悔 / 忏悔+》的模组管理器，支持 Windows 10 和 11。

- **组合**：把现在开着的模组存成一组，之后一键切换，也可以创建桌面快捷方式。还没应用的更改、保存组合之后才加入的模组，切换时都会先问你。
- **分享代码**：把模组列表变成一串英文数字，粘贴给别人就能用。对方粘贴后会列出哪些模组没装，可以逐个打开创意工坊页面订阅，也能存成组合。不包含模组设置，也不包含不在创意工坊的模组。
- **自动判断类型**：看模组的文件和说明，分成新内容、功能、美化、音乐音效、翻译、前置工具。不用联网，也不会运行模组的代码。没把握的会加“？”，分错了点右键就能改。
- **文件夹、排序、搜索**：拖动分类，或按类型和创意工坊标签自动分类。
- **前置检查**：标出哪些前置没开、没订阅。有没有装忏悔龙（REPENTOGON）都能用。
- **模组设置**：不进游戏就能改设置，支持 Mod Config Menu、Dead Sea Scrolls 和忏悔龙的 ImGui 菜单。不是每个模组都读得到。
- **变动摘要、撤销、自动备份、深色与浅色主题。**

**安装**：到 [Releases](https://github.com/player5566/isaac-mod-manager/releases/latest) 下载 `ModManager.exe`，放进单独的文件夹（不要放进 `mods`），双击打开。第一次启动时选简体中文，之后可以在“工具”→“语言”更换。

- 改完模组要整个重开游戏才会生效。
- 程序没有数字签名，第一次打开时 Windows 可能会弹出警告，也可以用 `src\build.bat` 自己编译。
- 会连接 Steam（标签、缩略图、前置）和 GitHub（版本号，大约每天一次），查询时会把已安装的创意工坊模组编号，以及你粘贴的分享代码里的编号发给 Steam，但不会发送你的设置，也不会把模组信息发给 GitHub。加上 `--offline` 参数启动就不会自己联网。

这是玩家自制的非官方工具。
