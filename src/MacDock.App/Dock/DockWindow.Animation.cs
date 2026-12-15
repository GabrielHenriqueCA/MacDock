using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacDock.Core.Dock;
using MacDock.Core.Native;

namespace MacDock.App.Dock;

public partial class DockWindow
{
    private const double BouncePeriod = 0.62;      // segundos por pulo
    private const double BounceTimeout = 5.0;      // máximo de pulos ao abrir
    private const double RemoveDuration = 0.30;    // efeito sumindo
    private const double MagnifySpeed = 13.0;      // resposta da ampliação (1/s)

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _animating;
    private double _lastTick;
    private double _amount;          // 0..1: quanto da ampliação está aplicado
    private bool _hovering;
    private double _cursorX;
    private double _cursorY;
    private Rect _panelRect;
    private Rect _hoverRect;
    private (int X, int Y, int W, int H) _lastBackdrop;

    private static readonly bool DebugLog = Environment.GetEnvironmentVariable("MACDOCK_DEBUG") == "1";

    /// <summary>Contadores de diagnóstico (MACDOCK_DEBUG=1), escritos no log a cada 10 s.</summary>
    internal static class DebugCounters
    {
        public static int Frames, Refreshes, Events, RelevantEvents;
    }

    private void EnsureAnimating()
    {
        if (_animating || _shuttingDown) return;
        if (DebugLog) Log.Write("[debug] animação iniciada");
        _animating = true;
        _lastTick = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopAnimating()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>Quadro de animação (sincronizado com o vsync do WPF, ~60 fps).</summary>
    private void OnRendering(object? sender, EventArgs e)
    {
        // Limite de quadros: o WPF dispara Rendering o mais rápido que consegue; acima do limite não
        // há ganho visível e cada quadro custa a cópia da janela transparente.
        if (MaxFps > 0)
        {
            double nowMs = _clock.Elapsed.TotalMilliseconds;
            if (nowMs - _lastFrameMs < 1000.0 / MaxFps * 0.92) return;
            _lastFrameMs = nowMs;
        }
        if (DebugLog) DebugCounters.Frames++;
        long t0 = BenchFrames != null ? Stopwatch.GetTimestamp() : 0;
        try
        {
            RenderFrame();
        }
        finally
        {
            if (BenchFrames != null)
                BenchFrames.Add((_clock.Elapsed.TotalMilliseconds, (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency));
        }
    }

    // ---- Medição (--teste-fluidez) ----
    internal Point? BenchCursor;
    internal List<(double At, double CostMs)>? BenchFrames;
    internal bool BenchMode;
    internal int MaxFps;
    private double _lastFrameMs;
    internal Rect BenchPanelRect => _panelRect;
    internal void BenchKick() => EnsureAnimating();
    internal void BenchDisableShadow() => ShadowHost.Visibility = Visibility.Collapsed;

    private void RenderFrame()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTick, 0, 0.1);
        _lastTick = now;

        UpdateCursor();

        double target = _hovering && !_menuOpen && _settings.Magnification ? 1 : 0;
        _amount += (target - _amount) * Math.Min(1, dt * MagnifySpeed);
        if (Math.Abs(target - _amount) < 0.002) _amount = target;

        bool slotsBusy = false;
        foreach (var item in _items)
        {
            // Arrastado para fora, ou app aberto sobre os fixados (o espaço aberto lá já é o lugar dele).
            bool slotLeft = _dragging && item == _dragItem && (_dragOutside || (item.Kind == DockItemKind.Running && _dropPinnedIndex >= 0));
            double slotTarget = slotLeft || item.Removing ? 0 : 1;
            item.SlotFactor += (slotTarget - item.SlotFactor) * Math.Min(1, dt * 14);
            if (Math.Abs(slotTarget - item.SlotFactor) < 0.003) item.SlotFactor = slotTarget;
            else slotsBusy = true;
        }

        bool gapBusy = UpdateDropGap(dt); // espaço aberto ao arrastar para fixar (DockWindow.Drop.cs)
        FinishRemovals();
        LayoutItems();

        bool bouncing = _items.Any(i => i.BounceStart != null);
        bool removing = _items.Any(i => i.Removing);
        bool busy = _hovering || _dragging || _pressItem != null || _amount != target || _amount > 0 || bouncing || removing || slotsBusy || gapBusy;
        if (!busy)
        {
            StopAnimating();
            if (_pendingRefresh) Refresh();
        }
    }

    /// <summary>Lê o cursor (pixels físicos → DIPs) e decide se está sobre o Dock.</summary>
    private void UpdateCursor()
    {
        Point local;
        if (BenchCursor is Point fake) local = fake;
        else
        {
            if (!User32.GetCursorPos(out POINT p) || PresentationSource.FromVisual(this) == null) return;
            local = PointFromScreen(new Point(p.X, p.Y));
        }
        _cursorX = local.X;
        _cursorY = local.Y;

        if (_dragging) return;
        bool inside = _hoverRect.Contains(local) || _panelRect.Contains(local);
        if (DebugLog && inside != _hovering) Log.Write($"[debug] hover={inside} cursor={local} painel={_panelRect}");
        _hovering = inside && !_menuOpen;
    }

    private void FinishRemovals()
    {
        var done = _items.Where(i => i.Removing && (DateTime.UtcNow - i.RemoveStart).TotalSeconds >= RemoveDuration && i.SlotFactor <= 0.01).ToList();
        if (done.Count == 0) return;
        foreach (var item in done)
        {
            RemoveVisuals(item);
            _items.Remove(item);
            _byKey.Remove(item.Key);
        }
        Refresh();
    }

    /// <summary>Posiciona painel, sombra, ícones, bolinhas, separadores, balão e a janela de fundo.</summary>
    private void LayoutItems()
    {
        // Largura aplicada no SetWindowPos (o ActualWidth do WPF só atualiza no próximo layout).
        double width = _layoutWidthDip > 0 ? _layoutWidthDip : (Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth);
        double height = Root.ActualHeight > 0 ? Root.ActualHeight : ActualHeight;
        if (_items.Count == 0 || width <= 0 || height <= 0) return;

        double icon = IconSizeDip;
        double gap = Gap;
        var input = BuildLayoutInput(icon);
        int gapSlot = DropGapLayoutIndex;

        double? cursor = _amount > 0 ? _cursorX : null;
        var layout = DockLayout.Compute(input, width / 2, gap, cursor, _amount, icon, MaxScale);

        double panelBottom = height - BottomMargin;
        double panelTop = panelBottom - PanelHeight;
        double iconBottom = panelBottom - PadBottom;
        double panelLeft = layout.Left - PadX;
        double panelWidth = layout.Width + PadX * 2;
        _panelRect = new Rect(panelLeft, panelTop, panelWidth, PanelHeight);

        double hoverTop = _hovering || _dragging ? iconBottom - icon * MaxScale - 10 : panelTop;
        _hoverRect = new Rect(panelLeft, hoverTop, panelWidth, panelBottom - hoverTop);

        Place(PanelBg, panelLeft, panelTop, panelWidth, PanelHeight);
        Place(ShadowShape, panelLeft, panelTop + 5, panelWidth, PanelHeight);
        UpdateShadowClip(width, height);

        bool showZone = _hovering || _dragging;
        HoverZone.Visibility = showZone ? Visibility.Visible : Visibility.Collapsed;
        if (showZone) Place(HoverZone, _hoverRect.X, _hoverRect.Y, _hoverRect.Width, _hoverRect.Height);

        DateTime nowUtc = DateTime.UtcNow;
        for (int i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var slot = layout.Slots[LayoutSlotOf(i, gapSlot)];
            item.LayoutLeft = slot.Left;
            item.LayoutWidth = slot.Width;
            item.LayoutScale = slot.Scale;

            if (item.Line != null)
            {
                double h = icon * 0.72;
                item.Line.Height = h;
                Canvas.SetLeft(item.Line, Math.Round(slot.Left + slot.Width / 2 - 0.5));
                Canvas.SetTop(item.Line, panelTop + (PanelHeight - h) / 2);
                continue;
            }

            if (item.Image == null) continue;

            double size = icon * slot.Scale;
            double x = slot.Left + (slot.Width - size) / 2;
            double y = iconBottom - size - BounceOffset(item, icon);
            double opacity = item == _pressItem && !_dragging ? 0.62 : 1; // escurece ao pressionar (macOS)
            double poof = 1;

            if (item.Removing)
            {
                double p = Math.Clamp((nowUtc - item.RemoveStart).TotalSeconds / RemoveDuration, 0, 1);
                size = item.RemoveSize;
                x = item.RemoveCenter.X - size / 2;
                y = item.RemoveCenter.Y - size / 2;
                opacity = 1 - p;
                poof = 1 + 0.6 * p;
            }
            else if (_dragging && item == _dragItem)
            {
                size = icon * Math.Max(1.15, slot.Scale);
                x = _cursorX - size / 2;
                y = _cursorY - size / 2;
                opacity = _dragOutside ? 0.55 : 0.92;
            }

            if (item.Placement != null)
            {
                // Escala em torno do centro (efeito sumindo) + posição, num só Matrix.
                double drawn = size * poof;
                double k = drawn / IconBoxDip;
                var m = new Matrix(k, 0, 0, k, x + (size - drawn) / 2, y + (size - drawn) / 2);
                if (item.Placement.Matrix != m) item.Placement.Matrix = m;
            }
            if (item.Image.Opacity != opacity) item.Image.Opacity = opacity;
            item.IconTop = y;
            item.IconSize = size;

            if (item.Dot != null)
            {
                bool visible = item.IsRunning && !item.Removing && !(_dragging && item == _dragItem && _dragOutside);
                item.Dot.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                Canvas.SetLeft(item.Dot, slot.Left + slot.Width / 2 - 2);
                Canvas.SetTop(item.Dot, panelBottom - PadBottom / 2 - 2);
            }
        }

        UpdateBalloon();
        UpdateBackdrop();
    }

    private RectangleGeometry? _shadowOuter, _shadowHole;
    private Rect _shadowHoleRect;

    /// <summary>Recorta o miolo do painel da sombra reaproveitando as geometrias (sem alocar por quadro).</summary>
    private void UpdateShadowClip(double width, double height)
    {
        if (_shadowOuter == null || _shadowHole == null)
        {
            _shadowOuter = new RectangleGeometry();
            _shadowHole = new RectangleGeometry();
            ShadowHost.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, _shadowOuter, _shadowHole);
        }
        if (ShadowHost.Width != width) ShadowHost.Width = width;
        if (ShadowHost.Height != height) ShadowHost.Height = height;
        var outer = new Rect(0, 0, width, height);
        if (_shadowOuter.Rect != outer) _shadowOuter.Rect = outer;
        if (_shadowHoleRect != _panelRect)
        {
            _shadowHoleRect = _panelRect;
            _shadowHole.Rect = _panelRect;
            _shadowHole.RadiusX = _shadowHole.RadiusY = CornerRadiusDip;
        }
    }

    private static void Place(FrameworkElement el, double x, double y, double w, double h)
    {
        // Só escreve o que mudou: cada escrita invalida layout/render no WPF.
        if (Canvas.GetLeft(el) != x) Canvas.SetLeft(el, x);
        if (Canvas.GetTop(el) != y) Canvas.SetTop(el, y);
        w = Math.Max(0, w);
        h = Math.Max(0, h);
        if (el.Width != w) el.Width = w;
        if (el.Height != h) el.Height = h;
    }

    /// <summary>Altura do pulo: senoide absoluta; termina no fim de um pulo quando a janela aparece ou após 5 s.</summary>
    private double BounceOffset(DockItem item, double icon)
    {
        if (item.BounceStart is not DateTime start) return 0;
        double t = (DateTime.UtcNow - start).TotalSeconds;
        if (t > BounceTimeout) item.BounceStopRequested = true;
        double phase = (t % BouncePeriod) / BouncePeriod;
        if (item.BounceStopRequested && phase < item.BounceLastPhase)
        {
            item.BounceStart = null;
            item.BounceStopRequested = false;
            item.BounceLastPhase = 0;
            return 0;
        }
        item.BounceLastPhase = phase;
        return Math.Sin(phase * Math.PI) * icon * 0.55;
    }

    private void StartBounce(DockItem item)
    {
        item.BounceStart = DateTime.UtcNow;
        item.BounceStopRequested = false;
        item.BounceLastPhase = 0;
        EnsureAnimating();
    }

    private void UpdateBalloon()
    {
        DockItem? item = _dragging || _menuOpen || !_hovering ? null : ItemAt(_cursorX, _cursorY);
        if (item == null || item.IsSeparator || string.IsNullOrEmpty(item.DisplayName))
        {
            Balloon.Visibility = Visibility.Collapsed;
            return;
        }

        if (!Equals(LabelText.Text, item.DisplayName)) LabelText.Text = item.DisplayName;
        Balloon.Visibility = Visibility.Visible;
        Balloon.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size s = Balloon.DesiredSize;
        double cx = item.LayoutLeft + item.LayoutWidth / 2;
        double top = Math.Max(0, item.IconTop - s.Height - 4);
        Canvas.SetLeft(Balloon, Math.Round(cx - s.Width / 2));
        Canvas.SetTop(Balloon, Math.Round(top));
    }

    /// <summary>Converte o retângulo do painel (DIPs) para pixels físicos e move a janela de fundo.</summary>
    private void UpdateBackdrop()
    {
        if (_hwnd == IntPtr.Zero || !User32.GetWindowRect(_hwnd, out RECT wr)) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int x = wr.Left + (int)Math.Round(_panelRect.X * scale);
        int y = wr.Top + (int)Math.Round(_panelRect.Y * scale);
        int w = (int)Math.Round(_panelRect.Width * scale);
        int h = (int)Math.Round(_panelRect.Height * scale);
        int restY = y - CurrentSlideOffsetPx();
        _panelRestPx = new RECT { Left = x, Top = restY, Right = x + w, Bottom = restY + h };
        if ((x, y, w, h) == _lastBackdrop) return;
        _lastBackdrop = (x, y, w, h);
        _backdrop.SetBounds(x, y, w, h, (int)Math.Round(CornerRadiusDip * scale));
    }
}
