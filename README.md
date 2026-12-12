# Desktidy

整理 Windows 桌面圖示的小工具：自動把桌面上的捷徑與檔案依用途分成群組，每個群組是一個可拖曳、可縮放的半透明視窗，貼在桌面上，風格類似 Stardock Fences。

支援 Windows 10（1809 以上）與 Windows 11，含多螢幕。以 WPF（.NET 10）開發。

## 功能

**自動分類**
- 內建 15 個群組、約 1300 個關鍵字：瀏覽器、通訊社群、辦公文件、開發工具、設計創作、影音娛樂、遊戲、遊戲平台、系統工具、雲端與同步、安全防護與隱私、網路與下載、學習與工具書、財務與購物、AI 工具，另有「資料夾與檔案」「網站捷徑」「其他」。
- 比對依據是捷徑名稱與目標 exe 檔名；比對不到時改看副檔名，再不行放進「其他」。
- 分類資料庫是 [data/categories.json](data/categories.json)，可自行增修關鍵字。

**群組視窗**
- 拖曳標題列移動、拖曳右下角縮放，放開後貼齊 10 像素格線；位置與大小會記住。
- 雙擊標題列收合 / 展開；可鎖定位置與大小。
- 群組固定在所有視窗後面，不進工作列，「顯示桌面」後仍保留。
- 群組右鍵選單：重新命名群組、背景顏色、透明度、圖示大小、圖示間距、顯示圖示名稱、鎖定、收合、套用此群組外觀到全部群組、還原預設樣式。

**圖示操作**
- 雙擊開啟；拖曳到別的群組可手動改分類，之後會記住。
- 點選圖示會出現藍框，點群組會閃一下藍框。
- 右鍵選單：開啟、以系統管理員身分執行、開啟檔案位置、重新命名（只改顯示名稱，不動實際檔案）、移至群組、還原為自動分類、內容。

**系統匣**
- 重新整理分類、重設群組排列。
- 全部群組批次設定：顯示圖示名稱、鎖定、背景顏色、透明度、圖示大小、圖示間距。
- 結束並還原桌面圖示。

## 使用

1. 執行 `Desktidy.exe`（打包版不需另外安裝 .NET；請保留旁邊的 `data` 資料夾）。
2. 執行時，原本的桌面圖示會被隱藏，改由群組視窗顯示。
3. 離開請在系統匣圖示按右鍵，選「結束並還原桌面圖示」。

**桌面圖示一直隱藏怎麼辦**
程式被強制結束或當掉時，桌面圖示可能維持隱藏。執行：

```powershell
.\Desktidy.exe --restore
```

**注意**
- 執行中新增 / 刪除的捷徑會自動更新（約 1 秒），新圖示以藍框標示；仍可用系統匣「重新整理分類」手動更新。
- 本程式不會搬動、改名或刪除桌面上的實際檔案。

## 資料位置

設定存在 `%AppData%\Desktidy\`：

| 檔案 | 內容 |
| --- | --- |
| `layout.json` | 各群組的位置、大小與外觀 |
| `overrides.json` | 手動指定的「圖示 → 群組」 |
| `aliases.json` | 圖示的顯示名稱 |

刪除這些檔案即可還原為預設狀態。

## 建置

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
# 執行
dotnet run --project src/Desktidy

# 打包成免安裝的單一 exe（self-contained，約 70 MB）
dotnet publish src/Desktidy -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o dist/Desktidy
```

## 專案結構

```
data/categories.json            分類資料庫
src/Desktidy/
  App.xaml(.cs)                 啟動、系統匣、群組增刪與更新
  GroupWindow.xaml(.cs)         群組視窗（拖曳、縮放、選單、樣式）
  RenameDialog.xaml(.cs)        重新命名對話框
  Services/Classifier.cs        分類邏輯
  Services/DesktopScanner.cs    掃描桌面與公用桌面
  Services/IconLoader.cs        取得無捷徑箭頭的圖示
  Services/LayoutStore.cs       版面、手動分類、顯示名稱的儲存
  Services/Native.cs            Win32 呼叫
```

## 運作原理

- 以 Win32 取得桌面圖示清單視窗（`SysListView32`）並隱藏，再另外建立群組視窗。
- 群組視窗是不搶焦點的工具視窗，並攔截 Z 順序變更，固定在最底層。Windows 11 24H2 起，掛在桌面（Progman）底下的子視窗不會顯示，所以不採用那種做法。

## 待辦

見 [TODO.md](TODO.md)。
