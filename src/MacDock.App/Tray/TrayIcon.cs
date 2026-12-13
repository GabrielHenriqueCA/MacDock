using MacDock.Core.Settings;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace MacDock.App.Tray;

/// <summary>Ícone do MacDock na área de notificação.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Drawing.Icon _image;

    public TrayIcon(DockSettings settings, Func<bool> onToggleMagnification, Action onExit)
    {
        _image = CreateIcon();
        var menu = new Forms.ContextMenuStrip();

        var config = new Forms.ToolStripMenuItem("Configurações…");
        config.Click += (_, _) => System.Windows.MessageBox.Show(
            "A tela de configurações chega numa próxima versão.\n\n" +
            $"Por enquanto, edite o arquivo:\n{SettingsStore.DefaultPath}\ne reinicie o MacDock.",
            "MacDock", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);

        var magnify = new Forms.ToolStripMenuItem("Ampliação dos ícones") { Checked = settings.Magnification };
        magnify.Click += (_, _) => magnify.Checked = onToggleMagnification();

        var exit = new Forms.ToolStripMenuItem("Sair do MacDock");
        exit.Click += (_, _) => onExit();

        menu.Items.Add(config);
        menu.Items.Add(magnify);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exit);

        _icon = new Forms.NotifyIcon
        {
            Icon = _image,
            Text = "MacDock",
            ContextMenuStrip = menu,
            Visible = true,
        };
    }

    /// <summary>Desenha um ícone simples: placa arredondada com três "ícones" de dock.</summary>
    private static Drawing.Icon CreateIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            using var path = new Drawing.Drawing2D.GraphicsPath();
            var r = new Drawing.Rectangle(1, 17, 30, 13);
            int d = 8;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            using var panel = new Drawing.SolidBrush(Drawing.Color.FromArgb(220, 230, 230, 235));
            g.FillPath(panel, path);
            Drawing.Color[] colors = { Drawing.Color.FromArgb(255, 10, 132, 255), Drawing.Color.FromArgb(255, 48, 209, 88), Drawing.Color.FromArgb(255, 255, 159, 10) };
            for (int i = 0; i < 3; i++)
            {
                using var b = new Drawing.SolidBrush(colors[i]);
                g.FillEllipse(b, 4 + i * 9, 8 + (i == 1 ? -4 : 0), 8, 8 + (i == 1 ? 4 : 0));
            }
        }
        IntPtr h = bmp.GetHicon();
        return Drawing.Icon.FromHandle(h);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }
}
