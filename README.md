# 以撒模組管理器 Isaac Mod Manager

《The Binding of Isaac: Repentance / Repentance+》的模組管理器，Windows 用，介面是繁體中文。
模組很多、常常要換一組來玩的人，可以用它存組合、一鍵切換。

*A Windows mod manager for The Binding of Isaac: Repentance(+): presets, folders, dependency checks, sorting and a mod save editor. The interface is in Traditional Chinese only.*

![深色主題](docs/dark.png)

（圖中的模組都是示範用的，不是真的模組。）

## 功能

- **組合**：把目前開著的模組存成一組，之後一鍵切換。也能幫每個組合建立桌面捷徑。
- **資料夾**：用拖曳分類，或依工作坊標籤自動分類。
- **前置檢查**：從工作坊頁面讀取「必要項目」，標出哪些前置沒開、沒訂閱。可以把某些前置標成「可選」。
- **原版也能用**：不需要懺悔龍（REPENTOGON）。要開的模組需要它、但遊戲還沒安裝時，會提醒並打開官網的安裝說明。
- **排序**：名稱、開關狀態、上次更新、加入時間、前置狀態、資料夾，或自己拖曳排順序。
- **最近更新**：列出新加入和更新過的模組。自己改過模組檔案的人，可以知道哪些可能被更新蓋掉了。
- **模組設定**：用表格修改模組的存檔（JSON 格式的才行）。每次儲存前自動備份，遊戲開著時不能儲存。
- **開始遊戲**：有裝 [REPENTOGON](https://repentogon.com/)（懺悔龍）啟動器的話，會自動按下它的「Launch game」。找不到啟動器時可以自己指定位置。
- **自動偵測**：自動找到遊戲（包含裝在其他硬碟的），遊戲搬家後會重新找。管理器開著時，模組新增、消失、更新、資料夾改名都會自己更新清單。
- 自訂名稱與備註、搜尋、復原上次套用、深色與淺色主題。

<details>
<summary>淺色主題</summary>

![淺色主題](docs/light.png)

</details>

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
- 模組存檔裡可能混著遊戲進度，看不懂的值不要亂改。

## 資料與隱私

- 組合、分類等資料都存在 `ModManager` 資料夾裡，不會上傳。
- 只會連線到 Steam，用來讀取模組的標籤、縮圖和前置。
- 會讀取 Steam 的安裝位置和遊戲庫清單，用來找到遊戲。
- 按「開始遊戲」時，會讀取 Steam 啟動選項來找 REPENTOGON 啟動器。沒設定的話，會看硬碟根目錄的 `REPENTOGONLauncher`、遊戲資料夾、桌面和「下載」裡有沒有。
- 以上都只讀取，不會修改。
- 加上 `--offline` 參數啟動，就完全不會自己連線。

## 原始碼

C# 5、WinForms，沒有外部套件。

| 檔案 | 內容 |
|---|---|
| `Core.cs` | 讀取模組、組合、前置判斷、套用 |
| `MainForm.cs` | 主視窗 |
| `Online.cs` | 向 Steam 查詢 |
| `Launcher.cs` | 開始遊戲 |
| `Locate.cs` | 尋找遊戲和啟動器的位置 |
| `ConfigForm.cs` | 模組設定編輯 |
| `Ui.cs` | 主題和共用元件 |
| `Program.cs` | 進入點、命令列參數 |

程式是用 [Claude Code](https://claude.com/claude-code) 協助寫成的。

## 作者與授權

作者：夜特 (yeetle)

[MIT](LICENSE)。可以自由使用、修改和再發布，只要保留原本的授權聲明。

## 聲明

這是玩家自製的非官方工具，和遊戲開發商、Steam、REPENTOGON 團隊都沒有關係。
