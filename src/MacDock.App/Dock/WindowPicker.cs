using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MacDock.Core.Native;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Seletor de janelas do app (parecido com o App Exposé do macOS): aparece acima do ícone com
/// miniaturas ao vivo de cada janela (DwmRegisterThumbnail). Clique escolhe; Esc ou clicar fora fecha.
/// </summary>
internal sealed class WindowPicker : Window
{
    private const double ThumbWidth = 220;
    private const double ThumbHeight = 138;

    private sealed record Card(WindowInfo Window, Border Host, Image Fallback);

    private readonly List<Card> _cards = new();
    private readonly List<IntPtr> _thumbs = new();
    private readonly bool _dark;
    private IntPtr _hwnd;
    private bool _closing;

    public WindowPicker(string appName, IReadOnlyList<WindowInfo> windows, ImageSource icon, IntPtr foreground, bool dark)
    {
        _dark = dark;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "MacDock - janelas";
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Background = new SolidColorBrush(dark ? Color.FromRgb(0x24, 0x24, 0x26) : Color.FromRgb(0xF2, 0xF2, 0xF4));
        var fg = new SolidColorBrush(dark ? Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xE6, 0, 0, 0));
        var dim = new SolidColorBrush(dark ? Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x99, 0, 0, 0));

        var wrap = new WrapPanel { MaxWidth = (ThumbWidth + 16) * 4 + 4 };
        foreach (var w in windows)
        {
            var fallback = new Image { Source = icon, Width = 56, Height = 56 };
            var host = new Border
            {
                Width = ThumbWidth,
                Height = ThumbHeight,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(dark ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0F, 0, 0, 0)),
                Child = fallback,
            };
            var title = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(w.Title) ? appName : w.Title,
                Foreground = fg,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = ThumbWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 7, 0, 0),
            };
            bool current = w.Handle == foreground;
            var card = new Border
            {
                Padding = new Thickness(8),
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(2),
                BorderBrush = current ? new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)) : Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = new StackPanel { Children = { host, title } },
                ToolTip = w.Title,
            };
            var hover = new SolidColorBrush(dark ? Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x14, 0, 0, 0));
            card.MouseEnter += (_, _) => card.Background = hover;
            card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
            var win = w;
            card.MouseLeftButtonUp += (_, _) =>
            {
                CloseSafe();
                WindowActions.Activate(win.Handle);
            };
            wrap.Children.Add(card);
            _cards.Add(new Card(w, host, fallback));
        }

        Content = new Border
        {
            Padding = new Thickness(12, 10, 12, 12),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = appName, Foreground = dim, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 8) },
                    wrap,
                },
            },
        };

        Deactivated += (_, _) => CloseSafe();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) CloseSafe();
        };
        ContentRendered += (_, _) => RegisterThumbnails();
        Closed += (_, _) => UnregisterThumbnails();
    }

    /// <summary>
    /// Mostra centralizado acima do ponto, sem sair da tela. Tudo em pixels físicos da tela do Dock
    /// (<paramref name="scale"/> = DPI dela / 96): Left/Top do WPF em DIPs não servem com telas de DPI
    /// diferente, então a posição vai por SetWindowPos.
    /// </summary>
    public void ShowAbove(POINT anchorTopCenterPx, RECT screenPx, double scale)
    {
        if (scale <= 0 || double.IsNaN(scale)) scale = 1.0;
        int w = 0, h = 0;
        if (Content is FrameworkElement fe)
        {
            fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w = (int)Math.Ceiling(fe.DesiredSize.Width * scale);
            h = (int)Math.Ceiling(fe.DesiredSize.Height * scale);
        }
        WindowStartupLocation = WindowStartupLocation.Manual;
        IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
        Place(hwnd, anchorTopCenterPx, screenPx, scale, w, h); // já na tela certa (DPI certo) antes de aparecer
        Show();
        // Tamanho real depois do primeiro layout (e de uma eventual troca de DPI): reajusta.
        if (User32.GetWindowRect(hwnd, out RECT r)) Place(hwnd, anchorTopCenterPx, screenPx, scale, r.Width, r.Height);
        Activate();
    }

    private static void Place(IntPtr hwnd, POINT anchor, RECT screen, double scale, int w, int h)
    {
        int margin = (int)Math.Round(8 * scale);
        int left = Math.Clamp(anchor.X - w / 2, screen.Left + margin, Math.Max(screen.Left + margin, screen.Right - w - margin));
        int top = Math.Max(screen.Top + margin, anchor.Y - h - (int)Math.Round(10 * scale));
        User32.SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
    }

    public void CloseSafe()
    {
        if (_closing) return;
        _closing = true;
        Dispatcher.BeginInvoke(Close);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        User32.AddExStyle(_hwnd, User32.WS_EX_TOOLWINDOW);
        int round = Dwmapi.DWMWCP_ROUND;
        Dwmapi.DwmSetWindowAttribute(_hwnd, Dwmapi.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        int dark = _dark ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(_hwnd, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    private void RegisterThumbnails()
    {
        if (_hwnd == IntPtr.Zero || _thumbs.Count > 0) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var card in _cards)
        {
            if (Dwmapi.DwmRegisterThumbnail(_hwnd, card.Window.Handle, out IntPtr thumb) != 0 || thumb == IntPtr.Zero) continue;
            _thumbs.Add(thumb);
            Dwmapi.DwmQueryThumbnailSourceSize(thumb, out SIZE src);
            if (src.cx <= 0 || src.cy <= 0) continue; // ex.: minimizada sem imagem: fica o ícone

            Point origin = card.Host.TransformToAncestor(this).Transform(new Point(0, 0));
            double boxW = (ThumbWidth - 6) * scale, boxH = (ThumbHeight - 6) * scale;
            double k = Math.Min(boxW / src.cx, boxH / src.cy);
            double w = src.cx * k, h = src.cy * k;
            double x = origin.X * scale + (ThumbWidth * scale - w) / 2;
            double y = origin.Y * scale + (ThumbHeight * scale - h) / 2;
            var props = new Dwmapi.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = Dwmapi.DWM_TNP_RECTDESTINATION | Dwmapi.DWM_TNP_VISIBLE | Dwmapi.DWM_TNP_OPACITY | Dwmapi.DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new RECT { Left = (int)x, Top = (int)y, Right = (int)(x + w), Bottom = (int)(y + h) },
                opacity = 255,
                fVisible = 1,
                fSourceClientAreaOnly = 0,
            };
            if (Dwmapi.DwmUpdateThumbnailProperties(thumb, ref props) == 0)
                card.Fallback.Visibility = Visibility.Hidden;
        }
    }

    private void UnregisterThumbnails()
    {
        foreach (var t in _thumbs) Dwmapi.DwmUnregisterThumbnail(t);
        _thumbs.Clear();
    }
}
