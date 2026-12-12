namespace Desktidy.Services;

/// <summary>開機啟動登錄值的解析（純字串處理，方便單元測試）。</summary>
public static class StartupCommand
{
    /// <summary>寫入 Run 機碼的命令列：加上引號，路徑有空白也能執行。</summary>
    public static string Build(string exePath) => $"\"{exePath}\"";

    /// <summary>從 Run 機碼的命令列取出執行檔路徑（支援有引號或沒引號、後面帶參數）。</summary>
    public static string? ExtractExe(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = command.Trim();
        if (c.StartsWith('"'))
        {
            int end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? c[..(exe + 4)] : c.Split(' ')[0];
    }

    /// <summary>命令列是否指向這個執行檔。</summary>
    public static bool PointsTo(string? command, string exePath)
    {
        var exe = ExtractExe(command);
        if (exe == null) return false;
        try
        {
            exe = Environment.ExpandEnvironmentVariables(exe);
            return string.Equals(System.IO.Path.GetFullPath(exe), System.IO.Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// StartupApproved 的值：工作管理員或「設定 → 應用程式 → 啟動」關掉某個啟動項目時，Windows 會在這裡寫入第一個位元組為奇數的值（例如 03）。
    /// 沒有值或偶數（02、06）代表允許。
    /// </summary>
    public static bool IsApproved(byte[]? data) => data == null || data.Length == 0 || (data[0] & 1) == 0;
}
