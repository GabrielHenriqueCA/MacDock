using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MacDock.Core.Dock;
using MacDock.Core.Native;
using MacDock.Core.Pinned;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Janela de conteúdo do Dock: transparente (layered), topmost, WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
/// ocupa a largura do monitor principal na base. O fundo com blur é a <see cref="BackdropWindow"/>.
/// </summary>
public partial class DockWindow : Window
{
    private readonly DockSettings _settings;
    private readonly SettingsStore _store;
    private readonly WindowService _windowService = new();
    private readonly WindowEventWatcher _watcher = new();
    private readonly IconCache _icons;
    private readonly DockTheme _theme;
    private readonly BackdropWindow _backdrop;
    private readonly NativeTaskbar _nativeTaskbar = new(NativeTaskbar.DefaultStatePath);
    private readonly DispatcherTimer _refreshDebounce;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _pinSyncDebounce;
    private readonly DispatcherTimer _fullscreenTimer;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private readonly Dictionary<string, DockItem> _byKey = new();
    private List<DockItem> _items = new();
    private List<string> _runningOrder = new();
    private HashSet<IntPtr> _knownWindows = new();
    private readonly List<(string Path, bool Created)> _pinChanges = new();
    private FileSystemWatcher? _pinWatcher;
    private AppBar? _appBar;
    private LaunchpadWindow? _launchpad;
    private WindowPicker? _picker;
    private IntPtr _hwnd;
    private bool _trashFull;
    private bool _pendingRefresh;
    private bool _shuttingDown;
    private bool _fullscreenHidden;

    internal DockWindow(DockSettings settings, SettingsStore store)
    {
        InitializeComponent();
        _settings = settings;
        _store = store;
        _theme = DockTheme.Current();
        _backdrop = new BackdropWindow(!_theme.IsLight);

        // 128 px bastam para o ícone ampliado até ~120 px físicos; acima disso, 256.
        double maxPx = _settings.IconSize * Math.Max(1, _settings.MaxScale) * SystemDpiScale();
        _icons = new IconCache(!_theme.IsLight, maxPx <= 120 ? 128 : 256);

        PanelBg.Background = _theme.PanelFill;
        PanelBg.BorderBrush = _theme.PanelBorder;
        PanelBg.CornerRadius = new CornerRadius(CornerRadiusDip);
        ShadowShape.CornerRadius = new CornerRadius(CornerRadiusDip);

        _refreshDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _refreshDebounce.Tick += (_, _) =>
        {
            _refreshDebounce.Stop();
            Refresh();
        };

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _pollTimer.Tick += (_, _) =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            UpdateTrash();
            long tTrash = sw.ElapsedMilliseconds;
            if (_settings.HideNativeTaskbar) _nativeTaskbar.EnsureHidden();
            long tTray = sw.ElapsedMilliseconds;
            Refresh(); // rede de segurança caso algum evento se perca
            if (DebugLog) Log.Write($"[debug] poll: lixeira={tTrash}ms barra={tTray - tTrash}ms refresh={sw.ElapsedMilliseconds - tTray}ms (enum={_dbgEnumMs}ms layout={_dbgLayoutMs}ms)");
        };

        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _fullscreenTimer.Tick += (_, _) => CheckFullscreen();

        _pinSyncDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _pinSyncDebounce.Tick += (_, _) =>
        {
            _pinSyncDebounce.Stop();
            ApplyPinChanges();
        };
    }

    // ---- Medidas (DIPs) ----
    private double IconSizeDip => _settings.IconSize;
    private double MaxScale => _settings.Magnification ? _settings.MaxScale : 1.0;
    private double Gap => Math.Round(IconSizeDip * 0.04);
    private double SeparatorWidth => Math.Round(IconSizeDip * 0.32);
    private double PadX => Math.Round(IconSizeDip * 0.10);
    private double PadTop => Math.Round(IconSizeDip * 0.08);
    private double PadBottom => Math.Round(IconSizeDip * 0.16);
    private double PanelHeight => IconSizeDip + PadTop + PadBottom;
    private double CornerRadiusDip => Math.Round(IconSizeDip * 0.40);
    private const double BottomMargin = 5;
    private const double LabelRoom = 44;
    private double WindowHeightDip => Math.Ceiling(IconSizeDip * Math.Max(_settings.MaxScale, 1.0) + PadBottom + BottomMargin + LabelRoom + 12);

    private static double SystemDpiScale()
    {
        IntPtr mon = User32.MonitorFromPoint(new POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTOPRIMARY);
        return Shcore.GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
    }

    public void Start()
    {
        IntPtr backdropHwnd = _backdrop.EnsureHandle();
        _hwnd = new WindowInteropHelper(this) { Owner = backdropHwnd }.EnsureHandle();
        User32.AddExStyle(_hwnd, User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        // Se uma execução anterior travou com a barra escondida, devolve antes de decidir de novo.
        _nativeTaskbar.RecoverIfNeeded();
        if (_settings.HideNativeTaskbar)
        {
            _nativeTaskbar.Hide();
            // O Explorer costuma reexibir a barra logo após mudar o autohide: confirma em seguida.
            foreach (int ms in new[] { 400, 1500 })
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    _nativeTaskbar.EnsureHidden();
                };
                t.Start();
            }
        }

        PositionOnPrimaryMonitor();
        _backdrop.Show();
        Show();
        PositionOnPrimaryMonitor();

        UpdateTrash(force: true);
        Refresh();

        _watcher.WindowEvent += OnWindowEvent;
        _watcher.Start();
        _pollTimer.Start();
        _fullscreenTimer.Start();
        StartAutoHide();
        StartPinWatcher();

        SystemEventsHook();
        if (DebugLog)
        {
            var dbg = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            dbg.Tick += (_, _) =>
            {
                Log.Write($"[debug] 10s: quadros={DebugCounters.Frames} refresh={DebugCounters.Refreshes} eventos={DebugCounters.Events} relevantes={DebugCounters.RelevantEvents} animando={_animating}");
                DebugCounters.Frames = DebugCounters.Refreshes = DebugCounters.Events = DebugCounters.RelevantEvents = 0;
            };
            dbg.Start();
        }
        Log.Write($"Fundo do Dock: {_backdrop.BackdropMode}; material: {_backdrop.BackdropMaterial}");
    }

    public void Shutdown()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        _pollTimer.Stop();
        _fullscreenTimer.Stop();
        StopAutoHide();
        _refreshDebounce.Stop();
        _watcher.Dispose();
        _pinWatcher?.Dispose();
        StopAnimating();
        _appBar?.Remove();
        RestoreNativeTaskbar();
        _launchpad?.Close();
        Close();
        _backdrop.Close();
    }

    /// <summary>Devolve a barra do Windows (usado ao sair e em erros fatais).</summary>
    public void RestoreNativeTaskbar()
    {
        try
        {
            _nativeTaskbar.Restore();
        }
        catch (Exception ex)
        {
            Log.Write("Falha ao devolver a barra do Windows: " + ex.Message);
        }
    }

    public bool NativeTaskbarHidden
    {
        get => _settings.HideNativeTaskbar;
        set
        {
            _settings.HideNativeTaskbar = value;
            SaveSettings();
            if (value) _nativeTaskbar.Hide();
            else _nativeTaskbar.Restore();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, PositionOnPrimaryMonitor);
        }
    }

    private void SystemEventsHook()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnPrimaryMonitor);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnPrimaryMonitor);
        // Liga/desliga o blur quando o usuário muda "Efeitos de transparência".
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(_backdrop.RefreshMaterial);
    }

    /// <summary>
    /// Ocupa a largura do monitor principal, encostado embaixo (pixels físicos). Com a barra nativa
    /// escondida usa a borda do monitor; com "reservar espaço", registra a faixa como app bar.
    /// </summary>
    private void PositionOnPrimaryMonitor()
    {
        if (_hwnd == IntPtr.Zero || _shuttingDown) return;
        IntPtr mon = User32.MonitorFromPoint(new POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTOPRIMARY);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!User32.GetMonitorInfoW(mon, ref mi)) return;
        double scale = 1.0;
        if (Shcore.GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX > 0) scale = dpiX / 96.0;

        RECT area = _settings.HideNativeTaskbar ? mi.rcMonitor : mi.rcWork;
        int bottom = area.Bottom;
        if (_settings.ReserveScreenSpace)
        {
            _appBar ??= new AppBar(_hwnd);
            if (_appBar.IsRegistered && !_settings.HideNativeTaskbar) _appBar.Remove(); // recalcula a partir da barra nativa
            if (!_settings.HideNativeTaskbar)
            {
                User32.GetMonitorInfoW(mon, ref mi);
                area = mi.rcWork;
            }
            int reserve = (int)Math.Ceiling((PanelHeight + BottomMargin + 3) * scale);
            _appBar.ReserveBottom(area, reserve);
            bottom = area.Bottom;
        }
        else
        {
            _appBar?.Remove();
        }

        int heightPx = (int)Math.Ceiling(WindowHeightDip * scale);
        _monitorPx = mi.rcMonitor;
        _baseLeftPx = area.Left;
        _baseTopPx = bottom - heightPx;
        _slideDistancePx = (int)Math.Ceiling((PanelHeight + BottomMargin + 14) * scale); // painel + sombra somem
        User32.SetWindowPos(_hwnd, IntPtr.Zero, area.Left, _baseTopPx + CurrentSlideOffsetPx(), area.Width, heightPx,
            User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        Dispatcher.BeginInvoke(DispatcherPriority.Render, LayoutItems);
    }

    /// <summary>Mensagens da app bar: app em tela cheia esconde o Dock (como no macOS).</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_appBar != null && (uint)msg == _appBar.CallbackMessage)
        {
            int code = wParam.ToInt32();
            if (code == AppBar.ABN_FULLSCREENAPP) CheckFullscreen();
            else if (code == AppBar.ABN_POSCHANGED) Dispatcher.BeginInvoke(DispatcherPriority.Background, PositionOnPrimaryMonitor);
            handled = true;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Some com o Dock quando a janela em primeiro plano cobre o monitor inteiro (vídeo em tela
    /// cheia, jogo, apresentação). Barato: GetForegroundWindow + GetWindowRect.
    /// </summary>
    private void CheckFullscreen()
    {
        if (_shuttingDown) return;
        SetFullscreenHidden(FullscreenDetector.IsForegroundFullscreen(_ownPid));
    }

    private void SetFullscreenHidden(bool hide)
    {
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        int cmd = hide ? 0 : 4; // SW_HIDE / SW_SHOWNOACTIVATE
        User32.ShowWindow(_hwnd, cmd);
        User32.ShowWindow(_backdrop.Handle, cmd);
    }

    /// <summary>
    /// Filtra eventos antes de reenumerar: só interessam janelas de nível superior novas ou que já
    /// estão no Dock. Evita trabalho a cada troca de título do navegador, relógios etc.
    /// </summary>
    private void OnWindowEvent(WindowEventKind kind, IntPtr hwnd)
    {
        if (_shuttingDown) return;
        if (DebugLog) DebugCounters.Events++;
        if (kind == WindowEventKind.Foreground) CheckFullscreen();
        if (kind == WindowEventKind.Shown && _settings.HideNativeTaskbar && User32.IsTopLevel(hwnd))
        {
            string cls = User32.GetClassName(hwnd);
            if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                _nativeTaskbar.EnsureHidden(); // o Explorer mostrou a barra (tecla Win, reinício): esconde na hora
                return;
            }
        }
        bool known = _knownWindows.Contains(hwnd);
        bool relevant = kind switch
        {
            WindowEventKind.Destroyed or WindowEventKind.Hidden or WindowEventKind.Cloaked => known,
            WindowEventKind.Shown or WindowEventKind.Uncloaked or WindowEventKind.NameChanged or WindowEventKind.Foreground
                => !known && User32.IsTopLevel(hwnd) && User32.IsWindowVisible(hwnd),
            _ => false,
        };
        if (!relevant) return;
        if (DebugLog) DebugCounters.RelevantEvents++;
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    }

    private void UpdateTrash(bool force = false)
    {
        bool full = force ? !RecycleBinService.IsEmpty() : !RecycleBinService.IsEmptyFast();
        if (!force && full == _trashFull) return;
        _trashFull = full;
        if (_byKey.TryGetValue("trash", out var trash) && trash.Image != null)
            trash.Image.Source = _icons.RecycleBin(full);
    }

    // ---------------- Fixados pelo menu Iniciar ----------------

    /// <summary>Observa a pasta de fixados da barra: o que for fixado pelo Iniciar entra no Dock.</summary>
    private void StartPinWatcher()
    {
        if (!_settings.SyncTaskbarPins) return;
        string folder = PinnedTaskbarReader.DefaultFolder;
        if (!Directory.Exists(folder)) return;
        _pinWatcher = new FileSystemWatcher(folder, "*.lnk") { NotifyFilter = NotifyFilters.FileName };
        _pinWatcher.Created += (_, e) => QueuePinChange(e.FullPath, true);
        _pinWatcher.Renamed += (_, e) => QueuePinChange(e.FullPath, true);
        _pinWatcher.Deleted += (_, e) => QueuePinChange(e.FullPath, false);
        _pinWatcher.EnableRaisingEvents = true;
    }

    private void QueuePinChange(string path, bool created)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _pinChanges.Add((path, created));
            _pinSyncDebounce.Stop();
            _pinSyncDebounce.Start();
        });
    }

    private void ApplyPinChanges()
    {
        bool changed = false;
        foreach (var (path, created) in _pinChanges)
        {
            var existing = _settings.Pinned.FirstOrDefault(p => string.Equals(p.LaunchPath, path, StringComparison.OrdinalIgnoreCase));
            if (created && existing == null && File.Exists(path))
            {
                var app = PinnedTaskbarReader.ReadOne(path);
                if (app != null && !_settings.Pinned.Any(p => p.Identity.Matches(app.Identity)))
                {
                    _settings.Pinned.Add(app);
                    changed = true;
                    Log.Write("Fixado pelo Windows, adicionado ao Dock: " + app.Name);
                }
            }
            else if (!created && existing != null && !File.Exists(path))
            {
                _settings.Pinned.Remove(existing);
                changed = true;
            }
        }
        _pinChanges.Clear();
        if (!changed) return;
        SaveSettings();
        Refresh();
    }

    // ---------------- Fixar / desafixar ----------------

    internal bool IsPinned(AppEntry app) => _settings.Pinned.Any(p =>
        string.Equals(p.LaunchPath, app.LaunchPath, StringComparison.OrdinalIgnoreCase) || p.Identity.Matches(app.ToPinned().Identity));

    internal void SetPinned(AppEntry app, bool pin)
    {
        if (pin && !IsPinned(app)) _settings.Pinned.Add(app.ToPinned());
        else if (!pin)
        {
            var id = app.ToPinned().Identity;
            _settings.Pinned.RemoveAll(p => string.Equals(p.LaunchPath, app.LaunchPath, StringComparison.OrdinalIgnoreCase) || p.Identity.Matches(id));
        }
        SaveSettings();
        Refresh();
    }

    private void ToggleLaunchpad()
    {
        _launchpad ??= new LaunchpadWindow(_icons, IsPinned, SetPinned, !_theme.IsLight);
        if (_launchpad.IsOpen) _launchpad.HideAnimated();
        else _launchpad.Open();
    }

    // ---------------- Atualização ----------------

    /// <summary>Reenumera janelas e reconstrói a lista de itens, reaproveitando os visuais existentes.</summary>
    private void Refresh()
    {
        if (_shuttingDown) return;
        if (_dragging || _items.Any(i => i.Removing))
        {
            _pendingRefresh = true;
            return;
        }
        _pendingRefresh = false;
        if (DebugLog) DebugCounters.Refreshes++;

        List<AppGroup> groups;
        var swEnum = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            groups = _windowService.GetGroups(_ownPid);
            _dbgEnumMs = swEnum.ElapsedMilliseconds;
        }
        catch (Exception ex)
        {
            Log.Write("Falha ao enumerar janelas: " + ex.Message);
            return;
        }

        var groupByKey = new Dictionary<string, AppGroup>();
        foreach (var g in groups) groupByKey.TryAdd(g.Key, g);
        _knownWindows = new HashSet<IntPtr>(groups.SelectMany(g => g.Windows).Select(w => w.Handle));

        _runningOrder = DockOrdering.StableOrder(_runningOrder, groupByKey.Keys);
        var running = _runningOrder
            .Select(k => new KeyValuePair<string, AppIdentity>(k, groupByKey[k].Identity))
            .ToList();
        var slots = DockOrdering.Build(_settings.Pinned.Select(p => p.Identity).ToList(), running, _settings.ShowLaunchpad);

        var newItems = new List<DockItem>(slots.Count);
        int sep = 0;
        foreach (var slot in slots)
        {
            string key = slot.Kind switch
            {
                DockItemKind.Pinned => "pin:" + _settings.Pinned[slot.PinnedIndex].Id,
                DockItemKind.Running => "run:" + slot.GroupKeys[0],
                DockItemKind.Separator => "sep:" + sep++,
                DockItemKind.Launchpad => "launchpad",
                _ => "trash",
            };

            if (!_byKey.TryGetValue(key, out var item))
            {
                item = CreateItem(key, slot.Kind);
                _byKey[key] = item;
            }

            item.Pinned = slot.Kind == DockItemKind.Pinned ? _settings.Pinned[slot.PinnedIndex] : null;
            item.Groups = slot.GroupKeys.Where(groupByKey.ContainsKey).Select(k => groupByKey[k]).ToList();

            if (item.Image != null && item.Image.Source == null) item.Image.Source = IconFor(item);
            if (item.Dot != null) item.Dot.Visibility = item.IsRunning ? Visibility.Visible : Visibility.Collapsed;
            if (item.BounceStart != null && item.IsRunning) item.BounceStopRequested = true;

            newItems.Add(item);
        }

        var keep = new HashSet<string>(newItems.Select(i => i.Key));
        foreach (var gone in _byKey.Values.Where(i => !keep.Contains(i.Key)).ToList())
        {
            RemoveVisuals(gone);
            _byKey.Remove(gone.Key);
        }

        _items = newItems;
        var swLayout = System.Diagnostics.Stopwatch.StartNew();
        LayoutItems();
        _dbgLayoutMs = swLayout.ElapsedMilliseconds;
    }

    private long _dbgEnumMs, _dbgLayoutMs;

    private ImageSource IconFor(DockItem item) => item.Kind switch
    {
        DockItemKind.Trash => _icons.RecycleBin(_trashFull),
        DockItemKind.Launchpad => _icons.Launchpad(),
        DockItemKind.Pinned when item.Pinned != null => _icons.ForPinned(item.Pinned),
        _ when item.PrimaryGroup != null => _icons.ForGroup(item.PrimaryGroup),
        _ => _icons.RecycleBin(false),
    };

    private DockItem CreateItem(string key, DockItemKind kind)
    {
        var item = new DockItem(key, kind);
        if (kind == DockItemKind.Separator)
        {
            item.Line = new Rectangle { Width = 1, Fill = _theme.Separator, IsHitTestVisible = false };
            ItemsLayer.Children.Add(item.Line);
            return item;
        }

        item.PoofScale = new ScaleTransform(1, 1);
        item.Image = new Image
        {
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = item.PoofScale,
        };
        RenderOptions.SetBitmapScalingMode(item.Image, BitmapScalingMode.HighQuality);
        item.Dot = new Ellipse
        {
            Width = 4,
            Height = 4,
            Fill = _theme.Dot,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        ItemsLayer.Children.Add(item.Dot);
        ItemsLayer.Children.Add(item.Image);
        return item;
    }

    private void RemoveVisuals(DockItem item)
    {
        if (item.Image != null) ItemsLayer.Children.Remove(item.Image);
        if (item.Dot != null) ItemsLayer.Children.Remove(item.Dot);
        if (item.Line != null) ItemsLayer.Children.Remove(item.Line);
    }

    private void SaveSettings()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Falha ao salvar configurações: " + ex.Message);
        }
    }
}

internal static class Shcore
{
    [System.Runtime.InteropServices.DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
