using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MacDock.Core.Dock;
using MacDock.Core.Native;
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
    private readonly IconCache _icons = new();
    private readonly DockTheme _theme;
    private readonly BackdropWindow _backdrop;
    private readonly DispatcherTimer _refreshDebounce;
    private readonly DispatcherTimer _pollTimer;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private readonly Dictionary<string, DockItem> _byKey = new();
    private List<DockItem> _items = new();
    private List<string> _runningOrder = new();
    private IntPtr _hwnd;
    private bool _trashFull;
    private bool _pendingRefresh;
    private bool _shuttingDown;

    internal DockWindow(DockSettings settings, SettingsStore store)
    {
        InitializeComponent();
        _settings = settings;
        _store = store;
        _theme = DockTheme.Current();
        _backdrop = new BackdropWindow(!_theme.IsLight);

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

        _pollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _pollTimer.Tick += (_, _) =>
        {
            UpdateTrash();
            Refresh(); // rede de segurança caso algum evento se perca
        };
    }

    // ---- Medidas (DIPs) ----
    private double IconSizeDip => _settings.IconSize;
    private double MaxScale => _settings.Magnification ? _settings.MaxScale : 1.0;
    private double Gap => Math.Round(IconSizeDip * 0.10);
    private double SeparatorWidth => Math.Round(IconSizeDip * 0.30);
    private double PadX => Math.Round(IconSizeDip * 0.14);
    private double PadTop => Math.Round(IconSizeDip * 0.12);
    private double PadBottom => Math.Round(IconSizeDip * 0.22);
    private double PanelHeight => IconSizeDip + PadTop + PadBottom;
    private double CornerRadiusDip => Math.Round(IconSizeDip * 0.375); // 18px com ícone de 48
    private const double BottomMargin = 6;
    private const double LabelRoom = 44;
    private double WindowHeightDip => Math.Ceiling(IconSizeDip * Math.Max(_settings.MaxScale, 1.0) + PadBottom + BottomMargin + LabelRoom + 12);

    public void Start()
    {
        IntPtr backdropHwnd = _backdrop.EnsureHandle();
        _hwnd = new WindowInteropHelper(this) { Owner = backdropHwnd }.EnsureHandle();
        User32.AddExStyle(_hwnd, User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE);

        PositionOnPrimaryMonitor();
        _backdrop.Show();
        Show();
        PositionOnPrimaryMonitor();

        UpdateTrash(force: true);
        Refresh();

        _watcher.WindowEvent += OnWindowEvent;
        _watcher.Start();
        _pollTimer.Start();

        SystemEventsHook();
        Log.Write($"Fundo do Dock: {_backdrop.BackdropMode}; material: {_backdrop.BackdropMaterial}");
    }

    public void Shutdown()
    {
        _shuttingDown = true;
        _pollTimer.Stop();
        _refreshDebounce.Stop();
        _watcher.Dispose();
        StopAnimating();
        Close();
        _backdrop.Close();
    }

    private void SystemEventsHook()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnPrimaryMonitor);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PositionOnPrimaryMonitor);
        // Liga/desliga o blur quando o usuário muda "Efeitos de transparência".
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(_backdrop.RefreshMaterial);
    }

    /// <summary>Ocupa a largura da área de trabalho do monitor principal, encostado embaixo (pixels físicos).</summary>
    private void PositionOnPrimaryMonitor()
    {
        if (_hwnd == IntPtr.Zero || _shuttingDown) return;
        IntPtr mon = User32.MonitorFromPoint(new POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTOPRIMARY);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!User32.GetMonitorInfoW(mon, ref mi)) return;
        double scale = 1.0;
        if (Shcore.GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 && dpiX > 0) scale = dpiX / 96.0;

        RECT work = mi.rcWork;
        int heightPx = (int)Math.Ceiling(WindowHeightDip * scale);
        User32.SetWindowPos(_hwnd, IntPtr.Zero, work.Left, work.Bottom - heightPx, work.Width, heightPx,
            User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        Dispatcher.BeginInvoke(DispatcherPriority.Render, LayoutItems);
    }

    private void OnWindowEvent(WindowEventKind kind, IntPtr hwnd)
    {
        if (_shuttingDown) return;
        // Debounce: vários eventos seguidos geram uma só reenumeração.
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    }

    private void UpdateTrash(bool force = false)
    {
        bool full = !RecycleBinService.IsEmpty();
        if (!force && full == _trashFull) return;
        _trashFull = full;
        if (_byKey.TryGetValue("trash", out var trash) && trash.Image != null)
            trash.Image.Source = _icons.RecycleBin(full);
    }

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

        List<AppGroup> groups;
        try
        {
            groups = _windowService.GetGroups(_ownPid);
        }
        catch (Exception ex)
        {
            Log.Write("Falha ao enumerar janelas: " + ex.Message);
            return;
        }

        var groupByKey = new Dictionary<string, AppGroup>();
        foreach (var g in groups) groupByKey.TryAdd(g.Key, g);

        _runningOrder = DockOrdering.StableOrder(_runningOrder, groupByKey.Keys);
        var running = _runningOrder
            .Select(k => new KeyValuePair<string, AppIdentity>(k, groupByKey[k].Identity))
            .ToList();
        var slots = DockOrdering.Build(_settings.Pinned.Select(p => p.Identity).ToList(), running);

        var newItems = new List<DockItem>(slots.Count);
        int sep = 0;
        foreach (var slot in slots)
        {
            string key = slot.Kind switch
            {
                DockItemKind.Pinned => "pin:" + _settings.Pinned[slot.PinnedIndex].Id,
                DockItemKind.Running => "run:" + slot.GroupKeys[0],
                DockItemKind.Separator => "sep:" + sep++,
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
        LayoutItems();
    }

    private ImageSource IconFor(DockItem item) => item.Kind switch
    {
        DockItemKind.Trash => _icons.RecycleBin(_trashFull),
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
