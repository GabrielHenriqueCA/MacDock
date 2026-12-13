using System.Windows.Media;
using Microsoft.Win32;

namespace MacDock.App.Dock;

/// <summary>Cores do Dock conforme o tema claro/escuro do sistema.</summary>
internal sealed record DockTheme(bool IsLight, Brush PanelFill, Brush PanelBorder, Brush Dot, Brush Separator)
{
    public static bool SystemIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Configurações > Personalização > Cores > Efeitos de transparência.</summary>
    public static bool TransparencyEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int v || v != 0;
        }
        catch (System.Security.SecurityException)
        {
            return true;
        }
    }

    /// <summary>
    /// A tinta principal fica na janela de fundo (Composition); aqui só um brilho leve de vidro,
    /// que também garante alfa &gt; 0 para o painel receber o mouse.
    /// </summary>
    public static DockTheme Current()
    {
        bool light = SystemIsLight();
        return light
            ? new DockTheme(true, Freeze("#1FFFFFFF"), Freeze("#80FFFFFF"), Freeze("#CC1C1C1E"), Freeze("#33000000"))
            : new DockTheme(false, Freeze("#0FFFFFFF"), Freeze("#3DFFFFFF"), Freeze("#E6FFFFFF"), Freeze("#40FFFFFF"));
    }

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
