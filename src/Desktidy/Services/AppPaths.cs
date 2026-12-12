using System.IO;

namespace Desktidy.Services;

/// <summary>
/// 程式資料的位置。1.5.0 起設定與記錄都放在 %LocalAppData%\Desktidy（不漫遊：群組位置是像素座標，只對這台電腦的螢幕有意義）。
/// 舊版放在 %AppData%\Desktidy，第一次啟動時會複製過來（舊檔保留不刪，方便退回舊版）。
/// </summary>
public static class AppPaths
{
    /// <summary>測試或特殊情況可改寫資料夾位置。</summary>
    public static string DataDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Desktidy");

    public static string LegacyDataDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktidy");

    public static string LogDir => Path.Combine(DataDir, "logs");

    public static string File(string name) => Path.Combine(DataDir, name);

    /// <summary>把舊版 %AppData%\Desktidy 的設定檔複製到新位置（新位置已有同名檔時不覆蓋）。</summary>
    public static void MigrateLegacy()
    {
        foreach (var name in new[] { "layout.json", "overrides.json", "aliases.json" })
        {
            var src = Path.Combine(LegacyDataDir, name);
            var dst = File(name);
            try
            {
                if (!System.IO.File.Exists(src) || System.IO.File.Exists(dst)) continue;
                Directory.CreateDirectory(DataDir);
                System.IO.File.Copy(src, dst);
                Log.Info($"已從舊位置複製設定：{src} -> {dst}");
            }
            catch (Exception ex) { Log.Error($"複製舊設定 {src} 失敗", ex); }
        }
    }
}
