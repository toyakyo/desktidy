namespace Desktidy.Services;

/// <summary>
/// 執行中的 Desktidy 與後來啟動的 Desktidy.exe 之間的溝通（同一個 Windows 登入工作階段內）：
/// <list type="bullet">
/// <item><c>--exit</c>：通知執行中的程式還原桌面圖示後自行結束（安裝程式升級 / 解除安裝前呼叫）。</item>
/// <item>重複啟動：通知執行中的程式閃一下群組並顯示提示，讓使用者知道它已經在執行。</item>
/// </list>
/// </summary>
public static class InstanceSignals
{
    public const string MutexName = "Desktidy.SingleInstance";
    private const string ExitEventName = "Desktidy.Exit";
    private const string ActivateEventName = "Desktidy.Activate";

    private static EventWaitHandle? _exit, _activate;
    private static RegisteredWaitHandle? _exitWait, _activateWait;

    /// <summary>由執行中的程式呼叫：開始等待其他程序送來的訊號。回呼在背景執行緒觸發。</summary>
    public static void Listen(Action onExit, Action onActivate)
    {
        _exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exit, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: false);
        _activateWait = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public static void StopListening()
    {
        _exitWait?.Unregister(null);
        _activateWait?.Unregister(null);
        _exit?.Dispose();
        _activate?.Dispose();
        _exit = _activate = null;
    }

    /// <summary>通知執行中的程式顯示「已在執行」。回傳 false 表示找不到可接收的程式（例如正在執行的是不支援此功能的舊版）。</summary>
    public static bool SignalActivate() => Signal(ActivateEventName);

    /// <summary>
    /// 通知執行中的程式結束，並等它真的結束（最多 <paramref name="timeout"/>）。
    /// 回傳 true 代表目前已沒有 Desktidy 在執行。
    /// </summary>
    public static bool RequestExitAndWait(TimeSpan timeout)
    {
        if (!IsRunning()) return true;
        if (!Signal(ExitEventName))
            Log.Warn("--exit：有 Desktidy 在執行，但它沒有接收結束訊號（可能是 1.4 以前的舊版）");
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunning()) return true;
            Thread.Sleep(100);
        }
        return !IsRunning();
    }

    public static bool IsRunning()
    {
        if (!Mutex.TryOpenExisting(MutexName, out var m)) return false;
        m.Dispose();
        return true;
    }

    private static bool Signal(string name)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out var ev)) return false;
            using (ev) ev.Set();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"無法送出訊號 {name}", ex);
            return false;
        }
    }
}
