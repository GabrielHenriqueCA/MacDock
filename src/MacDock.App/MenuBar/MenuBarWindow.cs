using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MacDock.App.Dock;
using MacDock.Core.MenuBar;
using MacDock.Core.Native;
using MacDock.Core.Windows;

namespace MacDock.App.MenuBar;

/// <summary>
/// Barra de menu estilo macOS no topo do monitor principal: logo (menu do sistema), app da frente
/// (Nova Janela, Ocultar, Encerrar) e, à direita, rede, volume, bateria e relógio.
/// Mesma estrutura do Dock: <see cref="BackdropWindow"/> dá o vidro (com o mesmo fallback sem
/// transparência) e esta janela WPF transparente, dona dos cliques, fica por cima.
/// Tudo por evento: nenhum timer roda além do relógio (um por minuto, na virada).
/// </summary>
internal sealed partial class MenuBarWindow : Window
{
    private const string GlyphFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private readonly bool _reserveAppBar;
    private readonly bool _dark;
    private readonly BackdropWindow _backdrop;
    private readonly WindowEventWatcher _watcher = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Brush _text;
    private readonly Brush _hover;

    private MenuBarAppBar? _appBar;
    private IntPtr _hwnd;
    private bool _fullscreenHidden;
    private bool _closed;
    private Border? _menuOwner;

    // Elementos
    private readonly DockPanel _rootPanel = new() { LastChildFill = true };
    private readonly StackPanel _left = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Border _logoItem;
    private readonly Border _appItem;
    private readonly TextBlock _appText;
    private readonly Border _netItem;
    private readonly TextBlock _netGlyph;
    private readonly Border _volItem;
    private readonly TextBlock _volGlyph;
    private readonly Border _batItem;
    private readonly TextBlock _batGlyph;
    private readonly TextBlock _batText;
    private readonly Border _clockItem;
    private readonly TextBlock _clockText;

    public MenuBarWindow(bool reserveAppBar)
    {
        _reserveAppBar = reserveAppBar;
        _dark = !DockTheme.SystemIsLight();
        _backdrop = new BackdropWindow(_dark);
        _text = Freeze(_dark ? "#F2FFFFFF" : "#E6000000");
        _hover = Freeze(_dark ? "#2EFFFFFF" : "#1F000000");

        Title = "MacDock (barra de menu)";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Freeze("#01000000"); // alfa > 0: a faixa inteira recebe o mouse
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        Foreground = _text;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        // Esquerda: logo e app da frente
        var logo = new Image { Source = AppIcon.Frame(32), Width = 16, Height = 16 };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        _logoItem = MakeItem(logo, OpenLogoMenu, "MacDock", padX: 10);
        _logoItem.Margin = new Thickness(6, 3, 2, 3);
        _appText = new TextBlock { FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        _appItem = MakeItem(_appText, OpenAppMenu, null, padX: 8);
        _left.Children.Add(_logoItem);
        _left.Children.Add(_appItem);

        // Direita: rede, volume, bateria, relógio
        _netGlyph = Glyph();
        _netItem = MakeItem(_netGlyph, _ => OpenQuickSettings(), null, padX: 8);
        _volGlyph = Glyph();
        _volItem = MakeItem(_volGlyph, _ => OpenQuickSettings(), null, padX: 8);
        _batGlyph = Glyph();
        _batText = new TextBlock { FontSize = 12, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        var bat = new StackPanel { Orientation = Orientation.Horizontal };
        bat.Children.Add(_batText);
        bat.Children.Add(_batGlyph);
        _batItem = MakeItem(bat, _ => OpenQuickSettings(), null, padX: 8);
        _clockText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        _clockItem = MakeItem(_clockText, _ => OpenNotificationCenter(), null, padX: 9);
        _clockItem.Margin = new Thickness(1, 3, 8, 3);

        DockPanel.SetDock(_right, System.Windows.Controls.Dock.Right);
        _rootPanel.Children.Add(_right);
        _rootPanel.Children.Add(_left);
        Content = _rootPanel;
        SizeChanged += (_, _) => FitAppName();
    }

    /// <summary>Faixa reservada como app bar (false no modo de teste).</summary>
    public bool ReservesAppBar => _appBar?.IsRegistered == true;

    public void Start()
    {
        IntPtr backdropHwnd = _backdrop.EnsureHandle();
        _hwnd = new WindowInteropHelper(this) { Owner = backdropHwnd }.EnsureHandle();
        User32.AddExStyle(_hwnd, User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        StartStatus(); // preenche os itens antes do primeiro quadro (sem piscar vazio)
        UpdateActiveApp();

        Position();
        _backdrop.Show();
        Show();
        Position();

        _watcher.WindowEvent += OnWindowEvent;
        _watcher.Start();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Position);
        CheckFullscreen();
        Log.Write($"Barra de menu: fundo {_backdrop.BackdropMode}; material: {_backdrop.BackdropMaterial}; app bar={ReservesAppBar}");
    }

    /// <summary>Fecha a barra e libera a faixa reservada (ao desligar o toggle e ao sair).</summary>
    public void Shutdown()
    {
        if (_closed) return;
        _closed = true;
        ReleaseAppBar();
        _watcher.Dispose();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        StopStatus();
        Close();
        _backdrop.Close();
    }

    /// <summary>Libera só a app bar. Seguro em qualquer thread (usado também em erro fatal).</summary>
    public void ReleaseAppBar()
    {
        try
        {
            _appBar?.Remove();
        }
        catch (Exception ex)
        {
            Log.Write("Barra de menu: falha ao liberar a faixa do topo: " + ex.Message);
        }
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Position);

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(_backdrop.RefreshMaterial);

    /// <summary>Faixa no topo do monitor principal (pixels físicos), reservada como app bar se pedido.</summary>
    private void Position()
    {
        if (_hwnd == IntPtr.Zero || _closed) return;
        IntPtr mon = MenuBarNative.PrimaryMonitor();
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!User32.GetMonitorInfoW(mon, ref mi)) return;
        double scale = MenuBarNative.ScaleFor(mon);

        RECT bar = MenuBarLayout.BarBounds(mi.rcMonitor, scale);
        if (_reserveAppBar)
        {
            _appBar ??= new MenuBarAppBar(_hwnd);
            bar = _appBar.ReserveTop(mi.rcMonitor, bar.Height);
        }

        _backdrop.SetBounds(bar.Left, bar.Top, bar.Width, bar.Height, 0);
        User32.SetWindowPos(_hwnd, IntPtr.Zero, bar.Left, bar.Top, bar.Width, bar.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_appBar != null && (uint)msg == _appBar.CallbackMessage)
        {
            int code = wParam.ToInt32();
            if (code == MenuBarAppBar.ABN_FULLSCREENAPP) CheckFullscreen();
            else if (code == MenuBarAppBar.ABN_POSCHANGED) Dispatcher.BeginInvoke(DispatcherPriority.Background, Position);
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ---------------- Eventos de janelas (app ativo e tela cheia) ----------------

    private bool _activePending;

    private void OnWindowEvent(WindowEventKind kind, IntPtr hwnd)
    {
        if (_closed) return;
        switch (kind)
        {
            case WindowEventKind.Foreground:
                CheckFullscreen();
                if (!_activePending)
                {
                    // Alt+Tab gera vários eventos seguidos: resolve só o último.
                    _activePending = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        _activePending = false;
                        UpdateActiveApp();
                    });
                }
                break;
            case WindowEventKind.LocationChanged:
                if (hwnd == User32.GetForegroundWindow()) CheckFullscreen();
                break;
            case WindowEventKind.Destroyed or WindowEventKind.Hidden or WindowEventKind.MinimizeStart:
                if (_fullscreenHidden) CheckFullscreen();
                break;
        }
    }

    private void CheckFullscreen()
    {
        if (_closed) return;
        bool hide = FullscreenDetector.IsForegroundFullscreen(_ownPid);
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        int cmd = hide ? 0 : 4; // SW_HIDE / SW_SHOWNOACTIVATE
        if (hide) CloseOpenMenu();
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

    // ---------------- Itens ----------------

    private Border MakeItem(UIElement content, Action<Border> onClick, string? tooltip, double padX)
    {
        var b = new Border
        {
            Child = content,
            Padding = new Thickness(padX, 0, padX, 0),
            Margin = new Thickness(1, 3, 1, 3),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        if (tooltip != null) b.ToolTip = tooltip;
        ToolTipService.SetInitialShowDelay(b, 700);
        ToolTipService.SetPlacement(b, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        b.MouseEnter += (_, _) => b.Background = _hover;
        b.MouseLeave += (_, _) =>
        {
            if (_menuOwner != b) b.Background = Brushes.Transparent;
        };
        b.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            onClick(b);
        };
        return b;
    }

    private TextBlock Glyph() => new()
    {
        FontFamily = new FontFamily(GlyphFont),
        FontSize = 15,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void FitAppName()
    {
        _right.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _appText.MaxWidth = MenuBarLayout.AppNameMaxWidth(ActualWidth, _right.DesiredSize.Width);
    }

    private static SolidColorBrush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
