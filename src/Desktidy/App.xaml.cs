using Desktidy.Services;
using System.IO;
using System.Windows;
using System.Windows.Interop;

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
    private readonly StaWorker _worker = new("Desktidy.Scan");
    private HwndSource? _messageWindow;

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

        // 拿到單一執行個體鎖後立刻開始接收 --exit / 重複啟動的通知，避免啟動中的空窗期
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
        CreateMessageWindow();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        if (_classifier.UsedEmbeddedDefault)
            _tray!.ShowBalloonTip(5000, "Desktidy", "分類檔 data\\categories.json 讀取失敗，已改用內建分類。詳情請看記錄檔。",
                System.Windows.Forms.ToolTipIcon.Warning);
        Refresh();
        StartWatching();
        ZLog.Write($"start v{AppVersion} progman={Native.Progman} desktopHost={Native.DesktopHost}");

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
        _debounce ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _debounce.Tick -= DebounceTick;
        _debounce.Tick += DebounceTick;
        foreach (var old in _watchers) old.Dispose();
        _watchers.Clear();

        void Trigger(string? name)
        {
            if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return;
            Dispatcher.BeginInvoke(() => { _debounce!.Stop(); _debounce.Start(); });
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
                    InternalBufferSize = 64 * 1024,
                };
                w.Created += (_, e) => Trigger(e.Name);
                w.Deleted += (_, e) => Trigger(e.Name);
                w.Renamed += (_, e) => Trigger(e.Name);
                // 短時間大量變動會讓緩衝區溢位，監看就此停止；重建監看並整個重新整理一次
                w.Error += (_, e) => Dispatcher.BeginInvoke(() => OnWatcherError(e.GetException()));
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Warn($"無法監看 {dir}，仍可用系統匣的「重新整理分類」", ex); }
        }
    }

    private void DebounceTick(object? sender, EventArgs e) { _debounce!.Stop(); Refresh(); }

    private DateTime _lastWatcherRestart = DateTime.MinValue;

    private void OnWatcherError(Exception ex)
    {
        Log.Warn("桌面資料夾監看發生錯誤，重新建立監看", ex);
        // 避免錯誤一直重複時不停重建
        var wait = DateTime.UtcNow - _lastWatcherRestart < TimeSpan.FromSeconds(10) ? 5000 : 500;
        _lastWatcherRestart = DateTime.UtcNow;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(wait) };
        t.Tick += (_, _) => { t.Stop(); StartWatching(); Refresh(); };
        t.Start();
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

        var desktop = Native.DesktopHost; // 每次只取一次（已快取），不再每個群組各找一次
        bool raised = _windows.Values.Any(w => !w.IsAboveDesktop(desktop));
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

    private bool _refreshing, _refreshPending, _pendingFull;

    /// <summary>
    /// 重新掃描桌面並更新群組。掃描、分類與圖示載入在背景執行緒進行，UI 不會因為離線的網路磁碟而卡住。
    /// 只動有變化的群組（新增 / 移除 / 內容改變），其餘群組不重建，避免畫面閃動。
    /// 掃描中又被要求重新整理時，等這次結束後再跑一次。
    /// </summary>
    private async void Refresh(bool full = false)
    {
        _pendingFull |= full;
        if (_refreshing) { _refreshPending = true; return; }
        _refreshing = true;
        try
        {
            do
            {
                _refreshPending = false;
                bool doFull = _pendingFull;
                _pendingFull = false;
                var overrides = _overrides.Snapshot();
                var classifier = _classifier!;
                var items = await _worker.Run(() => ScanAndClassify(classifier, overrides));
                ApplyScan(items, doFull);
            } while (_refreshPending);
        }
        catch (Exception ex) { Log.Error("重新整理群組失敗", ex); }
        finally { _refreshing = false; }
    }

    private static List<Models.DesktopItem> ScanAndClassify(Classifier classifier, Func<string, string?> overrides)
    {
        var items = DesktopScanner.Scan();
        foreach (var i in items) i.Category = overrides(i.Path) ?? classifier.Classify(i);
        foreach (var i in items) IconLoader.Load(i.Path); // 先在背景載好圖示，UI 只讀快取
        IconLoader.Prune(items.Select(i => i.Path));
        return items;
    }

    private void ApplyScan(List<Models.DesktopItem> items, bool full)
    {
        if (full)
        {
            foreach (var w in _windows.Values) w.Close();
            _windows.Clear();
        }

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
        var areas = WorkAreas();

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
                var (x, y) = FindFreeSlot(areas, w0, h0, gap, groups.Keys.Union(_windows.Keys));
                rect = new GroupRect(x, y, w0, h0);
                _store.Set(name, rect);
            }
            else
            {
                rect = Reachable(rect, areas);
                if (rect != _store.Get(name)) _store.Set(name, rect);
            }
            var win = new GroupWindow(name, list, rect, _store, _host!);
            _windows[name] = win;
            win.Show();
            win.HighlightNew(newPaths);
        }
        HideDesktopIcons();
    }

    // ───────── 多螢幕：擺放位置與拉回畫面外的群組 ─────────

    /// <summary>各螢幕的工作區（實體像素，不含工作列），主螢幕排第一。</summary>
    private static List<Box> WorkAreas() =>
        System.Windows.Forms.Screen.AllScreens
            .OrderByDescending(s => s.Primary)
            .Select(s => new Box(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height))
            .ToList();

    private static int TitleBarPixels => (int)Math.Ceiling(30 * Native.GetDpiForSystem() / 96.0);

    private static GroupRect Reachable(GroupRect r, IReadOnlyList<Box> areas)
    {
        var b = ScreenGeometry.EnsureReachable(new Box(r.X, r.Y, r.W, r.H), areas, TitleBarPixels);
        return b == new Box(r.X, r.Y, r.W, r.H) ? r : r with { X = b.X, Y = b.Y, W = b.W, H = b.H };
    }

    // 在各螢幕上找第一個不與現有群組重疊的位置
    // names：目前所有有項目的群組（包含尚未建立視窗、但已有記錄位置的群組），避免新群組蓋到它們
    private (int x, int y) FindFreeSlot(IReadOnlyList<Box> areas, int w, int h, int gap, IEnumerable<string> names)
    {
        var used = names.Select(n => _store.Get(n)).Where(r => r != null).Select(r => new Box(r!.X, r.Y, r.W, r.H)).ToList();
        return ScreenGeometry.FindFreeSlot(areas, used, w, h, gap);
    }

    // 螢幕設定改變（拔掉外接螢幕、改解析度）：稍等系統穩定後，把跑到畫面外的群組拉回來
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            var areas = WorkAreas();
            foreach (var w in _windows.Values)
            {
                var r = Reachable(w.Layout, areas);
                if (r != w.Layout)
                {
                    Log.Info($"群組移回可見範圍：({w.Layout.X},{w.Layout.Y}) -> ({r.X},{r.Y})");
                    w.SetRect(r);
                }
            }
        };
        t.Start();
    });

    // ───────── Explorer 重新啟動：原生桌面圖示會重新出現，要再藏一次 ─────────

    private uint _taskbarCreated;

    private void CreateMessageWindow()
    {
        // 隱藏的頂層視窗（不是 message-only 視窗，才收得到廣播的 TaskbarCreated）
        _messageWindow = new HwndSource(new HwndSourceParameters("Desktidy.Messages") { WindowStyle = 0, Width = 0, Height = 0 });
        _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        // 以系統管理員身分執行時，仍允許一般權限的 Explorer 送來這個訊息
        Native.ChangeWindowMessageFilterEx(_messageWindow.Handle, _taskbarCreated, Native.MSGFLT_ALLOW, IntPtr.Zero);
        _messageWindow.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (_taskbarCreated != 0 && (uint)msg == _taskbarCreated) OnExplorerRestarted();
            return IntPtr.Zero;
        });
    }

    private void OnExplorerRestarted()
    {
        Log.Info("Explorer 重新啟動，重新隱藏桌面圖示");
        Native.InvalidateDesktopHost();
        // 桌面圖示清單可能比工作列晚一點建立，分幾次重試
        int step = 0;
        var delays = new[] { 500, 1000, 2000, 4000 };
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delays[0]) };
        t.Tick += (_, _) =>
        {
            Native.InvalidateDesktopHost();
            HideDesktopIcons();
            foreach (var w in _windows.Values) w.PlaceAboveDesktop();
            if (++step >= delays.Length) { t.Stop(); return; }
            t.Interval = TimeSpan.FromMilliseconds(delays[step]);
        };
        t.Start();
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
                mi.Checked = _windows.Count > 0 && _windows.Values.All(w => isOn(w.Layout));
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
            bool target = !_windows.Values.All(w => w.Layout.ShowNames);
            foreach (var w in _windows.Values) w.UpdateStyle(r => r with { ShowNames = target });
        });
        var lockAll = new System.Windows.Forms.ToolStripMenuItem("鎖定群組（全部群組）");
        lockAll.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            bool target = !_windows.Values.All(w => w.Layout.Locked);
            foreach (var w in _windows.Values) w.UpdateStyle(r => r with { Locked = target });
        });
        menu.Opening += (_, _) =>
        {
            showNames.Checked = _windows.Count > 0 && _windows.Values.All(w => w.Layout.ShowNames);
            lockAll.Checked = _windows.Count > 0 && _windows.Values.All(w => w.Layout.Locked);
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
        // 開機時啟動：勾選狀態每次開選單時從登錄檔讀取，反映實際狀態（包含工作管理員裡的停用）
        var startup = new System.Windows.Forms.ToolStripMenuItem("開機時啟動");
        startup.Click += (_, _) =>
        {
            bool target = !StartupManager.IsEnabled();
            if (!StartupManager.SetEnabled(target))
                MessageBox.Show("無法變更開機啟動設定，詳情請看記錄檔。", "Desktidy", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        menu.Opening += (_, _) => startup.Checked = StartupManager.IsEnabled();
        menu.Items.Add(startup);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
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
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _messageWindow?.Dispose();
        _worker.Dispose();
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
