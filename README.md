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
- 開機時啟動（只影響目前的使用者；在工作管理員停用也會反映在勾選狀態）。
- 結束並還原桌面圖示。

**隱私**
- 不連網、不收集或上傳任何資料。記錄檔只存在本機。

## 下載與安裝

到 [Releases](https://github.com/toyakyo/desktidy/releases) 下載 zip，解壓縮後執行 `Desktidy.exe`，`data` 資料夾請保留在 exe 旁邊。

- `...-self-contained.zip`：不需另外安裝任何東西。
- `...-needs-dotnet10.zip`：檔案較小，需要先安裝 [.NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0)。

升級前請先結束執行中的舊版。

## 使用

1. 執行 `Desktidy.exe`。
2. 執行時，原本的桌面圖示會被隱藏，改由群組視窗顯示。
3. 離開請在系統匣圖示按右鍵，選「結束並還原桌面圖示」。
4. 已經在執行時再開一次，群組會閃一下並顯示提示。

**桌面圖示一直隱藏怎麼辦**
程式被強制結束時，桌面圖示可能維持隱藏。在 exe 所在資料夾執行：

```powershell
.\Desktidy.exe --restore
```

**命令列參數**

| 參數 | 用途 |
| --- | --- |
| `--restore` | 只還原桌面圖示後結束 |
| `--exit` | 請執行中的 Desktidy 還原桌面圖示並結束；結束代碼 0 = 已結束，1 = 逾時 |
| `--zlog` | 記錄群組 Z 順序的調整，排查閃動問題 |

**注意**
- 執行中新增 / 刪除的捷徑會自動更新（約 1 秒），新圖示以藍框標示；仍可用系統匣「重新整理分類」手動更新。
- 拔掉外接螢幕或換解析度後，跑到畫面外的群組會自動移回可見的螢幕。
- 發生錯誤時會先還原桌面圖示、顯示訊息，並把詳情寫進記錄檔。
- 本程式不會搬動、改名或刪除桌面上的實際檔案。

## 資料位置

設定存在 `%LocalAppData%\Desktidy\`（1.5.0 起；第一次啟動會從舊位置 `%AppData%\Desktidy\` 複製過來，舊檔保留）：

| 檔案 | 內容 |
| --- | --- |
| `layout.json` | 各群組的位置、大小與外觀 |
| `overrides.json` | 手動指定的「圖示 → 群組」 |
| `aliases.json` | 圖示的顯示名稱 |
| `logs\` | 記錄檔，保留 14 天 |

每個設定檔都會留一份 `.bak`；檔案損毀時會自動改用備份，壞檔另存為 `.corrupt-時間`。
刪除這些檔案即可還原為預設狀態。

`data\categories.json`（exe 旁邊）讀不到或格式錯誤時，會改用程式內建的分類並顯示提示。

## 建置

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
# 執行
dotnet run --project src/Desktidy

# 建置與測試
dotnet build Desktidy.sln -c Release -warnaserror
dotnet test tests/Desktidy.Tests -c Release

# 打包成免安裝的單一 exe（self-contained）
dotnet publish src/Desktidy -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/Desktidy
```

推送到 GitHub 後，[.github/workflows/build.yml](.github/workflows/build.yml) 會在 Windows 上建置與測試；推送版本標籤時由 [release.yml](.github/workflows/release.yml) 發布 Release。

## 專案結構

```
data/categories.json            分類資料庫（也內嵌在程式裡當預設）
installer/Desktidy.iss          Inno Setup 安裝程式腳本
src/Desktidy/
  App.xaml(.cs)                 啟動、系統匣、群組增刪與更新、當機處理
  GroupWindow.xaml(.cs)         群組視窗（拖曳、縮放、選單、樣式）
  RenameDialog.xaml(.cs)        重新命名對話框
  app.manifest                  Per-Monitor V2 DPI、一般使用者權限
  Services/Classifier.cs        分類邏輯
  Services/DesktopScanner.cs    掃描桌面與公用桌面、解析捷徑
  Services/IconLoader.cs        取得無捷徑箭頭的圖示
  Services/LayoutStore.cs       版面、手動分類、顯示名稱的儲存
  Services/JsonFile.cs          設定檔的安全寫入與備份
  Services/ScreenGeometry.cs    多螢幕擺放與拉回畫面外的群組
  Services/StartupManager.cs    開機時啟動
  Services/InstanceSignals.cs   --exit 與重複啟動的通知
  Services/Log.cs               記錄檔
  Services/Native.cs            Win32 呼叫
tests/Desktidy.Tests/           單元測試
```

## 運作原理

- 以 Win32 取得桌面圖示清單視窗（`SysListView32`）並隱藏，再另外建立群組視窗。
- 群組視窗是不搶焦點的工具視窗，並攔截 Z 順序變更，固定在最底層。Windows 11 24H2 起，掛在桌面（Progman）底下的子視窗不會顯示，所以不採用那種做法。
- 掃描桌面、解析捷徑與載入圖示在背景執行緒進行，捷徑指向離線的網路磁碟也不會讓群組卡住。
- Explorer 重新啟動時（收到 `TaskbarCreated`）會重新隱藏原生桌面圖示。

## 待辦

見 [TODO.md](TODO.md)。

## License

Licensed under the [GNU General Public License v3.0](LICENSE) (GPL-3.0). Copyright 2026 Toya Kyo (Go-OnSoft)

Versions up to and including 1.5.2 were released under the Apache License 2.0.
