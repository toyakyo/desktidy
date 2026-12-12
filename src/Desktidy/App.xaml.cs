using Desktidy.Services;
using System.IO;
using System.Windows;

namespace Desktidy;

public partial class App : Application
{
    private readonly Dictionary<string, GroupWindow> _windows = new();
    private System.Windows.Forms.NotifyIcon? _tray;
    private Mutex? _mutex;
    private IntPtr _listView;
    private LayoutStore _store = null!;
    private OverrideStore _overrides = null!;
    private OverrideStore _aliases = null!;
    private Classifier? _classifier;
    private GroupHost? _host;

    private static bool HasArg(StartupEventArgs e, string name) =>
        e.Args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 緊急還原：程式被強制結束時桌面圖示可能仍是隱藏狀態，執行 Desktidy.exe --restore 即可
        if (HasArg(e, "--restore"))
        {
            ShowNativeDesktopIcons();
            Shutdown();
            return;
        }

        // 給安裝程式用：請執行中的 Desktidy 還原桌面圖示並結束，等它結束後再保險地還原一次。
        // 結束代碼 0 = 已沒有 Desktidy 在執行；1 = 逾時仍在執行。
        if (HasArg(e, "--exit"))
        {
            bool gone = InstanceSignals.RequestExitAndWait(TimeSpan.FromSeconds(10));
            ShowNativeDesktopIcons();
            Log.Info($"--exit: {(gone ? "執行中的程式已結束" : "逾時，仍有程式在執行")}");
            Shutdown(gone ? 0 : 1);
            return;
        }

        _mutex = new Mutex(true, InstanceSignals.MutexName, out bool created);
        if (!created)
        {
            // 已經在執行：請它閃一下群組讓使用者看到，而不是什麼都沒發生
            if (!InstanceSignals.SignalActivate())
                MessageBox.Show("另一個版本的 Desktidy 正在執行。\n請先在系統匣圖示按右鍵，選「結束並還原桌面圖示」，再重新開啟。",
                    "Desktidy", MessageBoxButton.OK, MessageBoxImage.Information);
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        Log.Cleanup();
        Log.Info($"啟動 Desktidy v{AppVersion}，{Environment.OSVersion}，{(Environment.Is64BitProcess ? "x64" : "x86")}");
        HookCrashHandlers();
        AppPaths.MigrateLegacy();
        _store = new LayoutStore();
        _overrides = new OverrideStore();
        _aliases = new OverrideStore("aliases.json");
        ZLog.Enabled = HasArg(e, "--zlog");

        _classifier = Classifier.Load(Path.Combine(AppContext.BaseDirectory, "data", "categories.json"));
        _host = new GroupHost(
            () => _classifier.CategoryNames.Distinct().ToList(),
            (path, group) =>
            {
                _overrides.Set(path, group);
                // 拖曳進行中不能立刻更新（來源視窗可能被關閉），延後處理
                Dispatcher.BeginInvoke(() => Refresh(), System.Windows.Threading.DispatcherPriority.Background);
            },
            path => _aliases.Get(path),
            (path, name) => _aliases.Set(path, name),
            src =>
            {
                // 只複製外觀（顏色、透明度、圖示大小、間距、是否顯示名稱），不動位置、大小、標題與鎖定
                foreach (var w in _windows.Values)
                    w.UpdateStyle(r => r with
                    {
                        Color = src.Color, Opacity = src.Opacity, IconSize = src.IconSize,
                        Spacing = src.Spacing, ShowNames = src.ShowNames,
                    });
            });

        AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreDesktopIcons();

        BuildTray();
        if (_classifier.UsedEmbeddedDefault)
            _tray!.ShowBalloonTip(5000, "Desktidy", "分類檔 data\\categories.json 讀取失敗，已改用內建分類。詳情請看記錄檔。",
                System.Windows.Forms.ToolTipIcon.Warning);
        InstanceSignals.Listen(
            onExit: () => Dispatcher.BeginInvoke(() =>
            {
                Log.Info("收到 --exit：還原桌面圖示並結束");
                RestoreDesktopIcons();
                Shutdown();
            }),
            onActivate: () => Dispatcher.BeginInvoke(() =>
            {
                foreach (var w in _windows.Values) { w.PlaceAboveDesktop(); w.Flash(); }
                _tray?.ShowBalloonTip(3000, "Desktidy", "Desktidy 已經在執行中。在系統匣圖示按右鍵可開啟選單。",
                    System.Windows.Forms.ToolTipIcon.Info);
            }));
        Refresh();
        StartWatching();
        ZLog.Write($"start v{AppVersion} progman={Native.Progman} desktopHost={Native.DesktopHost}", _windows.Values.FirstOrDefault());

        // 「顯示桌面」會把桌面視窗拉到最上層蓋住群組。定時檢查：只在「桌面被拉上來」與「還原」這兩個時間點調整 Z 順序，
        // 平常（桌面在最底層）完全不動視窗，避免閃動。
        _zTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _zTimer.Tick += (_, _) => ZTick();
        _zTimer.Start();
    }

    // ───────── 監看桌面資料夾：新增 / 刪除 / 改名捷徑後自動更新群組 ─────────

    private readonly List<FileSystemWatcher> _watchers = new();
    private System.Windows.Threading.DispatcherTimer? _debounce;
    private HashSet<string>? _known;

    private void StartWatching()
    {
        // 建立一個捷徑常會連續觸發多次事件，等 1 秒沒有新事件再更新一次
        _debounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };

        void Trigger(string? name)
        {
            if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return;
            Dispatcher.BeginInvoke(() => { _debounce.Stop(); _debounce.Start(); });
        }

        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in dirs)
        {
            try
            {
                var w = new FileSystemWatcher(dir)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    IncludeSubdirectories = false,
                };
                w.Created += (_, e) => Trigger(e.Name);
                w.Deleted += (_, e) => Trigger(e.Name);
                w.Renamed += (_, e) => Trigger(e.Name);
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch { /* 該資料夾無法監看時，仍可用系統匣的「重新整理分類」 */ }
        }
    }

    private System.Windows.Threading.DispatcherTimer? _zTimer;
    private bool _desktopRaised;
    private DateTime _settleAt = DateTime.MaxValue;
    private int _settleStep;
    private readonly Queue<DateTime> _zActions = new();
    private DateTime _zPausedUntil = DateTime.MinValue;

    private void ZTick()
    {
        var now = DateTime.UtcNow;
        if (now < _zPausedUntil || _windows.Count == 0) return;

        bool raised = _windows.Values.Any(w => !w.IsAboveDesktop());
        if (raised)
        {
            if (!GuardAllows(now)) return;
            ZLog.Write("desktop raised above groups -> re-seat groups", _windows.Values.First());
            foreach (var w in _windows.Values) w.PlaceAboveDesktop();
            _desktopRaised = true;
            return;
        }

        if (_desktopRaised)
        {
            // 桌面回到最底層（顯示桌面被還原）：還原的程式視窗可能落在群組下方，稍等動畫結束後把群組排回桌面正上方
            _desktopRaised = false;
            _settleStep = 0;
            _settleAt = now.AddMilliseconds(300);
        }
        if (now >= _settleAt)
        {
            if (!GuardAllows(now)) { _settleAt = DateTime.MaxValue; return; }
            ZLog.Write($"settle {_settleStep + 1}: move groups back above desktop only", _windows.Values.First());
            foreach (var w in _windows.Values) w.PlaceAboveDesktop();
            _settleStep++;
            _settleAt = _settleStep >= 2 ? DateTime.MaxValue : now.AddMilliseconds(600);
        }
    }

    // 保險：短時間內調整太多次（代表和系統外殼互相拉扯）就暫停一陣子，避免畫面不停閃動
    private bool GuardAllows(DateTime now)
    {
        while (_zActions.Count > 0 && (now - _zActions.Peek()).TotalSeconds > 3) _zActions.Dequeue();
        if (_zActions.Count >= 6)
        {
            _zPausedUntil = now.AddSeconds(30);
            _zActions.Clear();
            ZLog.Write("too many adjustments in 3s -> pause 30s", _windows.Values.First());
            return false;
        }
        _zActions.Enqueue(now);
        return true;
    }

    /// <summary>
    /// 重新掃描桌面並更新群組。只動有變化的群組（新增 / 移除 / 內容改變），其餘群組不重建，避免畫面閃動。
    /// </summary>
    private void Refresh(bool full = false)
    {
        if (full)
        {
            foreach (var w in _windows.Values) w.Close();
            _windows.Clear();
        }

        var items = DesktopScanner.Scan();
        foreach (var i in items) i.Category = _overrides.Get(i.Path) ?? _classifier!.Classify(i);
        var groups = items.GroupBy(i => i.Category).ToDictionary(g => g.Key, g => g.OrderBy(i => i.Name).ToList());

        // 與上一次掃描比較，找出新出現的項目（第一次掃描不算新增）
        var currentPaths = items.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newPaths = _known == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : currentPaths.Where(p => !_known.Contains(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _known = currentPaths;

        // 已空的群組：關閉
        foreach (var name in _windows.Keys.Except(groups.Keys).ToList())
        {
            _windows[name].Close();
            _windows.Remove(name);
        }

        double scale = Native.GetDpiForSystem() / 96.0;
        int w0 = (int)(320 * scale), h0 = (int)(240 * scale), gap = (int)(16 * scale);

        // 現有群組：更新內容；新群組：建立（依項目多寡排序，讓大群組先佔位）
        foreach (var (name, list) in groups.OrderByDescending(g => g.Value.Count))
        {
            if (_windows.TryGetValue(name, out var existing))
            {
                existing.SetItems(list);
                existing.HighlightNew(newPaths);
                continue;
            }

            var rect = _store.Get(name);
            if (rect == null)
            {
                var (x, y) = FindFreeSlot(w0, h0, gap, groups.Keys.Union(_windows.Keys));
                rect = new GroupRect(x, y, w0, h0);
                _store.Set(name, rect);
            }
            var win = new GroupWindow(name, list, rect, _store, _host!);
            _windows[name] = win;
            win.Show();
            win.HighlightNew(newPaths);
        }
        HideDesktopIcons();
    }

    // 在螢幕上找第一個不與現有群組重疊的位置
    // names：目前所有有項目的群組（包含尚未建立視窗、但已有記錄位置的群組），避免新群組蓋到它們
    private (int x, int y) FindFreeSlot(int w, int h, int gap, IEnumerable<string> names)
    {
        int sw = Native.GetSystemMetrics(0), sh = Native.GetSystemMetrics(1);
        var used = names.Select(n => _store.Get(n)).Where(r => r != null).Select(r => r!).ToList();
        for (int y = gap; y + h <= sh; y += h + gap)
            for (int x = gap; x + w <= sw; x += w + gap)
                if (!used.Any(r => x < r.X + r.W && x + w > r.X && y < r.Y + r.H && y + h > r.Y))
                    return (x, y);
        return (gap, gap); // 螢幕排滿了就疊在左上角，由使用者自行拖開
    }

    // ───────── 當掉時的處理：寫記錄、還原桌面圖示、告訴使用者，再結束 ─────────

    private int _crashing;

    private void HookCrashHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Crash("UI 執行緒未處理的例外", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // 這裡回傳後程序一定會結束，只能盡量記錄與還原
            Log.Error($"未處理的例外（IsTerminating={args.IsTerminating}）", args.ExceptionObject as Exception);
            RestoreDesktopIcons();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("背景工作未處理的例外", args.Exception);
            args.SetObserved();
        };
    }

    private void Crash(string what, Exception ex)
    {
        if (Interlocked.Exchange(ref _crashing, 1) == 1) return;
        Log.Error(what, ex);
        RestoreDesktopIcons();
        try
        {
            MessageBox.Show($"Desktidy 發生錯誤，需要結束。桌面圖示已還原。\n\n{ex.Message}\n\n記錄檔：{Log.CurrentFile}",
                "Desktidy", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
        Shutdown(2);
    }

    private static void ShowNativeDesktopIcons()
    {
        var lv = Native.FindDesktopListView();
        if (lv != IntPtr.Zero) Native.ShowWindow(lv, 5);
    }

    private void HideDesktopIcons()
    {
        _listView = Native.FindDesktopListView();
        if (_listView != IntPtr.Zero) Native.ShowWindow(_listView, 0);
    }

    private void RestoreDesktopIcons()
    {
        if (_listView != IntPtr.Zero) { Native.ShowWindow(_listView, 5); _listView = IntPtr.Zero; }
    }

    // 系統匣子選單：一次設定全部群組；勾選 = 所有群組目前都是這個值
    private System.Windows.Forms.ToolStripMenuItem AllGroupsMenu(
        string title, IEnumerable<(string Label, Func<GroupRect, bool> IsOn, Func<GroupRect, GroupRect> Apply)> options)
    {
        var parent = new System.Windows.Forms.ToolStripMenuItem(title);
        var items = new List<(System.Windows.Forms.ToolStripMenuItem Item, Func<GroupRect, bool> IsOn)>();
        foreach (var (label, isOn, apply) in options)
        {
            var mi = new System.Windows.Forms.ToolStripMenuItem(label);
            mi.Click += (_, _) => Dispatcher.Invoke(() =>
            {
                foreach (var w in _windows.Values) w.UpdateStyle(apply);
            });
            parent.DropDownItems.Add(mi);
            items.Add((mi, isOn));
        }
        parent.DropDownOpening += (_, _) =>
        {
            foreach (var (mi, isOn) in items)
                mi.Checked = _windows.Count > 0 && _windows.Values.All(w => isOn(w.Style));
        };
        return parent;
    }

    private void BuildTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("重新整理分類", null, (_, _) => Dispatcher.Invoke(() => Refresh()));
        // 全群組選項：勾選狀態 = 所有群組目前都開啟；點擊 = 全部一起切換
        var showNames = new System.Windows.Forms.ToolStripMenuItem("顯示圖示名稱（全部群組）");
        showNames.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            bool target = !_windows.Values.All(w => w.Style.ShowNames);
            foreach (var w in _windows.Values) w.UpdateStyle(r => r with { ShowNames = target });
        });
        var lockAll = new System.Windows.Forms.ToolStripMenuItem("鎖定群組（全部群組）");
        lockAll.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            bool target = !_windows.Values.All(w => w.Style.Locked);
            foreach (var w in _windows.Values) w.UpdateStyle(r => r with { Locked = target });
        });
        menu.Opening += (_, _) =>
        {
            showNames.Checked = _windows.Count > 0 && _windows.Values.All(w => w.Style.ShowNames);
            lockAll.Checked = _windows.Count > 0 && _windows.Values.All(w => w.Style.Locked);
        };
        menu.Items.Add(showNames);
        menu.Items.Add(lockAll);
        menu.Items.Add(AllGroupsMenu("全部群組：背景顏色",
            GroupWindow.Colors.Select(c => (c.Name, (Func<GroupRect, bool>)(r => string.Equals(r.Color, c.Hex, StringComparison.OrdinalIgnoreCase)),
                (Func<GroupRect, GroupRect>)(r => r with { Color = c.Hex })))));
        menu.Items.Add(AllGroupsMenu("全部群組：透明度",
            GroupWindow.Opacities.Select(o => ($"{o}%", (Func<GroupRect, bool>)(r => r.Opacity == o),
                (Func<GroupRect, GroupRect>)(r => r with { Opacity = o })))));
        menu.Items.Add(AllGroupsMenu("全部群組：圖示大小",
            GroupWindow.IconSizes.Select(s => (s.Name, (Func<GroupRect, bool>)(r => r.IconSize == s.Size),
                (Func<GroupRect, GroupRect>)(r => r with { IconSize = s.Size })))));
        menu.Items.Add(AllGroupsMenu("全部群組：圖示間距",
            GroupWindow.Spacings.Select(s => (s.Name, (Func<GroupRect, bool>)(r => r.Spacing == s.Px),
                (Func<GroupRect, GroupRect>)(r => r with { Spacing = s.Px })))));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("重設群組排列", null, (_, _) => Dispatcher.Invoke(() =>
        {
            LayoutStore.DeleteFile();
            _store = new LayoutStore();
            Refresh(full: true);
        }));
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem("Desktidy v" + AppVersion) { Enabled = false });
        menu.Items.Add("結束並還原桌面圖示", null, (_, _) => Dispatcher.Invoke(() =>
        {
            RestoreDesktopIcons();
            Shutdown();
        }));

        // 使用程式本身（exe）的圖示
        System.Drawing.Icon? icon = null;
        try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Text = "Desktidy v" + AppVersion,
            Visible = true,
            ContextMenuStrip = menu,
        };
    }

    public static string AppVersion =>
        (System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "1.0.0")
        .Split('+')[0];

    protected override void OnExit(ExitEventArgs e)
    {
        RestoreDesktopIcons();
        InstanceSignals.StopListening();
        foreach (var w in _watchers) w.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        if (_mutex != null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
        }
        if (_store != null) Log.Info($"結束（代碼 {e.ApplicationExitCode}）");
        base.OnExit(e);
    }
}
