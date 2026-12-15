using MacDock.Core.Settings;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace MacDock.App.Tray;

/// <summary>Opção liga/desliga do menu da bandeja.</summary>
internal sealed record TrayToggle(string Label, Func<bool> Get, Action<bool> Set);

/// <summary>Ícone do MacDock na área de notificação.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Drawing.Icon _image;

    public TrayIcon(IEnumerable<TrayToggle> toggles, Action onExit, Action onUninstall)
    {
        _image = AppIcon.ForTray();
        var menu = new Forms.ContextMenuStrip();

        var config = new Forms.ToolStripMenuItem("Configurações…");
        config.Click += (_, _) => ShowSettings();
        menu.Items.Add(config);
        menu.Items.Add(new Forms.ToolStripSeparator());

        foreach (var t in toggles)
        {
            var item = new Forms.ToolStripMenuItem(t.Label) { Checked = t.Get() };
            item.Click += (_, _) =>
            {
                t.Set(!t.Get());
                item.Checked = t.Get();
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        var uninstall = new Forms.ToolStripMenuItem("Desinstalar o MacDock");
        uninstall.Click += (_, _) => onUninstall();
        menu.Items.Add(uninstall);
        var exit = new Forms.ToolStripMenuItem("Sair do MacDock");
        exit.Click += (_, _) => onExit();
        menu.Items.Add(exit);

        _icon = new Forms.NotifyIcon
        {
            Icon = _image,
            Text = "MacDock",
            ContextMenuStrip = menu,
            Visible = true,
        };
    }

    /// <summary>"Configurações…" (também usado pelo menu do logo na barra de menu).</summary>
    public static void ShowSettings() => System.Windows.MessageBox.Show(
        "A tela de configurações chega numa próxima versão.\n\n" +
        $"Por enquanto, use as opções do menu da bandeja ou edite:\n{SettingsStore.DefaultPath}\ne reinicie o MacDock.",
        "MacDock", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }
}
