using System.Windows;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace MacDock.App;

/// <summary>
/// Logo do MacDock embutido como recurso (Assets/MacDock.ico, gerado por build/Make-Icons.ps1).
/// O mesmo .ico é o ApplicationIcon do exe.
/// </summary>
internal static class AppIcon
{
    private static readonly Uri IcoUri = new("pack://application:,,,/Assets/MacDock.ico", UriKind.Absolute);

    private static Stream Open() =>
        Application.GetResourceStream(IcoUri)?.Stream ?? throw new FileNotFoundException("Recurso ausente", IcoUri.ToString());

    /// <summary>Quadro do .ico com o lado pedido (ou o menor maior que ele) para usar no WPF.</summary>
    public static BitmapSource Frame(int size)
    {
        using var s = Open();
        var decoder = new IconBitmapDecoder(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frames = decoder.Frames.OrderBy(f => f.PixelWidth).ToList();
        BitmapSource frame = frames.FirstOrDefault(f => f.PixelWidth >= size) ?? frames[^1];
        frame.Freeze();
        return frame;
    }

    /// <summary>Ícone da bandeja no tamanho pequeno do sistema (16 px a 100%, 20 a 125%, 24 a 150%...).</summary>
    public static Drawing.Icon ForTray()
    {
        using var s = Open();
        return new Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
    }
}
