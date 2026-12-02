using System.IO;
using System.Text;

namespace Desktidy.Services;

/// <summary>
/// 診斷記錄：以 `Desktidy.exe --zlog` 啟動時，把 Z 順序調整的原因與當時桌面附近的視窗堆疊寫到
/// %AppData%\Desktidy\zlog.txt（最多 300 行），用來排查群組閃動 / 被蓋住的問題。平常不啟用、不寫檔。
/// </summary>
public static class ZLog
{
    public static bool Enabled { get; set; }
    private static int _lines;
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktidy", "zlog.txt");

    public static void Write(string message, GroupWindow? sample = null)
    {
        if (!Enabled || _lines > 300) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var sb = new StringBuilder();
            sb.AppendLine($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
            if (sample != null) sb.AppendLine("    " + Describe(sample.Handle));
            _lines += 2;
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(FilePath + ".err", ex.ToString()); } catch { }
        }
    }

    // 從群組往下列出到桌面視窗之間的視窗（類別、是否本程式、是否可見），最多 25 個
    private static string Describe(IntPtr group)
    {
        var sb = new StringBuilder("stack from group down: ");
        uint self = (uint)Environment.ProcessId;
        var desktop = Native.DesktopHost;
        int n = 0;
        for (var w = group; w != IntPtr.Zero && n < 25; w = Native.GetWindow(w, Native.GW_HWNDNEXT), n++)
        {
            var cls = new StringBuilder(64);
            Native.GetClassName(w, cls, 64);
            Native.GetWindowThreadProcessId(w, out uint pid);
            sb.Append(w == desktop ? "[Progman]" : $"{(pid == self ? "own:" : "")}{cls}{(Native.IsWindowVisible(w) ? "" : "(hidden)")}");
            sb.Append(" > ");
            if (w == desktop) break;
        }
        return sb.ToString();
    }
}
