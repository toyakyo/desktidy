using System.IO;
using System.Text;

namespace Desktidy.Services;

/// <summary>
/// 簡單的檔案記錄：寫到 %LocalAppData%\Desktidy\logs\desktidy-yyyyMMdd.log，保留 14 天。
/// 記錄只在本機，不會上傳。寫入失敗時直接忽略，記錄本身不能讓程式當掉。
/// </summary>
public static class Log
{
    private const int KeepDays = 14;
    private const long MaxBytesPerDay = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static string CurrentFile => Path.Combine(AppPaths.LogDir, $"desktidy-{DateTime.Now:yyyyMMdd}.log");

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{Environment.CurrentManagedThreadId}] {message}");
            if (ex != null) sb.AppendLine().Append(ex);
            sb.AppendLine();
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                var file = CurrentFile;
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxBytesPerDay) return; // 同一天寫太多就停（避免某個錯誤不斷重複塞爆硬碟）
                System.IO.File.AppendAllText(file, sb.ToString(), Encoding.UTF8);
            }
        }
        catch { /* 記錄失敗不影響程式 */ }
    }

    /// <summary>刪除超過保留天數的舊記錄檔。</summary>
    public static void Cleanup()
    {
        try
        {
            if (!Directory.Exists(AppPaths.LogDir)) return;
            var limit = DateTime.Now.AddDays(-KeepDays);
            foreach (var f in Directory.EnumerateFiles(AppPaths.LogDir, "desktidy-*.log"))
                if (System.IO.File.GetLastWriteTime(f) < limit) System.IO.File.Delete(f);
        }
        catch { }
    }
}
