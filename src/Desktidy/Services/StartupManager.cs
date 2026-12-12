using Microsoft.Win32;

namespace Desktidy.Services;

/// <summary>
/// 開機時啟動：用目前使用者的 HKCU\...\Run 機碼（不需要管理員權限，只影響這個使用者）。
/// 狀態一律從登錄檔即時讀取，所以安裝程式、工作管理員或「設定」裡的變更都會反映出來。
/// </summary>
public static class StartupManager
{
    public const string ValueName = "Desktidy";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static string ExePath => Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "Desktidy.exe");

    /// <summary>登入時是否會啟動「這一份」Desktidy（Run 值指向本程式，且沒有在工作管理員被停用）。</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (!StartupCommand.PointsTo(run?.GetValue(ValueName) as string, ExePath)) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return StartupCommand.IsApproved(approved?.GetValue(ValueName) as byte[]);
        }
        catch (Exception ex)
        {
            Log.Warn("讀取開機啟動設定失敗", ex);
            return false;
        }
    }

    /// <summary>開啟或關閉。成功回傳 true。</summary>
    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) run.SetValue(ValueName, StartupCommand.Build(ExePath), RegistryValueKind.String);
                else run.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            // 移除工作管理員留下的「已停用」記號，開啟時才真的會生效
            using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true))
                approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            Log.Info($"開機時啟動：{(enabled ? "開啟" : "關閉")}（{ExePath}）");
            return IsEnabled() == enabled;
        }
        catch (Exception ex)
        {
            Log.Error("變更開機啟動設定失敗", ex);
            return false;
        }
    }
}
