using System.Runtime.InteropServices;

namespace Desktidy.Services;

public static class Native
{
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    public static readonly IntPtr HWND_BOTTOM = new(1);
    public const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001;
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const int WS_CHILD = 0x40000000;
    public const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int idx, int val);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    public const uint GW_HWNDNEXT = 2, GW_HWNDPREV = 3;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);

    // 桌面圖示清單 (SysListView32)：Win10 在 WorkerW 底下，Win11 24H2 可能直接在 Progman 底下
    public static IntPtr FindDesktopListView()
    {
        var def = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        if (def == IntPtr.Zero)
        {
            EnumWindows((h, _) =>
            {
                var d = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (d != IntPtr.Zero) { def = d; return false; }
                return true;
            }, IntPtr.Zero);
        }
        return def == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
    }

    public static IntPtr Progman => FindWindow("Progman", null);

    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr info);
    public const uint MSGFLT_ALLOW = 1;

    private static IntPtr _desktopHost;

    /// <summary>
    /// 承載桌面圖示的頂層視窗：Win11 24H2 是 Progman；Win10 是 Progman 之外的 WorkerW。
    /// 「顯示桌面」被拉到最上層的是這個視窗，所以群組必須以它為基準。
    /// 結果會快取：每次只確認 SHELLDLL_DefView 仍在快取的視窗底下（很便宜），
    /// 不再像 1.3.0 那樣在 Win10 上每 150 毫秒、每個群組都跑一次 EnumWindows。
    /// </summary>
    public static IntPtr DesktopHost
    {
        get
        {
            var h = _desktopHost;
            if (h != IntPtr.Zero && IsWindow(h) && FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return h;
            h = FindDesktopHost();
            _desktopHost = h;
            return h;
        }
    }

    /// <summary>Explorer 重新啟動後呼叫，丟掉快取的桌面視窗。</summary>
    public static void InvalidateDesktopHost() => _desktopHost = IntPtr.Zero;

    private static IntPtr FindDesktopHost()
    {
        var pm = Progman;
        if (pm != IntPtr.Zero && FindWindowEx(pm, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return pm;
        var host = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) { host = h; return false; }
            return true;
        }, IntPtr.Zero);
        return host != IntPtr.Zero ? host : pm; // 找不到時回傳 Progman；快取驗證不會通過，下次會重找
    }
}
