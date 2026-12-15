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

        var items = new List<(Forms.ToolStripMenuItem Item, TrayToggle Toggle)>();
        foreach (var t in toggles)
        {
            var item = new Forms.ToolStripMenuItem(t.Label) { Checked = t.Get() };
            item.Click += (_, _) =>
            {
                t.Set(!t.Get());
                item.Checked = t.Get();
                Settings.SettingsWindow.RefreshOpen(); // a tela de Configurações acompanha
            };
            menu.Items.Add(item);
            items.Add((item, t));
        }
        // A tela de Configurações também muda estas opções: relê ao abrir o menu.
        menu.Opening += (_, _) =>
        {
            foreach (var (item, t) in items) item.Checked = t.Get();
        };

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

    /// <summary>Abre a tela de Configurações; definido pelo App depois de montar o Dock.</summary>
    public static Action? OpenSettings { get; set; }

    /// <summary>"Configurações…" (também usado pelo menu do logo na barra de menu).</summary>
    public static void ShowSettings() => OpenSettings?.Invoke();

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }
}
