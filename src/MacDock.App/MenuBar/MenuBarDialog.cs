using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacDock.App.MenuBar;

/// <summary>
/// Caixa de diálogo pequena no estilo do macOS (logo, título, texto, botões à direita). Usada no
/// "Sobre o MacDock" e na confirmação de Suspender, Reiniciar e Desligar (padrão = Cancelar).
/// </summary>
internal sealed class MenuBarDialog : Window
{
    private bool _result;

    private MenuBarDialog(string title, string message, string? confirmText, string cancelText, bool dark)
    {
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var fg = Brush(dark ? "#F2FFFFFF" : "#E6000000");
        var sub = Brush(dark ? "#B3FFFFFF" : "#99000000");
        var panel = new Border
        {
            Margin = new Thickness(18, 12, 18, 24),
            Padding = new Thickness(20, 18, 20, 16),
            Width = 300,
            CornerRadius = new CornerRadius(12),
            Background = Brush(dark ? "#FF2B2B2D" : "#FFF4F4F6"),
            BorderBrush = Brush(dark ? "#2EFFFFFF" : "#26000000"),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = 0.45 },
        };

        var stack = new StackPanel();
        stack.Children.Add(new Image
        {
            Source = AppIcon.Frame(64),
            Width = 56,
            Height = 56,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10),
        });
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 12,
            Foreground = sub,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 16),
        });

        var buttons = new UniformGrid { Columns = confirmText == null ? 1 : 2 };
        var cancel = MakeButton(cancelText, primary: confirmText == null, dark);
        cancel.Click += (_, _) => Finish(false);
        cancel.IsCancel = true;
        if (confirmText != null)
        {
            buttons.Children.Add(cancel);
            var ok = MakeButton(confirmText, primary: true, dark);
            ok.Margin = new Thickness(8, 0, 0, 0);
            ok.Click += (_, _) => Finish(true);
            buttons.Children.Add(ok);
        }
        else
        {
            buttons.Children.Add(cancel);
        }
        stack.Children.Add(buttons);
        panel.Child = stack;
        Content = panel;

        // Padrão seguro: Enter e Esc cancelam; confirmar exige clique no botão.
        Loaded += (_, _) => cancel.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape) Finish(false);
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
    }

    private void Finish(bool result)
    {
        _result = result;
        Close();
    }

    private static Button MakeButton(string text, bool primary, bool dark)
    {
        var bg = primary ? Brush("#FF1D63D8") : Brush(dark ? "#33FFFFFF" : "#1A000000");
        var fg = primary ? Brushes.White : Brush(dark ? "#F2FFFFFF" : "#E6000000");
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.BackgroundProperty, bg);
        border.SetValue(Border.PaddingProperty, new Thickness(10, 4, 10, 5));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;
        return new Button { Content = text, Foreground = fg, Template = template, Cursor = Cursors.Hand };
    }

    private static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    /// <summary>Pergunta e devolve true só se o usuário clicar em <paramref name="confirmText"/>.</summary>
    public static bool Confirm(string title, string message, string confirmText, bool dark)
    {
        var d = new MenuBarDialog(title, message, confirmText, "Cancelar", dark);
        d.ShowDialog();
        return d._result;
    }

    public static void Info(string title, string message, bool dark)
    {
        var d = new MenuBarDialog(title, message, null, "OK", dark);
        d.ShowDialog();
    }

    /// <summary>
    /// Diagnóstico (--teste-menubar): mostra a confirmação e fecha sozinha como "Cancelar" depois de
    /// <paramref name="after"/>. Nunca executa a ação.
    /// </summary>
    public static void PreviewAndCancel(string title, string message, string confirmText, bool dark, TimeSpan after)
    {
        var d = new MenuBarDialog(title, message, confirmText, "Cancelar", dark);
        var t = new DispatcherTimer { Interval = after };
        t.Tick += (_, _) =>
        {
            t.Stop();
            d.Finish(false);
        };
        t.Start();
        d.Show();
    }
}
