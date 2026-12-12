using Desktidy.Models;
using Desktidy.Services;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Desktidy;

public record GroupItem(string Name, string Path, BitmapSource? Icon, double IconSize, double CellWidth,
    Visibility NameVisibility, Thickness CellMargin, string Tip);

/// <summary>GroupWindow 對主程式的回呼。</summary>
public record GroupHost(
    Func<IEnumerable<string>> GroupNames,
    Action<string, string?> MoveItem,
    Func<string, string?> GetAlias,
    Action<string, string?> SetAlias,
    Action<GroupRect> ApplyStyleToAll);

public partial class GroupWindow : Window
{
    internal static readonly (string Name, string Hex)[] Colors =
    {
        ("深灰", "#202428"), ("黑", "#000000"), ("藍", "#1B3A6B"), ("紫", "#3B2A5C"),
        ("綠", "#1F4D3A"), ("紅", "#5C2A2A"), ("棕", "#4A3828"),
    };
    internal static readonly int[] Opacities = { 30, 50, 70, 85, 100 };
    internal static readonly (string Name, int Size)[] IconSizes = { ("小", 28), ("中", 36), ("大", 48), ("特大", 64), ("隱藏", 0) };
    internal static readonly (string Name, int Px)[] Spacings = { ("緊密", 0), ("標準", 2), ("寬鬆", 8) };

    private static readonly Brush SelectBorder = Brushes.DeepSkyBlue;
    private static readonly Brush SelectFill = new SolidColorBrush(Color.FromArgb(0x30, 0x1E, 0x90, 0xFF));
    private static Border? _selected; // 全程式同時只有一個被選取的圖示

    private readonly string _group;
    private List<DesktopItem> _items;
    private readonly LayoutStore _store;
    private readonly GroupHost _host;
    private GroupRect _rect;
    private IntPtr _hwnd;
    private readonly DispatcherTimer _flashTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    private enum Mode { None, Move, Resize }
    private Mode _mode;
    private Native.POINT _startCursor;
    private GroupRect _startRect = new(0, 0, 0, 0);
    private Point _dragOrigin;
    private GroupItem? _dragItem;

    public GroupWindow(string group, IEnumerable<DesktopItem> items, GroupRect initial, LayoutStore store, GroupHost host)
    {
        InitializeComponent();
        _group = group;
        _store = store;
        _host = host;
        _rect = initial;
        _items = items.ToList();
        ApplyStyle();

        _flashTimer.Tick += (_, _) => { _flashTimer.Stop(); ResetBorder(); };

        TitleBar.MouseLeftButtonDown += (s, e) =>
        {
            if (e.ClickCount == 2) { ToggleCollapse(); return; }
            Begin(Mode.Move, TitleBar);
        };
        Grip.MouseLeftButtonDown += (s, e) => Begin(Mode.Resize, Grip);
        foreach (var el in new UIElement[] { TitleBar, Grip })
        {
            el.MouseMove += Drag_Move;
            el.MouseLeftButtonUp += Drag_End;
        }
    }

    public IntPtr Handle => _hwnd;

    /// <summary>目前的位置與樣式（供系統匣的全群組選項讀取）。</summary>
    public GroupRect Layout => _rect;

    /// <summary>移動 / 縮放到指定位置並儲存（例如群組跑到螢幕外時拉回來）。</summary>
    public void SetRect(GroupRect r)
    {
        if (_hwnd != IntPtr.Zero) Apply(r); else _rect = r;
        _store.Set(_group, _rect);
    }

    /// <summary>以函式修改樣式並儲存（供系統匣的全群組選項使用）。</summary>
    public void UpdateStyle(Func<GroupRect, GroupRect> change) => SaveStyle(change(_rect));

    /// <summary>更新群組內容；內容沒變就不動，避免畫面閃動。</summary>
    public void SetItems(List<DesktopItem> items)
    {
        if (items.Select(i => i.Path).SequenceEqual(_items.Select(i => i.Path))) return;
        _items = items;
        ApplyStyle();
    }

    /// <summary>
    /// 標示剛出現的新圖示：捲動到可見位置，並用藍框標示 4 秒（讓使用者知道新增了什麼、在哪個群組）。
    /// </summary>
    public void HighlightNew(ISet<string> paths)
    {
        var mine = _items.Where(i => paths.Contains(i.Path)).Select(i => i.Path).ToHashSet();
        if (mine.Count == 0) return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            ItemsHost.UpdateLayout();
            var marked = new List<Border>();
            foreach (var gi in ItemsHost.Items.OfType<GroupItem>().Where(g => mine.Contains(g.Path)))
            {
                if (ItemsHost.ItemContainerGenerator.ContainerFromItem(gi) is ContentPresenter cp &&
                    VisualTreeHelper.GetChildrenCount(cp) > 0 &&
                    VisualTreeHelper.GetChild(cp, 0) is Border cell)
                {
                    cell.BorderBrush = SelectBorder;
                    cell.Background = SelectFill;
                    marked.Add(cell);
                }
            }
            marked.FirstOrDefault()?.BringIntoView();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                foreach (var b in marked.Where(b => !ReferenceEquals(b, _selected)))
                {
                    b.BorderBrush = Brushes.Transparent;
                    b.Background = Brushes.Transparent;
                }
            };
            timer.Start();
        }), DispatcherPriority.Loaded);
    }

    // ───────── 樣式 ─────────

    private void ApplyStyle()
    {
        var c = (Color)ColorConverter.ConvertFromString(_rect.Color);
        c.A = (byte)(Math.Clamp(_rect.Opacity, 10, 100) * 255 / 100);
        Root.Background = new SolidColorBrush(c);

        TitleText.Text = $"{_rect.Title ?? _group}  ({_items.Count})";
        Grip.Visibility = _rect.Locked || _rect.Collapsed ? Visibility.Collapsed : Visibility.Visible;
        TitleBar.Cursor = _rect.Locked ? Cursors.Arrow : Cursors.SizeAll;

        // 圖示大小 0 = 隱藏圖示：群組外框與標題仍在，內容不顯示
        ItemsHost.Visibility = _rect.IconSize <= 0 ? Visibility.Collapsed : Visibility.Visible;
        double size = Math.Max(_rect.IconSize, 1);
        bool names = _rect.ShowNames;
        double cell = names ? size + 40 : size + 16;
        var margin = new Thickness(_rect.Spacing);
        ItemsHost.ItemsSource = _items.Select(i =>
        {
            var name = _host.GetAlias(i.Path) ?? i.Name;
            return new GroupItem(name, i.Path, IconLoader.Load(i.Path), size, cell,
                names ? Visibility.Visible : Visibility.Collapsed, margin,
                names ? i.Path : $"{name}\n{i.Path}");
        }).ToList();

        if (_hwnd != IntPtr.Zero) Apply(_rect);
    }

    private void SaveStyle(GroupRect r)
    {
        _rect = r;
        _store.Set(_group, _rect);
        ApplyStyle();
    }

    private void ToggleCollapse() => SaveStyle(_rect with { Collapsed = !_rect.Collapsed });

    // ───────── 視窗位置 ─────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // Win11 24H2 起，掛到 Progman 底下的子視窗不會顯示，所以改用一般視窗：
        // 工具視窗（不進工作列）、不搶焦點，並固定壓在所有視窗最底層，看起來就像桌面的一部分。
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        Activated += (_, _) => SendToBottom();
        ContentRendered += (_, _) => SendToBottom();
        // 任何 Z 順序變動（包含 Show 時被放到最上層）都強制改成最底層
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        Apply(_rect);
        SendToBottom();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_WINDOWPOSCHANGING = 0x0046;
        const uint SWP_NOZORDER = 0x0004;
        if (msg == WM_WINDOWPOSCHANGING)
        {
            var wp = System.Runtime.InteropServices.Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((wp.flags & SWP_NOZORDER) == 0)
            {
                // Z 順序要變動時，一律改成「緊貼在桌面視窗上方」
                var target = DesktopAbove(hwnd);
                if (target == hwnd) wp.flags |= SWP_NOZORDER;   // 已經在正確位置
                else wp.hwndInsertAfter = target;
                System.Runtime.InteropServices.Marshal.StructureToPtr(wp, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    // ───────── Z 順序：永遠緊貼在桌面（Progman）上方、其他視窗下方 ─────────
    //
    // 按工作列右下角的「顯示桌面」時，Windows 會把桌面視窗（Progman）整個拉到最上層，
    // 若群組只是放在最底層，就會被桌布蓋住（看起來像群組不見了）。
    // 所以群組不是「放最底」，而是「跟著桌面視窗，永遠在它正上方」。

    /// <summary>桌面視窗正上方的那個視窗（群組應插在它後面）；桌面在最上層時回傳 HWND_TOP。</summary>
    private static IntPtr DesktopAbove(IntPtr self)
    {
        var desktop = Native.DesktopHost;
        if (desktop == IntPtr.Zero) return Native.HWND_BOTTOM;
        var above = Native.GetWindow(desktop, Native.GW_HWNDPREV);
        return above == IntPtr.Zero ? IntPtr.Zero /* HWND_TOP */ : above;
    }

    /// <summary>桌面視窗是否仍在此視窗下方（沿 Z 順序往下走得到桌面視窗）。被「顯示桌面」拉到上面時為 false。</summary>
    public bool IsAboveDesktop(IntPtr desktop)
    {
        if (desktop == IntPtr.Zero || _hwnd == IntPtr.Zero) return true;
        for (var w = Native.GetWindow(_hwnd, Native.GW_HWNDNEXT); w != IntPtr.Zero; w = Native.GetWindow(w, Native.GW_HWNDNEXT))
            if (w == desktop) return true;
        return false;
    }

    /// <summary>把此視窗排到桌面視窗正上方。</summary>
    public void PlaceAboveDesktop() => SendToBottom();

    private void SendToBottom() =>
        Native.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    // 多螢幕不同縮放比例：群組移到另一個 DPI 的螢幕（或使用者改了縮放比例）時，
    // 依比例調整像素大小，讓群組裡能放的圖示數量不變；位置以系統移動後的實際位置為準。
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_hwnd == IntPtr.Zero || oldDpi.DpiScaleX <= 0) return;
        double k = newDpi.DpiScaleX / oldDpi.DpiScaleX;
        if (Math.Abs(k - 1) < 0.01) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_mode != Mode.None)
            {
                // 拖曳中跨螢幕：之後的移動以新大小為準
                _startRect = _startRect with { W = (int)Math.Round(_startRect.W * k), H = (int)Math.Round(_startRect.H * k) };
                return;
            }
            Native.GetWindowRect(_hwnd, out var r);
            Apply(_rect with { X = r.Left, Y = r.Top, W = (int)Math.Round(_rect.W * k), H = (int)Math.Round(_rect.H * k) });
            _store.Set(_group, _rect);
        }), DispatcherPriority.Background);
    }

    private void Apply(GroupRect r)
    {
        _rect = r;
        // 收合時只留標題列（28 DIP + 邊框）
        int h = r.Collapsed ? (int)Math.Ceiling(30 * VisualTreeHelper.GetDpi(this).DpiScaleY) : r.H;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, r.X, r.Y, r.W, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private void Begin(Mode m, UIElement src)
    {
        if (_rect.Locked) return;
        _mode = m;
        Native.GetCursorPos(out _startCursor);
        Native.GetWindowRect(_hwnd, out var r);
        // 高度取記錄值（收合時視窗實際高度只是標題列）
        _startRect = _rect with { X = r.Left, Y = r.Top, W = r.Right - r.Left };
        src.CaptureMouse();
    }

    private void Drag_Move(object sender, MouseEventArgs e)
    {
        if (_mode == Mode.None) return;
        Native.GetCursorPos(out var c);
        int dx = c.X - _startCursor.X, dy = c.Y - _startCursor.Y;
        Apply(_mode == Mode.Move
            ? _startRect with { X = _startRect.X + dx, Y = _startRect.Y + dy }
            : _startRect with { W = Math.Max(160, _startRect.W + dx), H = Math.Max(100, _startRect.H + dy) });
    }

    private void Drag_End(object sender, MouseButtonEventArgs e)
    {
        if (_mode == Mode.None) return;
        _mode = Mode.None;
        ((UIElement)sender).ReleaseMouseCapture();
        // 貼齊 10 像素格線
        static int Snap(int v) => (int)Math.Round(v / 10.0) * 10;
        Apply(_rect with { X = Snap(_rect.X), Y = Snap(_rect.Y), W = Snap(_rect.W), H = Snap(_rect.H) });
        _store.Set(_group, _rect);
    }

    // ───────── 選取 / 閃框效果 ─────────

    private static void Select(Border? cell)
    {
        if (_selected != null)
        {
            _selected.BorderBrush = Brushes.Transparent;
            _selected.Background = Brushes.Transparent;
        }
        _selected = cell;
        if (cell != null)
        {
            cell.BorderBrush = SelectBorder;
            cell.Background = SelectFill;
        }
    }

    /// <summary>閃一下外框（重複啟動時讓使用者看到群組在哪裡）。</summary>
    public void Flash() => FlashGroup();

    private void FlashGroup()
    {
        Root.BorderBrush = SelectBorder;
        Root.BorderThickness = new Thickness(2);
        _flashTimer.Stop();
        _flashTimer.Start();
    }

    private void Root_LeftClick(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        Select(null);
        FlashGroup();
    }

    // ───────── 項目：雙擊、拖曳、右鍵 ─────────

    private static GroupItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as GroupItem;

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    // 清空在背景執行（不卡住所有群組），完成後重新讀取圖示（空 / 有東西的圖案不同）
    private void EmptyRecycleBin(string path)
    {
        Task.Run(() => SHEmptyRecycleBin(IntPtr.Zero, null, 0)).ContinueWith(_ =>
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(500); // 讓系統先更新資源回收筒狀態
                IconLoader.Invalidate(path);
                ApplyStyle();
            })));
    }

    private static void Launch(string path, string? verb = null)
    {
        try
        {
            // Desktidy 若是以系統管理員身分執行，直接開啟會讓程式也變成管理員權限；
            // 交給 explorer.exe 開啟，程式就會以一般權限執行（「以系統管理員身分執行」仍照常提權）。
            if (verb == null && Elevation.IsElevated)
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                return;
            }
            var psi = new ProcessStartInfo(path) { UseShellExecute = true };
            if (verb != null) psi.Verb = verb;
            Process.Start(psi);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Desktidy"); }
    }

    private void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var gi = ItemOf(sender);
        if (gi == null) return;
        e.Handled = true; // 不要讓群組外框也閃
        Select((Border)sender);
        if (e.ClickCount >= 2) { _dragItem = null; Launch(gi.Path); return; }
        _dragItem = gi;
        _dragOrigin = e.GetPosition(this);
    }

    private void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragItem == null || e.LeftButton != MouseButtonState.Pressed) { _dragItem = null; return; }
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _dragItem;
        _dragItem = null;
        var data = new DataObject("DesktidyPath", item.Path);
        DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent("DesktidyPath");
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        _flashTimer.Stop();
        Root.BorderBrush = ok ? SelectBorder : new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        Root.BorderThickness = ok ? new Thickness(2) : new Thickness(1);
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => ResetBorder();

    private void ResetBorder()
    {
        Root.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        Root.BorderThickness = new Thickness(1);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        ResetBorder();
        if (e.Data.GetData("DesktidyPath") is not string path) return;
        if (_items.Any(i => i.Path == path)) return; // 拖回自己的群組
        _host.MoveItem(path, _group);
        e.Handled = true;
    }

    // ───────── 右鍵選單 ─────────

    private static ContextMenu NewMenu() => new();

    // 本視窗是不搶焦點的工具視窗，選單不會因點到別處而自動關閉；
    // 開啟時先把焦點交給本程式，並監看焦點離開（點到其他程式或桌面）就關閉選單。
    private void ShowMenu(ContextMenu menu, UIElement target)
    {
        Native.SetForegroundWindow(_hwnd);
        menu.PlacementTarget = target;
        menu.StaysOpen = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) =>
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
            if (pid != (uint)Environment.ProcessId) menu.IsOpen = false;
        };
        menu.Closed += (_, _) => timer.Stop();
        menu.IsOpen = true;
        timer.Start();
    }

    private static MenuItem Item(string header, Action click, bool? check = null)
    {
        var mi = new MenuItem { Header = header };
        if (check != null) { mi.IsCheckable = false; mi.IsChecked = check.Value; }
        mi.Click += (_, _) => click();
        return mi;
    }

    private void Item_RightClick(object sender, MouseButtonEventArgs e)
    {
        var gi = ItemOf(sender);
        if (gi == null) return;
        e.Handled = true;
        Select((Border)sender);

        var menu = NewMenu();
        menu.Items.Add(Item("開啟", () => Launch(gi.Path)));
        if (gi.Path.Equals("::{645FF040-5081-101B-9F08-00AA002F954E}", StringComparison.OrdinalIgnoreCase))
            // 旗標 0：系統會先跳出確認對話框，沒有誤清的風險
            menu.Items.Add(Item("清空資源回收筒", () => EmptyRecycleBin(gi.Path)));
        if (!gi.Path.StartsWith("::{")) // 系統圖示（本機、資源回收筒）沒有這兩項
        {
            menu.Items.Add(Item("以系統管理員身分執行", () => Launch(gi.Path, "runas")));
            menu.Items.Add(Item("開啟檔案位置", () =>
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{gi.Path}\"") { UseShellExecute = true })));
        }
        menu.Items.Add(new Separator());

        menu.Items.Add(Item("重新命名…", () =>
        {
            // 只改這裡顯示的名稱，不會更動桌面上的實際檔案
            var name = RenameDialog.Ask("重新命名圖示（只改顯示名稱）", gi.Name);
            if (name != null) { _host.SetAlias(gi.Path, name); ApplyStyle(); }
        }));
        if (_host.GetAlias(gi.Path) != null)
            menu.Items.Add(Item("還原原本名稱", () => { _host.SetAlias(gi.Path, null); ApplyStyle(); }));

        var move = new MenuItem { Header = "移至群組" };
        foreach (var name in _host.GroupNames())
            move.Items.Add(Item(name, () => _host.MoveItem(gi.Path, name), name == _group));
        menu.Items.Add(move);
        menu.Items.Add(Item("還原為自動分類", () => _host.MoveItem(gi.Path, null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("內容", () => Launch(gi.Path, "properties")));

        ShowMenu(menu, (UIElement)sender);
    }

    private void Root_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        Select(null);
        FlashGroup();

        var menu = NewMenu();

        menu.Items.Add(Item("重新命名群組…", () =>
        {
            var name = RenameDialog.Ask("重新命名群組", _rect.Title ?? _group);
            if (name != null) SaveStyle(_rect with { Title = name });
        }));
        if (_rect.Title != null)
            menu.Items.Add(Item("還原群組原名", () => SaveStyle(_rect with { Title = null })));
        menu.Items.Add(new Separator());

        var color = new MenuItem { Header = "背景顏色" };
        foreach (var (name, hex) in Colors)
            color.Items.Add(Item(name, () => SaveStyle(_rect with { Color = hex }),
                string.Equals(hex, _rect.Color, StringComparison.OrdinalIgnoreCase)));
        menu.Items.Add(color);

        var opacity = new MenuItem { Header = "透明度" };
        foreach (var o in Opacities)
            opacity.Items.Add(Item($"{o}%", () => SaveStyle(_rect with { Opacity = o }), _rect.Opacity == o));
        menu.Items.Add(opacity);

        var size = new MenuItem { Header = "圖示大小" };
        foreach (var (name, s) in IconSizes)
            size.Items.Add(Item(name, () => SaveStyle(_rect with { IconSize = s }), _rect.IconSize == s));
        menu.Items.Add(size);

        var spacing = new MenuItem { Header = "圖示間距" };
        foreach (var (name, px) in Spacings)
            spacing.Items.Add(Item(name, () => SaveStyle(_rect with { Spacing = px }), _rect.Spacing == px));
        menu.Items.Add(spacing);

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("顯示圖示名稱", () => SaveStyle(_rect with { ShowNames = !_rect.ShowNames }), _rect.ShowNames));
        menu.Items.Add(Item("鎖定位置與大小", () => SaveStyle(_rect with { Locked = !_rect.Locked }), _rect.Locked));
        menu.Items.Add(Item(_rect.Collapsed ? "展開群組" : "收合群組（雙擊標題列）", ToggleCollapse));

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("套用此群組的外觀到全部群組", () => _host.ApplyStyleToAll(_rect)));
        menu.Items.Add(Item("還原預設樣式", () => SaveStyle(_rect with
        {
            Color = "#202428", Opacity = 70, IconSize = 36, Title = null,
            ShowNames = true, Spacing = 2, Locked = false, Collapsed = false,
        })));

        ShowMenu(menu, this);
    }
}
