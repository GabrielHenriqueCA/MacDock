using System.Windows.Threading;
using MacDock.Core.Native;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Várias telas, estilo macOS: um Dock só, que começa no principal e passa para a tela onde o mouse
/// fica empurrando a borda de baixo (~300 ms), com uma descida e subida curtas. A decisão é do
/// <see cref="DockScreenSelector"/> (Core, testado); aqui ficam o cursor, o timer e a animação.
/// </summary>
/// <remarks>
/// Desempenho: com 1 tela não há timer nenhum. Com 2 ou mais, um DispatcherTimer de 80 ms faz só
/// GetCursorPos e comparações (sem alocar). O arranjo é relido só em DisplaySettingsChanged.
/// </remarks>
public partial class DockWindow
{
    private const int ScreenPollMs = 80;

    private readonly DockScreenSelector _screenSelector = new();
    private DispatcherTimer? _screenTimer;
    private IntPtr _dockMonitor;     // HMONITOR usado no último posicionamento (tela cheia compara com ele)
    private IntPtr _appBarMonitor;   // monitor onde a faixa da app bar está reservada
    private int _screenMove;         // 0 = parado, 1 = descendo na tela antiga, 2 = subindo na nova

    /// <summary>Tela atual do Dock (pixels físicos). Para badges, efeito gênio e outras janelas.</summary>
    public ScreenInfo? CurrentMonitor => _screenSelector.Current;

    /// <summary>O Dock mudou de tela (mouse em outra tela, tela desconectada, arranjo ou DPI mudou).</summary>
    public event EventHandler<ScreenInfo>? ScreenChanged;

    /// <summary>Toggle da bandeja "Dock segue o mouse entre telas". Desligar devolve o Dock ao principal.</summary>
    public bool FollowMouseAcrossScreens
    {
        get => _settings.FollowMouseAcrossScreens;
        set
        {
            _settings.FollowMouseAcrossScreens = value;
            SaveSettings();
            UpdateScreenPolling();
            if (!value && _screenSelector.MoveToPrimary()) BeginScreenMove();
        }
    }

    /// <summary>Primeira leitura das telas, antes do primeiro posicionamento.</summary>
    private void InitScreens()
    {
        _screenSelector.UpdateScreens(MonitorLayout.Enumerate());
        LogScreens("telas");
    }

    private void LogScreens(string what)
    {
        var list = _screenSelector.Screens;
        Log.Write($"[telas] {what}: {list.Count} tela(s); Dock em {_screenSelector.Current?.DeviceName ?? "nenhuma"}");
        if (list.Count > 1 || DebugLog)
        {
            foreach (var s in list) Log.Write("[telas]   " + s);
        }
    }

    /// <summary>Monitor ligado/desligado, resolução, arranjo ou escala mudaram (WM_DISPLAYCHANGE).</summary>
    private void OnDisplaySettingsChanged()
    {
        if (_shuttingDown) return;
        bool changed = _screenSelector.UpdateScreens(MonitorLayout.Enumerate());
        if (changed) LogScreens("mudança de telas");
        UpdateScreenPolling();
        PositionOnDockScreen();
        if (changed)
        {
            CheckFullscreen();
            RaiseScreenChanged();
        }
    }

    /// <summary>Timer do cursor só com 2+ telas e a opção ligada (com 1 tela o ocioso não muda).</summary>
    private void UpdateScreenPolling()
    {
        bool need = !_shuttingDown && !BenchMode && _hwnd != IntPtr.Zero
            && _settings.FollowMouseAcrossScreens && _screenSelector.NeedsPolling;
        if (need)
        {
            if (_screenTimer == null)
            {
                _screenTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ScreenPollMs) };
                _screenTimer.Tick += ScreenTick;
            }
            if (!_screenTimer.IsEnabled) _screenTimer.Start();
        }
        else
        {
            _screenTimer?.Stop();
        }
    }

    private void StopScreenPolling() => _screenTimer?.Stop();

    /// <summary>GetCursorPos + comparações; sem LINQ nem alocação.</summary>
    private void ScreenTick(object? sender, EventArgs e)
    {
        if (_shuttingDown || !User32.GetCursorPos(out POINT p)) return;
        // Ocupado (arrastando, menu, seletor, Launchpad aberto, troca em andamento): não conta tempo.
        bool idle = _screenMove == 0 && !_hovering && !_dragging && !_menuOpen && _pressItem == null && _picker == null
            && (_launchpad == null || !_launchpad.IsOpen);
        if (_screenSelector.Tick(p.X, p.Y, Environment.TickCount64, idle)) BeginScreenMove();
    }

    /// <summary>Desce na tela antiga e, ao terminar, reaparece subindo na nova.</summary>
    private void BeginScreenMove()
    {
        if (_hwnd == IntPtr.Zero || _shuttingDown) return;
        ClosePicker();
        if (BenchMode || _fullscreenHidden || _slide >= 0.999)
        {
            ApplyScreenMove();
            return;
        }
        _screenMove = 1;
        SetSlideTarget(1);
    }

    /// <summary>Chamado pelo SlideStep quando a animação de descer/subir termina.</summary>
    private void OnSlideFinished()
    {
        if (_screenMove == 1) ApplyScreenMove();
        else if (_screenMove == 2) _screenMove = 0;
    }

    private void ApplyScreenMove()
    {
        _screenMove = 0;
        PositionOnDockScreen(); // ainda com _slide no fim da descida: aparece escondido na tela nova
        ApplySlide();
        Log.Write("[telas] Dock mudou para " + (_screenSelector.Current?.ToString() ?? "?"));
        CheckFullscreen();
        RaiseScreenChanged();
        if (AutoHideActive) _revealed = true; // o mouse está na borda: fica visível até sair
        if (_slide > 0.0001)
        {
            _screenMove = 2;
            SetSlideTarget(0);
        }
    }

    private void RaiseScreenChanged()
    {
        if (_screenSelector.Current is { } s) ScreenChanged?.Invoke(this, s);
    }

    /// <summary>
    /// HMONITOR da tela atual. O handle guardado pode ficar velho depois de uma mudança de telas; nesse
    /// caso pega o monitor mais perto do centro da tela pelo retângulo.
    /// </summary>
    private IntPtr DockMonitorHandle(ref MONITORINFO mi)
    {
        if (_screenSelector.Current is { } s)
        {
            if (s.Handle != IntPtr.Zero && User32.GetMonitorInfoW(s.Handle, ref mi)) return s.Handle;
            var center = new POINT { X = s.Bounds.Left + s.Bounds.Width / 2, Y = s.Bounds.Top + s.Bounds.Height / 2 };
            IntPtr near = User32.MonitorFromPoint(center, User32.MONITOR_DEFAULTTONEAREST);
            if (User32.GetMonitorInfoW(near, ref mi)) return near;
        }
        IntPtr primary = User32.MonitorFromPoint(new POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTOPRIMARY);
        User32.GetMonitorInfoW(primary, ref mi);
        return primary;
    }
}
