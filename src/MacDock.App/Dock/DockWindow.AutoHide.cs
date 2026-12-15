using System.Windows.Threading;
using MacDock.Core.Native;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Ocultar automaticamente, como no macOS: sem faixa reservada, o Dock flutua sobre a tela e desce
/// quando a janela da frente invade a área dele; encostar o mouse na borda de baixo traz de volta.
/// </summary>
public partial class DockWindow
{
    private const double SlideSeconds = 0.18;
    private const int HideDelayMs = 350;

    private DispatcherTimer? _autoHideTimer;
    private double _slide;          // 0 = visível, 1 = escondido
    private double _slideTarget;
    private double _slideLastTick;
    private bool _revealed;         // trazido pela borda; fica até o mouse sair do Dock
    private DateTime _overlapSince = DateTime.MinValue;

    // Posição de repouso da janela (pixels físicos), definida em PositionOnDockScreen (tela atual do Dock).
    private int _baseLeftPx, _baseTopPx, _slideDistancePx;
    private RECT _monitorPx;
    private RECT _panelRestPx;      // painel na posição visível, para testar sobreposição

    /// <summary>Ligado: desce quando uma janela cobre o Dock. Desligado: sempre visível (some só em tela cheia).</summary>
    public bool AutoHide
    {
        get => _settings.AutoHide;
        set
        {
            _settings.AutoHide = value;
            SaveSettings();
            PositionOnDockScreen();
            AutoHideTick();
        }
    }

    private bool AutoHideActive => _settings.AutoHide && !_settings.ReserveScreenSpace;

    private void StartAutoHide()
    {
        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _autoHideTimer.Tick += (_, _) => AutoHideTick();
        _autoHideTimer.Start();
    }

    private void StopAutoHide()
    {
        _autoHideTimer?.Stop();
        if (_sliding) System.Windows.Media.CompositionTarget.Rendering -= SlideStep;
        _sliding = false;
    }

    private bool DockBusy =>
        _hovering || _dragging || _menuOpen || _pressItem != null || _picker != null || _items.Any(i => i.BounceStart != null);

    /// <summary>Barato: GetCursorPos + GetForegroundWindow + um retângulo do DWM a cada 120 ms.</summary>
    private void AutoHideTick()
    {
        if (_shuttingDown || _hwnd == IntPtr.Zero) return;
        if (_screenMove != 0) return; // descendo/subindo para outra tela (DockWindow.Screens.cs)
        if (!AutoHideActive || _fullscreenHidden)
        {
            _revealed = false;
            SetSlideTarget(0);
            return;
        }

        bool atEdge = User32.GetCursorPos(out POINT p)
            && p.Y >= _monitorPx.Bottom - 2 && p.X >= _monitorPx.Left && p.X < _monitorPx.Right;
        bool busy = DockBusy;
        if (atEdge) _revealed = true;
        else if (_revealed && !busy && p.Y < _panelRestPx.Top) _revealed = false;

        bool hide = !_revealed && !busy && DockOverlap.ForegroundOverlaps(_panelRestPx, _ownPid);
        if (hide)
        {
            // Pequena espera para não piscar ao arrastar janelas perto do Dock.
            if (_overlapSince == DateTime.MinValue) _overlapSince = DateTime.UtcNow;
            if ((DateTime.UtcNow - _overlapSince).TotalMilliseconds < HideDelayMs) return;
        }
        else
        {
            _overlapSince = DateTime.MinValue;
        }
        SetSlideTarget(hide ? 1 : 0);
    }

    private bool _sliding;

    private void SetSlideTarget(double target)
    {
        _slideTarget = target;
        if (Math.Abs(_slide - target) < 0.0001 || _sliding) return;
        // A cada quadro da tela (vsync do WPF), não num timer: no monitor de 360 Hz fica liso.
        _sliding = true;
        _slideLastTick = _clock.Elapsed.TotalSeconds;
        System.Windows.Media.CompositionTarget.Rendering += SlideStep;
    }

    private void SlideStep(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double step = Math.Clamp(now - _slideLastTick, 0, 0.05) / SlideSeconds;
        _slideLastTick = now;
        _slide = _slideTarget > _slide ? Math.Min(_slideTarget, _slide + step) : Math.Max(_slideTarget, _slide - step);
        ApplySlide();
        if (Math.Abs(_slide - _slideTarget) < 0.0001 || _shuttingDown)
        {
            System.Windows.Media.CompositionTarget.Rendering -= SlideStep;
            _sliding = false;
            if (!_shuttingDown) OnSlideFinished();
        }
    }

    /// <summary>Move a janela (e o vidro, que segue a janela) para baixo conforme _slide, com suavização.</summary>
    private void ApplySlide()
    {
        if (_hwnd == IntPtr.Zero) return;
        User32.SetWindowPos(_hwnd, IntPtr.Zero, _baseLeftPx, _baseTopPx + CurrentSlideOffsetPx(), 0, 0,
            User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_NOSIZE);
        UpdateBackdrop();
    }

    private int CurrentSlideOffsetPx()
    {
        double eased = _slide * _slide * (3 - 2 * _slide); // smoothstep
        return (int)Math.Round(eased * _slideDistancePx);
    }
}
