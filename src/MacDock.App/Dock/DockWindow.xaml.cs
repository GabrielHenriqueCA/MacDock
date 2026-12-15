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
/// fica na base da tela atual do Dock (ver DockWindow.Screens.cs). O fundo com blur é a <see cref="BackdropWindow"/>.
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
        MaxFps = settings.MaxFps;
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
            if (_settings.HideNativeTaskbar && !BenchMode) _nativeTaskbar.EnsureHidden();
            long tTray = sw.ElapsedMilliseconds;
            Refresh(); // rede de segurança caso algum evento se perca
            if (DebugLog) Log.Write($"[debug] poll: lixeira={tTrash}ms barra={tTray - tTrash}ms refresh={sw.ElapsedMilliseconds - tTray}ms (enum={_dbgEnumMs}ms layout={_dbgLayoutMs}ms)");
        };

        // Rede de segurança dos eventos: 500 ms com o Dock visível, 150 ms escondido (volta rápido).
        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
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
    private double IconBoxDip => IconSizeDip * Math.Max(1.0, Math.Max(_settings.MaxScale, 1.15)); // 1,15 = ícone arrastado
    private double CornerRadiusDip => Math.Round(IconSizeDip * 0.40);
    private const double BottomMargin = 5;
    private const double LabelRoom = 44;
    private double WindowHeightDip => Math.Ceiling(IconSizeDip * Math.Max(_settings.MaxScale, 1.0) + PadBottom + BottomMargin + LabelRoom + 12);

    /// <summary>Maior escala entre as telas: o Dock pode ir para qualquer uma, os ícones servem em todas.</summary>
    private static double SystemDpiScale()
    {
        double max = 1.0;
        foreach (var s in MonitorLayout.Enumerate()) max = Math.Max(max, s.Scale);
        return max;
    }

    public void Start()
    {
        IntPtr backdropHwnd = _backdrop.EnsureHandle();
        _hwnd = new WindowInteropHelper(this) { Owner = backdropHwnd }.EnsureHandle();
        User32.AddExStyle(_hwnd, User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        // Se uma execução anterior travou com a barra escondida, devolve antes de decidir de novo.
        // Com a opção ligada, não devolve a barra antes de esconder de novo (evita ela piscar no login);
        // Hide() reaproveita o estado original já salvo. Com a opção desligada, devolve o que ficou.
        if (!BenchMode && !_settings.HideNativeTaskbar) _nativeTaskbar.RecoverIfNeeded();
        if (_settings.HideNativeTaskbar && !BenchMode)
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

        InitGenie(); // devolve a animação do Windows se o app caiu no meio de um gênio
        InitDrop();  // fixar arrastando
        InitScreens();
        PositionOnDockScreen();
        _backdrop.Show();
        Show();
        PositionOnDockScreen();

        UpdateTrash(force: true);
        Refresh();
        _iconsReady = true;

        _watcher.WindowEvent += OnWindowEvent;
        _watcher.Start();
        StartBadges(); // DockWindow.Badges.cs, respeita ShowBadges
        _pollTimer.Start();
        if (!BenchMode)
        {
            _fullscreenTimer.Start();
            StartAutoHide();
            UpdateScreenPolling(); // só liga timer com 2 ou mais telas
            StartPinWatcher();
            StartTaskbandWatcher(); // fixados da Store e ordem real (registro), respeita SyncTaskbarPins
            // Launchpad pronto antes do primeiro clique: lista e ícones carregam em segundo plano.
            if (_settings.ShowLaunchpad)
            {
                var pre = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(1.5) };
                pre.Tick += (_, _) =>
                {
                    pre.Stop();
                    if (_shuttingDown) return;
                    _launchpad ??= new LaunchpadWindow(_icons, IsPinned, SetPinned, !_theme.IsLight);
                    _launchpad.Preload();
                };
                pre.Start();
            }
        }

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

    /// <param name="restoreTaskbar">
    /// false ao desligar/reiniciar o Windows: a barra nativa fica em "ocultar automaticamente" para o
    /// próximo login já começar sem ela (o MacDock abre sozinho pelo Executar ao iniciar). Sair pela
    /// bandeja devolve a barra normalmente.
    /// </param>
    public void Shutdown(bool restoreTaskbar = true)
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        _pollTimer.Stop();
        _fullscreenTimer.Stop();
        StopAutoHide();
        StopScreenPolling();
        _refreshDebounce.Stop();
        _watcher.Dispose();
        _pinWatcher?.Dispose();
        StopTaskbandWatcher();
        StopBadges();
        StopAnimating();
        ShutdownGenie(); // devolve a animação de minimizar do Windows
        _appBar?.Remove();
        if (!BenchMode && restoreTaskbar) RestoreNativeTaskbar();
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
            Dispatcher.BeginInvoke(DispatcherPriority.Background, PositionOnDockScreen);
        }
    }

    private void SystemEventsHook()
    {
        // Monitor ligado/desligado, arranjo ou escala (WM_DISPLAYCHANGE): relê as telas; se a do Dock
        // sumiu, volta para o principal.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(OnDisplaySettingsChanged);
        // Troca de DPI (ex.: Dock foi para uma tela de 150%): o WPF reescala e o Dock é reposicionado
        // em pixels físicos da tela nova, sem esticar.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnDockScreen);
        // Liga/desliga o blur quando o usuário muda "Efeitos de transparência".
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(_backdrop.RefreshMaterial);
    }

    /// <summary>
    /// Encosta o Dock embaixo da tela atual dele (<see cref="CurrentMonitor"/>), em pixels físicos e
    /// com o DPI dessa tela. Com a barra nativa escondida usa a borda do monitor; com "reservar espaço",
    /// registra a faixa como app bar nessa tela (e libera a anterior).
    /// </summary>
    private void PositionOnDockScreen()
    {
        if (_hwnd == IntPtr.Zero || _shuttingDown) return;
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        IntPtr mon = DockMonitorHandle(ref mi);
        if (mi.rcMonitor.Width <= 0) return;
        _dockMonitor = mon;
        double scale = 1.0;
        if (Shcore.GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX > 0) scale = dpiX / 96.0;

        RECT area = _settings.HideNativeTaskbar ? mi.rcMonitor : mi.rcWork;
        int bottom = area.Bottom;
        if (BenchMode)
        {
            bottom -= (int)(260 * scale); // Dock de teste acima do Dock de verdade
        }
        else if (_settings.ReserveScreenSpace)
        {
            _appBar ??= new AppBar(_hwnd);
            // Tela nova: libera a faixa da anterior antes de reservar nesta.
            if (_appBar.IsRegistered && (_appBarMonitor != mon || !_settings.HideNativeTaskbar)) _appBar.Remove(); // recalcula a partir da barra nativa
            _appBarMonitor = mon;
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
        // Janela só do tamanho do Dock (não a largura da tela): a cópia da janela transparente a cada
        // quadro custa proporcional à área, então isso corta a maior parte da CPU da ampliação.
        int widthPx = _windowWidthDip > 0 ? Math.Min(area.Width, (int)Math.Ceiling(_windowWidthDip * scale)) : area.Width;
        _layoutWidthDip = widthPx / scale;
        _monitorPx = mi.rcMonitor;
        _baseLeftPx = area.Left + (area.Width - widthPx) / 2;
        _baseTopPx = bottom - heightPx;
        _slideDistancePx = (int)Math.Ceiling((PanelHeight + BottomMargin + 14) * scale); // painel + sombra somem
        User32.SetWindowPos(_hwnd, IntPtr.Zero, _baseLeftPx, _baseTopPx + CurrentSlideOffsetPx(), widthPx, heightPx,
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
            else if (code == AppBar.ABN_POSCHANGED) Dispatcher.BeginInvoke(DispatcherPriority.Background, PositionOnDockScreen);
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
        SetFullscreenHidden(FullscreenDetector.IsForegroundFullscreen(_ownPid, _dockMonitor));
    }

    private void SetFullscreenHidden(bool hide)
    {
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        _fullscreenTimer.Interval = TimeSpan.FromMilliseconds(hide ? 150 : 500);
        int cmd = hide ? 0 : 4; // SW_HIDE / SW_SHOWNOACTIVATE
        User32.ShowWindow(_backdrop.Handle, cmd);
        User32.ShowWindow(_hwnd, cmd);
        if (!hide)
        {
            // Volta por cima de tudo (o app em tela cheia pode ter ficado acima na ordem Z).
            const uint SWP_NOMOVE_NOSIZE = 0x0001 | 0x0002;
            User32.SetWindowPos(_backdrop.Handle, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE_NOSIZE | User32.SWP_NOACTIVATE);
            User32.SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE_NOSIZE | User32.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// Filtra eventos antes de reenumerar: só interessam janelas de nível superior novas ou que já
    /// estão no Dock. Evita trabalho a cada troca de título do navegador, relógios etc.
    /// </summary>
    private void OnWindowEvent(WindowEventKind kind, IntPtr hwnd)
    {
        if (_shuttingDown) return;
        if (DebugLog) DebugCounters.Events++;
        if (kind == WindowEventKind.LocationChanged)
        {
            // Entrar/sair da tela cheia muda o tamanho da janela da frente: reage na hora.
            if (hwnd == User32.GetForegroundWindow()) CheckFullscreen();
            return;
        }
        if (kind == WindowEventKind.Foreground) CheckFullscreen();
        if (kind == WindowEventKind.Shown && _settings.HideNativeTaskbar && !BenchMode && User32.IsTopLevel(hwnd))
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
        else _launchpad.Open(CurrentMonitor);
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

            if (item.Image != null && item.Image.Source == null) item.Image.Source = IconFor(item, sync: !_iconsReady);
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
        SyncBadges(groups);
        UpdateWindowWidth();
        var swLayout = System.Diagnostics.Stopwatch.StartNew();
        LayoutItems();
        _dbgLayoutMs = swLayout.ElapsedMilliseconds;
    }

    private long _dbgEnumMs, _dbgLayoutMs;
    private double _windowWidthDip;   // largura pedida (DIPs); 0 = largura do monitor
    private double _layoutWidthDip;   // largura real aplicada, usada pelo layout no mesmo quadro

    /// <summary>
    /// Largura que cabe o Dock totalmente ampliado e o balão do primeiro/último ícone. Só muda quando
    /// entram ou saem itens; arredondada em 32 DIPs para não redimensionar à toa.
    /// </summary>
    private double DesiredWindowWidthDip()
    {
        int icons = _items.Count(i => !i.IsSeparator), seps = _items.Count(i => i.IsSeparator);
        double nominal = icons * IconSizeDip + seps * SeparatorWidth + Gap * Math.Max(0, _items.Count - 1) + PadX * 2;
        double magnify = (Math.Max(1, _settings.MaxScale) - 1) * IconSizeDip * 3.5; // curva de raio 3 ícones
        double balloon = 230; // metade do balão de nomes longos dos dois lados
        return Math.Ceiling((nominal + magnify + balloon) / 32) * 32;
    }

    private void UpdateWindowWidth()
    {
        double w = DesiredWindowWidthDip();
        if (Math.Abs(w - _windowWidthDip) < 1) return;
        _windowWidthDip = w;
        PositionOnDockScreen();
    }

    private bool _iconsReady; // depois da 1ª montagem, ícones novos vêm em segundo plano

    /// <summary>
    /// Na abertura extrai tudo de uma vez (Dock aparece completo). Depois, app novo não trava a
    /// animação: o ícone é extraído em outra thread e entra quando fica pronto.
    /// </summary>
    private ImageSource? IconFor(DockItem item, bool sync)
    {
        void Ready(ImageSource img)
        {
            if (item.Image != null && item.Image.Source == null && _byKey.TryGetValue(item.Key, out var cur) && cur == item)
                item.Image.Source = img;
        }

        return item.Kind switch
        {
            DockItemKind.Trash => _icons.RecycleBin(_trashFull),
            DockItemKind.Launchpad => _icons.Launchpad(),
            DockItemKind.Pinned when item.Pinned != null => sync ? _icons.ForPinned(item.Pinned) : _icons.ForPinnedAsync(item.Pinned, Ready),
            _ when item.PrimaryGroup != null => sync ? _icons.ForGroup(item.PrimaryGroup) : _icons.ForGroupAsync(item.PrimaryGroup, Ready),
            _ => _icons.RecycleBin(false),
        };
    }

    private DockItem CreateItem(string key, DockItemKind kind)
    {
        var item = new DockItem(key, kind);
        if (kind == DockItemKind.Separator)
        {
            item.Line = new Rectangle { Width = 1, Fill = _theme.Separator, IsHitTestVisible = false };
            ItemsLayer.Children.Add(item.Line);
            return item;
        }

        // Tamanho fixo (o máximo da ampliação) em (0,0); posição e escala só pelo transform, então
        // animar não dispara medida/arranjo do WPF a cada quadro.
        item.Placement = new MatrixTransform(Matrix.Identity);
        item.Image = new Image
        {
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false,
            Width = IconBoxDip,
            Height = IconBoxDip,
            RenderTransformOrigin = new Point(0, 0),
            RenderTransform = item.Placement,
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
        RemoveBadgeVisual(item);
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
