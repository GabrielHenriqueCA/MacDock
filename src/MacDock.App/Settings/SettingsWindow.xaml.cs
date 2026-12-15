using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacDock.App.Dock;
using MacDock.App.Setup;
using MacDock.Core.Settings;

namespace MacDock.App.Settings;

/// <summary>
/// Tela de Configurações: janela única (abrir de novo só traz a existente para a frente), tema
/// claro ou escuro conforme o Windows, seções Dock, Efeitos, Sistema e Sobre. Cada controle chama
/// o <see cref="SettingsHost"/>, que aplica na hora e grava o settings.json.
/// </summary>
public partial class SettingsWindow : Window
{
    private const string RepoUrl = "https://github.com/GabrielHenriqueCA/MacDock";
    private const string GlyphFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private static SettingsWindow? _open;

    /// <summary>Só para a prévia de diagnóstico: força o tema claro (MACDOCK_CFG_LIGHT=1).</summary>
    internal static bool ForceLight;

    private readonly SettingsHost _host;
    private readonly Dictionary<string, (string Title, FrameworkElement Content, RadioButton Nav)> _sections = new();
    private readonly List<Action> _reloaders = new();
    private bool _loading;
    private Border? _confirm;

    internal SettingsWindow(SettingsHost host)
    {
        InitializeComponent();
        _host = host;
        ApplyPalette(ForceLight || DockTheme.SystemIsLight());

        var logo = AppIcon.Frame(128);
        Logo.Source = logo;
        Icon = AppIcon.Frame(32);
        SideVersion.Text = "Versão " + Installer.Version;
        if (host.IsPreview) SavedHint.Text = "Prévia: nada é aplicado nem salvo.";

        AddSection("dock", "Dock", "", BuildDock());
        AddSection("efeitos", "Efeitos", "", BuildEffects());
        AddSection("sistema", "Sistema", "", BuildSystem());
        AddSection("sobre", "Sobre", "", BuildAbout());
        ShowSection("dock");

        CloseButton.Click += (_, _) => Close();
        RestoreButton.Click += (_, _) => AskRestore();
        TitleBar.MouseLeftButtonDown += DragWindow;
        Sidebar.MouseLeftButtonDown += DragWindow;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_confirm != null) CloseConfirm();
            else Close();
            e.Handled = true;
        };
        Activated += (_, _) => Reload();
        Closed += (_, _) =>
        {
            _host.Flush();
            if (_open == this) _open = null;
        };
    }

    /// <summary>Abre a janela ou, se já estiver aberta, traz para a frente.</summary>
    internal static SettingsWindow ShowSingle(SettingsHost host)
    {
        if (_open != null)
        {
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
            return _open;
        }
        _open = new SettingsWindow(host);
        _open.Show();
        _open.Activate();
        return _open;
    }

    /// <summary>Mudou algo fora da janela (bandeja): atualiza os controles se ela estiver aberta.</summary>
    internal static void RefreshOpen() => _open?.Reload();

    // ---------------- Seções ----------------

    private FrameworkElement BuildDock()
    {
        var s = _host.Settings;
        var panel = new StackPanel();
        panel.Children.Add(Card(
            SliderRow("Tamanho dos ícones", DockSettings.MinIconSize, DockSettings.MaxIconSize, 1,
                () => s.IconSize, v => _host.SetIconSize(v), v => $"{v:0} px"),
            ToggleRow("Ampliação", "Os ícones crescem sob o mouse.", () => s.Magnification, _host.SetMagnification),
            SliderRow("Escala máxima da ampliação", SettingsRules.MinMaxScale, SettingsRules.MaxMaxScale, 0.05,
                () => s.MaxScale, v => _host.SetMaxScale(v), v => v.ToString("0.00") + "×", enabled: () => s.Magnification)));
        panel.Children.Add(Card(
            ToggleRow("Mostrar o Launchpad", "Ícone da grade de apps logo no começo do Dock.", () => s.ShowLaunchpad, _host.SetShowLaunchpad),
            ToggleRow("Ocultar automaticamente", "O Dock desce quando uma janela cobre a área dele e volta ao encostar o mouse embaixo.",
                () => s.AutoHide, _host.SetAutoHide),
            ToggleRow("Reservar espaço na tela", "Janelas maximizadas param acima do Dock. Com isto ligado, ocultar automaticamente fica sem efeito.",
                () => s.ReserveScreenSpace, _host.SetReserveScreenSpace),
            ToggleRow("Seguir o mouse entre telas", "Com 2 ou mais monitores, o Dock vai para a tela em que o mouse encosta embaixo.",
                () => s.FollowMouseAcrossScreens, _host.SetFollowMouse)));
        panel.Children.Add(Card(
            ToggleRow("Limitar quadros por segundo", "Desligado, as animações usam o máximo da tela. Um limite gasta menos CPU.",
                () => s.MaxFps > 0, on => _host.SetMaxFps(on ? SettingsRules.SuggestedFps : 0)),
            SliderRow("Limite de quadros", SettingsRules.MinFps, SettingsRules.MaxFpsLimit, 1,
                () => s.MaxFps > 0 ? s.MaxFps : SettingsRules.SuggestedFps, v => _host.SetMaxFps((int)Math.Round(v)),
                v => SettingsRules.DescribeFps((int)Math.Round(v)), enabled: () => s.MaxFps > 0)));
        return panel;
    }

    private FrameworkElement BuildEffects()
    {
        var s = _host.Settings;
        var panel = new StackPanel();
        panel.Children.Add(Card(
            ToggleRow("Badges de notificação", "Mostra o número de notificações pendentes sobre o ícone do app.",
                () => s.ShowBadges, _host.SetShowBadges),
            ToggleRow("Efeito gênio ao minimizar", "A janela escorre até o ícone no Dock ao minimizar e volta ao restaurar.",
                () => s.GenieEffect, _host.SetGenieEffect)));
        return panel;
    }

    private FrameworkElement BuildSystem()
    {
        var s = _host.Settings;
        var panel = new StackPanel();
        panel.Children.Add(Card(
            ToggleRow("Esconder a barra do Windows", "A barra de tarefas some enquanto o MacDock roda e volta ao sair.",
                () => s.HideNativeTaskbar, _host.SetHideNativeTaskbar),
            ToggleRow("Iniciar com o Windows", "Abre o MacDock ao entrar na conta (só na versão instalada).",
                () => s.StartWithWindows, _host.SetStartWithWindows),
            ToggleRow("Sincronizar com os fixados da barra", "O que for fixado ou desafixado na barra pelo menu Iniciar entra ou sai do Dock.",
                () => s.SyncTaskbarPins, _host.SetSyncTaskbarPins),
            ToggleRow("Mostrar a barra de menu", "Barra no topo da tela com o app ativo, relógio e status.",
                () => s.ShowMenuBar, _host.SetShowMenuBar)));
        return panel;
    }

    private FrameworkElement BuildAbout()
    {
        var panel = new StackPanel();

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 16, 16, 14) };
        head.Children.Add(new Image { Source = AppIcon.Frame(128), Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Label("MacDock", 17, FontWeights.SemiBold));
        text.Children.Add(Sub("Versão " + Installer.Version));
        text.Children.Add(Sub("Dock estilo macOS para o Windows 11."));
        head.Children.Add(text);
        panel.Children.Add(Card(head));

        var link = new TextBlock { Margin = new Thickness(0, 2, 0, 0), FontSize = 12.5 };
        var hl = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(RepoUrl.Replace("https://", "")))
        {
            NavigateUri = new Uri(RepoUrl),
            Foreground = (Brush)FindResource("AccentText"),
            TextDecorations = null,
            Cursor = Cursors.Hand,
        };
        hl.RequestNavigate += (_, e) =>
        {
            OpenShell(e.Uri.AbsoluteUri);
            e.Handled = true;
        };
        link.Inlines.Add(hl);

        panel.Children.Add(Card(
            Row("Licença", "Código aberto sob a licença MIT.", null),
            Row("Código-fonte", null, link)));

        panel.Children.Add(Card(
            Row("Pasta de configurações", Path.GetDirectoryName(SettingsStore.DefaultPath), Btn("Abrir pasta", OpenSettingsFolder)),
            Row("Log", "Registro de diagnóstico (macdock.log).", Btn("Abrir log", OpenLog))));
        return panel;
    }

    private void AddSection(string key, string title, string glyph, FrameworkElement content)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily(GlyphFont),
            FontSize = 15,
            Width = 22,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock { Text = title, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var nav = new RadioButton { Style = (Style)FindResource("NavItem"), Content = row, GroupName = "nav" };
        nav.Checked += (_, _) => ShowSection(key);
        Nav.Children.Add(nav);
        _sections[key] = (title, content, nav);
    }

    internal void ShowSection(string key)
    {
        if (!_sections.TryGetValue(key, out var s)) return;
        if (s.Nav.IsChecked != true) s.Nav.IsChecked = true; // dispara de novo e volta aqui
        if (SectionHost.Content == s.Content) return;
        SectionTitle.Text = s.Title;
        SectionHost.Content = s.Content;
        Scroller.ScrollToTop();
    }

    internal void ScrollToEnd()
    {
        UpdateLayout();
        Scroller.ScrollToEnd();
    }

    // ---------------- Restaurar padrões ----------------

    internal void AskRestore()
    {
        if (_confirm != null) return;
        var box = new Border
        {
            Width = 380,
            Padding = new Thickness(22, 20, 22, 18),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)FindResource("CardBg"),
            BorderBrush = (Brush)FindResource("WinBorder"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.5 },
        };
        var content = new StackPanel();
        content.Children.Add(Label("Restaurar os padrões?", 15, FontWeights.SemiBold));
        var msg = Sub("Todas as opções voltam ao valor original e valem na hora. Os apps fixados no Dock continuam como estão.");
        msg.Margin = new Thickness(0, 6, 0, 16);
        content.Children.Add(msg);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Btn("Cancelar", CloseConfirm));
        var ok = Btn("Restaurar", () =>
        {
            CloseConfirm();
            _host.RestoreDefaults();
            Reload();
        });
        ok.Style = (Style)FindResource("AccentButton");
        ok.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(ok);
        content.Children.Add(buttons);
        box.Child = content;

        _confirm = new Border
        {
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)),
            Child = box,
        };
        ((Panel)((Border)Content).Child).Children.Add(_confirm);
        Grid.SetColumnSpan(_confirm, 2);
        ok.Focus();
    }

    private void CloseConfirm()
    {
        if (_confirm == null) return;
        ((Panel)((Border)Content).Child).Children.Remove(_confirm);
        _confirm = null;
    }

    // ---------------- Linhas e controles ----------------

    private Border Card(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Height = 1, Margin = new Thickness(16, 0, 0, 0), Background = (Brush)FindResource("Divider") });
            stack.Children.Add(rows[i]);
        }
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("CardBg"),
            BorderBrush = (Brush)FindResource("CardBorder"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 14),
            Child = stack,
        };
    }

    private Grid Row(string title, string? description, FrameworkElement? control)
    {
        var grid = new Grid { Margin = new Thickness(16, 11, 16, 11), MinHeight = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Label(title, 13, FontWeights.Normal));
        if (!string.IsNullOrEmpty(description))
        {
            var d = Sub(description);
            d.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(d);
        }
        grid.Children.Add(text);
        if (control != null)
        {
            control.Margin = new Thickness(18, 0, 0, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
        return grid;
    }

    private Grid ToggleRow(string title, string description, Func<bool> get, Action<bool> set)
    {
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), ToolTip = title };
        System.Windows.Automation.AutomationProperties.SetName(sw, title);
        void Load() => sw.IsChecked = get();
        Load();
        _reloaders.Add(Load);
        sw.Click += (_, _) =>
        {
            if (_loading) return;
            set(sw.IsChecked == true);
            Reload(); // outras linhas dependem desta (ex.: escala só com ampliação)
        };
        return Row(title, description, sw);
    }

    private Grid SliderRow(string title, double min, double max, double step, Func<double> get, Action<double> set,
        Func<double, string> format, Func<bool>? enabled = null)
    {
        var grid = new Grid { Margin = new Thickness(16, 11, 16, 13) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = Label(title, 13, FontWeights.Normal);
        var value = Sub(string.Empty);
        value.VerticalAlignment = VerticalAlignment.Center;
        value.FontFeatures();
        Grid.SetColumn(value, 1);
        var slider = new Slider
        {
            Style = (Style)FindResource("MacSlider"),
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            LargeChange = step * 10,
            Margin = new Thickness(0, 8, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(slider, title);
        Grid.SetRow(slider, 1);
        Grid.SetColumnSpan(slider, 2);
        grid.Children.Add(label);
        grid.Children.Add(value);
        grid.Children.Add(slider);

        void Load()
        {
            double v = get();
            slider.Value = v;
            value.Text = format(v);
            bool on = enabled?.Invoke() ?? true;
            slider.IsEnabled = on;
            label.Opacity = value.Opacity = on ? 1 : 0.45;
        }
        Load();
        _reloaders.Add(Load);
        slider.ValueChanged += (_, e) =>
        {
            if (_loading) return;
            double v = Math.Round(e.NewValue / step) * step;
            value.Text = format(v);
            set(v);
        };
        return grid;
    }

    private Button Btn(string text, Action onClick)
    {
        var b = new Button { Style = (Style)FindResource("MacButton"), Content = text };
        b.Click += (_, _) => onClick();
        return b;
    }

    private TextBlock Label(string text, double size, FontWeight weight) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = (Brush)FindResource("Text"),
        TextWrapping = TextWrapping.Wrap,
    };

    private TextBlock Sub(string? text) => new()
    {
        Text = text ?? string.Empty,
        FontSize = 12,
        Foreground = (Brush)FindResource("SubText"),
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Relê todos os controles a partir das settings (sem disparar as ações).</summary>
    private void Reload()
    {
        _loading = true;
        try
        {
            foreach (var r in _reloaders) r();
        }
        finally
        {
            _loading = false;
        }
    }

    // ---------------- Tema ----------------

    private void ApplyPalette(bool light)
    {
        void Set(string key, string hex) => Resources[key] = Freeze(hex);
        if (light)
        {
            Set("WinBg", "#FFF5F5F7");
            Set("SideBg", "#FFEAEAEE");
            Set("WinBorder", "#33000000");
            Set("CardBg", "#FFFFFFFF");
            Set("CardBorder", "#14000000");
            Set("Divider", "#14000000");
            Set("Text", "#FF1D1D1F");
            Set("SubText", "#FF6E6E73");
            Set("Accent", "#FF0A66E0");
            Set("AccentText", "#FF0A5CC8");
            Set("Track", "#26000000");
            Set("ToggleOff", "#2E000000");
            Set("Hover", "#0F000000");
            Set("ButtonBg", "#FFFFFFFF");
        }
        // Escuro: valores do XAML (mesmas cores e cantos dos menus em App.xaml).
    }

    private static SolidColorBrush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // ---------------- Ações ----------------

    private void DragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not ButtonBase) DragMove();
    }

    private static void OpenSettingsFolder()
    {
        string dir = Path.GetDirectoryName(SettingsStore.DefaultPath)!;
        Directory.CreateDirectory(dir);
        OpenShell(dir);
    }

    private static void OpenLog()
    {
        if (File.Exists(Log.FilePath)) OpenShell(Log.FilePath);
        else OpenSettingsFolder();
    }

    private static void OpenShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write("Falha ao abrir " + target + ": " + ex.Message);
        }
    }

    // ---------------- Diagnóstico (--teste-config) ----------------

    /// <summary>Salva um PNG da janela como está (inclui cantos transparentes).</summary>
    internal void SaveSnapshot(string path)
    {
        UpdateLayout();
        var root = (FrameworkElement)Content;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale) + 28, (int)Math.Ceiling(root.ActualHeight * scale) + 28,
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}

internal static class TextBlockExtensions
{
    /// <summary>Números tabulares (valor do slider não "pula" de largura).</summary>
    public static void FontFeatures(this TextBlock t) => System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
}
