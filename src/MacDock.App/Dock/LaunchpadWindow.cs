using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Launchpad estilo macOS: tela cheia escurecida com todos os apps instalados (shell:AppsFolder)
/// em páginas de 7×5, busca ao digitar, roda do mouse/setas trocam a página, clique abre e o
/// botão direito oferece "Manter no Dock". A janela é reaproveitada (só esconde) para abrir rápido.
/// </summary>
internal sealed class LaunchpadWindow : Window
{
    private const int Columns = 7;
    private const int Rows = 5;

    private readonly IconCache _icons;
    private readonly Func<AppEntry, bool> _isPinned;
    private readonly Action<AppEntry, bool> _setPinned;
    private readonly bool _dark;

    private readonly Grid _content = new();
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly TextBox _search;
    private readonly TextBlock _placeholder;
    // Canvas (não Grid): o Grid corta no layout o que passa da largura da tela ANTES do deslocamento,
    // e as páginas 2+ ficavam vazias. O Canvas só recorta na própria borda, depois do transform.
    private readonly Canvas _pagesHost = new() { ClipToBounds = true };
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private readonly TranslateTransform _stripX = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Dictionary<string, Image> _images = new(StringComparer.OrdinalIgnoreCase);

    private List<AppEntry> _apps = new();
    private bool _iconLoaderRunning;
    private bool _menuOpen;
    private bool _hiding;
    private int _page;
    private Size _screenDip = new(1920, 1080); // tamanho da tela onde abriu (DIPs dela)
    private int _pageCount = 1;
    private DateTime _lastWheel;

    public LaunchpadWindow(IconCache icons, Func<AppEntry, bool> isPinned, Action<AppEntry, bool> setPinned, bool dark)
    {
        _icons = icons;
        _isPinned = isPinned;
        _setPinned = setPinned;
        _dark = dark;

        WindowStyle = WindowStyle.None;
        // Janela opaca (não layered): o WPF desenha direto na GPU, sem copiar 1920x1080 pela CPU a
        // cada quadro. O "fade" sobre a área de trabalho é feito com uma foto da tela (_snapshot).
        AllowsTransparency = false;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "Launchpad";
        Background = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x14));
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _content.RenderTransform = _zoom;
        _content.RenderTransformOrigin = new Point(0.5, 0.5);
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Fundo do macOS: papel de parede desfocado e escurecido (não depende dos efeitos de transparência).
        // O desfoque é feito uma vez numa imagem pequena (ver RefreshWallpaper), não a cada quadro.
        _wallpaper = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_wallpaper, BitmapScalingMode.Linear);
        var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x80, 0x00, 0x00, 0x00)), IsHitTestVisible = false };
        _scene = new Grid { Children = { _wallpaper, dim, _content } };
        _snapshot = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        Content = new Grid { ClipToBounds = true, Children = { _snapshot, _scene } };

        // Busca (como no macOS: campo pequeno no topo, já com foco).
        _search = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(26, 0, 8, 0),
        };
        _placeholder = new TextBlock
        {
            Text = "Pesquisar",
            Foreground = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)),
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(28, 0, 0, 0),
            IsHitTestVisible = false,
        };
        var glass = new TextBlock
        {
            Text = "",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Foreground = new SolidColorBrush(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(9, 0, 0, 0),
            IsHitTestVisible = false,
        };
        var searchBox = new Border
        {
            Width = 260,
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 44, 0, 24),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Grid { Children = { glass, _placeholder, _search } },
        };
        _search.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            BuildPages();
        };
        Grid.SetRow(searchBox, 0);
        _content.Children.Add(searchBox);

        _strip.RenderTransform = _stripX;
        _pagesHost.Children.Add(_strip);
        Grid.SetRow(_pagesHost, 1);
        _content.Children.Add(_pagesHost);

        _dots.Margin = new Thickness(0, 18, 0, 70);
        Grid.SetRow(_dots, 2);
        _content.Children.Add(_dots);

        Deactivated += (_, _) =>
        {
            if (!_menuOpen) HideAnimated();
        };
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += OnWheel;
        MouseLeftButtonUp += (_, e) =>
        {
            // Clique no fundo (fora de um app) fecha, como no macOS.
            if (e.OriginalSource is not Image && e.OriginalSource is not TextBlock && e.OriginalSource is not TextBox
                && !IsInside(e.OriginalSource as DependencyObject, searchBox))
                HideAnimated();
        };
    }

    public bool IsOpen => IsVisible && !_hiding;

    private readonly Image _wallpaper;
    private readonly Image _snapshot;   // foto da tela no momento de abrir (para o fade de entrada/saída)
    private readonly Grid _scene;       // papel de parede + escurecimento + grade
    private string? _wallpaperKey;

    /// <summary>Foto da tela (pixels físicos) via BitBlt (~10 ms em 1080p), antes de a janela aparecer.</summary>
    private static BitmapSource? CaptureScreen(int x, int y, int w, int h)
    {
        IntPtr screen = User32.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        IntPtr mem = Gdi32.CreateCompatibleDC(screen);
        IntPtr bmp = CreateCompatibleBitmap(screen, w, h);
        try
        {
            IntPtr old = Gdi32.SelectObject(mem, bmp);
            BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 /* SRCCOPY */);
            Gdi32.SelectObject(mem, old);
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or OutOfMemoryException)
        {
            return null;
        }
        finally
        {
            Gdi32.DeleteObject(bmp);
            Gdi32.DeleteDC(mem);
            User32.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static void SetCloak(IntPtr hwnd, bool cloak)
    {
        int v = cloak ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(hwnd, 13 /* DWMWA_CLOAK */, ref v, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);

    /// <summary>
    /// Desfoca o papel de parede uma vez, em 480 px (o desfoque esconde a baixa resolução), com margem
    /// recortada para as bordas não ficarem transparentes.
    /// </summary>
    private static BitmapSource BlurOnce(BitmapSource src)
    {
        const int w = 480, m = 28;
        int h = Math.Max(1, (int)Math.Round(w * (double)src.PixelHeight / src.PixelWidth));
        var image = new Image
        {
            Source = src,
            Stretch = Stretch.Fill,
            Width = w + 2 * m,
            Height = h + 2 * m,
            Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 16, KernelType = System.Windows.Media.Effects.KernelType.Gaussian },
        };
        image.Measure(new Size(w + 2 * m, h + 2 * m));
        image.Arrange(new Rect(0, 0, w + 2 * m, h + 2 * m));
        var rtb = new RenderTargetBitmap(w + 2 * m, h + 2 * m, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(image);
        var cropped = new CroppedBitmap(rtb, new Int32Rect(m, m, w, h));
        cropped.Freeze();
        return cropped;
    }

    /// <summary>Carrega o papel de parede atual em baixa resolução (o desfoque esconde os detalhes).</summary>
    private void RefreshWallpaper()
    {
        try
        {
            var sb = new System.Text.StringBuilder(520);
            if (!SystemParametersInfoW(0x0073 /* SPI_GETDESKWALLPAPER */, (uint)sb.Capacity, sb, 0)) return;
            string path = sb.ToString();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _wallpaper.Source = null;
                return;
            }
            string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
            if (key == _wallpaperKey) return;
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 640;
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            bmp.Freeze();
            _wallpaper.Source = BlurOnce(bmp);
            _wallpaperKey = key;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or UriFormatException or ArgumentException)
        {
            _wallpaper.Source = null; // fica o fundo escuro sólido
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SystemParametersInfoW(uint action, uint param, System.Text.StringBuilder value, uint winIni);

    /// <summary>Abre cobrindo a tela do Dock (<paramref name="screen"/>; sem ela, o monitor principal).</summary>
    public async void Open(ScreenInfo? screen = null)
    {
        ScreenInfo scr = screen ?? PrimaryScreen();
        RECT b = scr.Bounds;
        double scale = scr.Scale;
        _screenDip = new Size(b.Width / scale, b.Height / scale);
        // DIPs da tela de destino (o layout das páginas usa Width/Height); a posição real vai em pixels.
        Left = b.Left / scale;
        Top = b.Top / scale;
        Width = _screenDip.Width;
        Height = _screenDip.Height;
        _hiding = false;
        _search.Text = string.Empty;
        _page = 0;
        RefreshWallpaper();
        _snapshot.Source = CaptureScreen(b.Left, b.Top, b.Width, b.Height);

        // Fica "cloaked" (invisível para o DWM) até o WPF desenhar o primeiro quadro: sem piscar preto.
        IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
        SetCloak(hwnd, true);
        // Pixels físicos da tela do Dock: com DPIs diferentes, Left/Top em DIPs cairiam no lugar errado.
        // Antes de mostrar (troca de DPI acontece escondida) e de novo depois (o WPF pode aplicar o
        // retângulo sugerido do WM_DPICHANGED).
        User32.SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        Show();
        User32.SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        Activate();
        _search.Focus();
        AnimateIn();
        int frames = 0;
        void Uncloak(object? s, EventArgs e)
        {
            if (++frames < 2) return;
            CompositionTarget.Rendering -= Uncloak;
            SetCloak(hwnd, false);
        }
        CompositionTarget.Rendering += Uncloak;

        bool alreadyLoaded = _catalogTask is { IsCompleted: true };
        await EnsureCatalog();
        BuildPages();
        if (alreadyLoaded) RefreshCatalogInBackground(); // pega apps instalados/desinstalados desde a última vez
    }

    private Task? _catalogTask;

    /// <summary>
    /// Chamado pelo Dock logo depois de abrir: lista os apps e carrega os ícones em segundo plano, para
    /// o Launchpad já abrir completo na primeira vez.
    /// </summary>
    public void Preload() => _ = EnsureCatalog();

    private Task EnsureCatalog() => _catalogTask ??= LoadCatalogAsync();

    private async Task LoadCatalogAsync()
    {
        try
        {
            _apps = await StaThread.Run(AppsCatalog.Enumerate);
        }
        catch (Exception ex)
        {
            Log.Write("Falha ao listar apps: " + ex.Message);
        }
        LoadIconsInBackground();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        User32.AddExStyle(new WindowInteropHelper(this).Handle, User32.WS_EX_TOOLWINDOW);
    }

    private static ScreenInfo PrimaryScreen()
    {
        var screens = MonitorLayout.Enumerate();
        int i = MonitorLayout.PrimaryIndex(screens);
        return i >= 0 ? screens[i] : new ScreenInfo(IntPtr.Zero, "principal", new RECT { Right = 1920, Bottom = 1080 }, new RECT { Right = 1920, Bottom = 1080 }, true, 96);
    }

    private async void RefreshCatalogInBackground()
    {
        try
        {
            var fresh = await StaThread.Run(AppsCatalog.Enumerate);
            if (fresh.Count == _apps.Count && fresh.Select(a => a.ParsingName).SequenceEqual(_apps.Select(a => a.ParsingName))) return;
            _apps = fresh;
            BuildPages();
            LoadIconsInBackground();
        }
        catch (Exception ex)
        {
            Log.Write("Falha ao atualizar a lista de apps: " + ex.Message);
        }
    }

    /// <summary>Ícones: cache em disco + várias threads (ver IconCache.LoadAppsInBackground).</summary>
    private void LoadIconsInBackground()
    {
        if (_iconLoaderRunning) return;
        _iconLoaderRunning = true;
        _icons.LoadAppsInBackground(_apps,
            (app, src) =>
            {
                if (_images.TryGetValue(app.ParsingName, out var img)) img.Source = src;
            },
            () => _iconLoaderRunning = false);
    }

    private List<AppEntry> Filtered()
    {
        string q = _search.Text.Trim();
        if (q.Length == 0) return _apps;
        return _apps.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void BuildPages()
    {
        double width = Width > 0 && !double.IsNaN(Width) ? Width : _screenDip.Width;
        double height = (Height > 0 && !double.IsNaN(Height) ? Height : _screenDip.Height) - 44 - 30 - 24 - 18 - 70 - 8;
        double cellW = Math.Min(width * 0.84 / Columns, 180);
        double cellH = height / Rows;
        double icon = Math.Clamp(Math.Min(cellH * 0.62, cellW * 0.62), 48, 96);

        var list = Filtered();
        int perPage = Columns * Rows;
        _pageCount = Math.Max(1, (int)Math.Ceiling(list.Count / (double)perPage));
        _page = Math.Clamp(_page, 0, _pageCount - 1);

        _images.Clear();
        _strip.Children.Clear();
        for (int p = 0; p < _pageCount; p++)
        {
            var grid = new UniformGrid
            {
                Rows = Rows,
                Columns = Columns,
                Width = cellW * Columns,
                Height = cellH * Rows,
                VerticalAlignment = VerticalAlignment.Top,
            };
            foreach (var app in list.Skip(p * perPage).Take(perPage)) grid.Children.Add(Cell(app, icon, cellW));
            // Sem BitmapCache: o WPF só guarda no cache a parte dentro da janela, e as páginas 2+ (fora
            // da tela até deslizar) apareciam vazias.
            _strip.Children.Add(new Grid { Width = width, Children = { grid } });
        }

        _stripX.BeginAnimation(TranslateTransform.XProperty, null);
        _stripX.X = -_page * width;
        BuildDots();
    }

    private FrameworkElement Cell(AppEntry app, double icon, double cellW)
    {
        var img = new Image
        {
            Width = icon,
            Height = icon,
            Source = _icons.TryGetApp(app),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        _images[app.ParsingName] = img;

        var label = new TextBlock
        {
            Text = app.Name,
            Foreground = Brushes.White,
            FontSize = 12.5,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = cellW - 12,
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var panel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            Children = { img, label },
            ToolTip = app.Name,
        };
        panel.MouseLeftButtonDown += (_, e) =>
        {
            img.Opacity = 0.6; // escurece ao pressionar, como no macOS
            e.Handled = true;
        };
        panel.MouseLeave += (_, _) => img.Opacity = 1;
        panel.MouseLeftButtonUp += (_, e) =>
        {
            img.Opacity = 1;
            e.Handled = true;
            Launch(app);
        };
        panel.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(app, panel);
        };
        return panel;
    }

    private void Launch(AppEntry app)
    {
        AppLauncher.StartShell(app.LaunchPath);
        HideAnimated();
    }

    private void ShowMenu(AppEntry app, FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem { Header = "Abrir" }.OnClick(() => Launch(app)));
        menu.Items.Add(new Separator());
        bool pinned = _isPinned(app);
        menu.Items.Add(new MenuItem { Header = "Manter no Dock", IsChecked = pinned }.OnClick(() => _setPinned(app, !pinned)));
        if (app.TargetPath != null && File.Exists(app.TargetPath))
            menu.Items.Add(new MenuItem { Header = "Mostrar no Explorador" }.OnClick(() => AppLauncher.ShowInExplorer(app.TargetPath)));
        _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            Activate();
        };
        menu.IsOpen = true;
    }

    private void BuildDots()
    {
        _dots.Children.Clear();
        _dots.Visibility = _pageCount > 1 ? Visibility.Visible : Visibility.Hidden;
        for (int i = 0; i < _pageCount; i++)
        {
            int index = i;
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Margin = new Thickness(5, 0, 5, 0),
                Fill = new SolidColorBrush(i == _page ? Colors.White : Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)),
                Cursor = Cursors.Hand,
            };
            dot.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                GoTo(index);
            };
            _dots.Children.Add(dot);
        }
    }

    internal int BenchPageCount => _pageCount;
    internal void BenchGoTo(int page) => GoTo(page);

    private void GoTo(int page)
    {
        page = Math.Clamp(page, 0, _pageCount - 1);
        if (page == _page) return;
        _page = page;
        var anim = new DoubleAnimation(-_page * Width, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        _stripX.BeginAnimation(TranslateTransform.XProperty, anim);
        for (int i = 0; i < _dots.Children.Count; i++)
            ((Ellipse)_dots.Children[i]).Fill = new SolidColorBrush(i == _page ? Colors.White : Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF));
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if ((DateTime.UtcNow - _lastWheel).TotalMilliseconds < 300) return;
        _lastWheel = DateTime.UtcNow;
        GoTo(_page + (e.Delta < 0 ? 1 : -1));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (_search.Text.Length > 0) _search.Text = string.Empty;
                else HideAnimated();
                e.Handled = true;
                break;
            case Key.Right when _search.Text.Length == 0:
            case Key.PageDown:
                GoTo(_page + 1);
                e.Handled = true;
                break;
            case Key.Left when _search.Text.Length == 0:
            case Key.PageUp:
                GoTo(_page - 1);
                e.Handled = true;
                break;
            case Key.Enter:
                var first = Filtered().FirstOrDefault();
                if (first != null && _search.Text.Length > 0) Launch(first);
                e.Handled = true;
                break;
        }
    }

    private void AnimateIn()
    {
        // A cena (papel de parede desfocado + grade) aparece sobre a foto da tela: mesmo efeito do
        // fade do macOS, sem janela transparente.
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var d = TimeSpan.FromMilliseconds(220);
        _scene.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
        _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.08, 1, d) { EasingFunction = ease });
        _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.08, 1, d) { EasingFunction = ease });
    }

    public void HideAnimated()
    {
        if (_hiding || !IsVisible) return;
        _hiding = true;
        var d = TimeSpan.FromMilliseconds(150);
        var fade = new DoubleAnimation(1, 0, d);
        fade.Completed += (_, _) =>
        {
            Hide();
            _snapshot.Source = null; // libera ~8 MB da foto
            _hiding = false;
        };
        _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.06, d));
        _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.06, d));
        _scene.BeginAnimation(OpacityProperty, fade);
    }

    private static bool IsInside(DependencyObject? node, DependencyObject ancestor)
    {
        while (node != null)
        {
            if (node == ancestor) return true;
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return false;
    }
}

internal static class MenuItemExtensions
{
    public static MenuItem OnClick(this MenuItem item, Action action)
    {
        item.Click += (_, _) => action();
        return item;
    }
}

/// <summary>Executa código COM do shell numa thread STA de segundo plano.</summary>
internal static class StaThread
{
    public static Task<T> Run<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>();
        var t = new Thread(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }
}
