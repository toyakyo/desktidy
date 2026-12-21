# Writes the Markdown body of a GitHub release: the CHANGELOG entries since the previous release,
# the requirements, and the SHA-256 of each asset. Used by .github/workflows/release.yml.
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Previous = '',
    [Parameter(Mandatory)][string[]]$Assets,
    [Parameter(Mandatory)][string]$OutFile
)
$ErrorActionPreference = 'Stop'

$changes = [System.Collections.Generic.List[string]]::new()
$take = $false
foreach ($line in Get-Content (Join-Path $PSScriptRoot '..\CHANGELOG.md') -Encoding utf8) {
    if ($line -match '^## (\d+\.\d+\.\d+)') {
        $entry = [version]$Matches[1]
        # Without a previous release only this version's entry is used.
        $take = $entry -le [version]$Version -and ($(if ($Previous) { $entry -gt [version]$Previous } else { $entry -eq [version]$Version }))
        if ($take) { $changes.Add("#### $($Matches[1])") }
        continue
    }
    # Sub-headings go below the "#### version" heading.
    if ($take -and $line.Trim()) { $changes.Add(($line -replace '^### ', '##### ')) }
}
if ($changes.Count -eq 0) { throw "CHANGELOG.md has no entry for $Version" }

$body = [System.Collections.Generic.List[string]]::new()
$body.Add("自動把 Windows 桌面的捷徑與檔案分成群組，每個群組是可拖曳、縮放、調整外觀的半透明視窗。")
$body.Add("")
$body.Add("### 下載哪一個")
$body.Add("- **self-contained**：解壓縮後直接執行 ``Desktidy.exe``，不需另外安裝任何東西。")
$body.Add("- **needs-dotnet10**：檔案很小，需要先安裝 [.NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/download/dotnet/10.0)。")
$body.Add("")
$body.Add("### 使用須知")
$body.Add("- Windows 10（1809 以上）／11（x64），不需要系統管理員權限。目前沒有程式碼簽章，Windows SmartScreen 可能會顯示警告。")
$body.Add("- 解壓縮後請保留 ``data`` 資料夾在 exe 旁邊。")
$body.Add("- 執行時原生桌面圖示會隱藏；離開請在系統匣圖示按右鍵選「結束並還原桌面圖示」。圖示沒有回來時執行 ``Desktidy.exe --restore``。")
$body.Add("- 升級前請先結束執行中的舊版。版號可在系統匣圖示上看到。")
$body.Add("- 遇到問題歡迎到 [Issues](https://github.com/toyakyo/desktidy/issues) 回報。")
$body.Add("")
$body.Add("### 更新內容")
$body.AddRange($changes)
$body.Add("")
$body.Add("### SHA-256")
foreach ($asset in $Assets) {
    $body.Add("``$(Split-Path $asset -Leaf)``")
    $body.Add("``$((Get-FileHash $asset -Algorithm SHA256).Hash)``")
    $body.Add("")
}
Set-Content -Path $OutFile -Value $body -Encoding utf8
