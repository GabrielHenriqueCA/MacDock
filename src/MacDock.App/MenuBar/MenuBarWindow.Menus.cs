using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MacDock.App.Tray;
using MacDock.Core.MenuBar;
using MacDock.Core.Native;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.MenuBar;

/// <summary>
/// Menus da esquerda. O menu do app só tem Nova Janela, Ocultar e Encerrar (as mesmas ações do Dock):
/// não existe API confiável para ler os menus Arquivo/Editar de outros apps (ver README da pasta).
/// </summary>
internal sealed partial class MenuBarWindow
{
    private sealed record ActiveApp(string Name, AppGroup? Group, IReadOnlyList<IntPtr> Windows, bool IsDesktop, string? ExePath);

    private readonly WindowService _windowService = new();
    private ActiveApp? _active;
    private ContextMenu? _openMenu;

    /// <summary>Nome mostrado agora (diagnóstico).</summary>
    internal string ActiveAppName => _active?.Name ?? string.Empty;

    // ---------------- App ativo ----------------

    private void UpdateActiveApp()
    {
        if (_closed) return;
        IntPtr fg = User32.GetForegroundWindow();
        uint pid = 0;
        if (fg != IntPtr.Zero) User32.GetWindowThreadProcessId(fg, out pid);
        string cls = fg != IntPtr.Zero ? User32.GetClassName(fg) : string.Empty;

        switch (ActiveAppChooser.Classify(fg, cls, pid == _ownPid))
        {
            case ActiveAppKind.Keep:
                if (_active == null) SetActive(new ActiveApp(ActiveAppChooser.DesktopName, null, Array.Empty<IntPtr>(), true, null));
                return;
            case ActiveAppKind.Desktop:
                SetActive(new ActiveApp(ActiveAppChooser.DesktopName, null, Array.Empty<IntPtr>(), true, null));
                return;
        }

        // Mesmo agrupamento do Dock (AUMID, ApplicationFrameHost dos apps da Store, nome localizado).
        IntPtr root = User32.GetAncestor(fg, MenuBarNative.GA_ROOTOWNER);
        AppGroup? group = null;
        try
        {
            var groups = _windowService.GetGroups(_ownPid);
            group = groups.FirstOrDefault(g => g.Windows.Any(w => w.Handle == fg || w.Handle == root))
                    ?? groups.FirstOrDefault(g => g.Windows.Any(w => w.ProcessId == pid));
        }
        catch (Exception ex)
        {
            Log.Write("Barra de menu: falha ao agrupar janelas: " + ex.Message);
        }

        string? exe = group?.Identity.ExePath ?? Kernel32.GetProcessPath(pid);
        string? description = null;
        if (group == null && exe != null)
        {
            try
            {
                description = FileVersionInfo.GetVersionInfo(exe).FileDescription;
            }
            catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or IOException)
            {
                description = null;
            }
        }
        string? name = ActiveAppChooser.ChooseName(group?.DisplayName, description, exe);
        if (name == null) return; // nada confiável: mantém o anterior

        IReadOnlyList<IntPtr> windows = group != null
            ? group.Windows.Select(w => w.Handle).ToList()
            : new[] { root != IntPtr.Zero ? root : fg };
        SetActive(new ActiveApp(name, group, windows, false, exe));
    }

    private void SetActive(ActiveApp app)
    {
        _active = app;
        _appText.Text = MenuBarLayout.FitAppName(app.Name);
    }

    // ---------------- Menus ----------------

    private ContextMenu NewMenu(Border owner)
    {
        CloseOpenMenu();
        var menu = new ContextMenu
        {
            PlacementTarget = owner,
            Placement = PlacementMode.Bottom,
            HorizontalOffset = -10, // compensa a margem da sombra do painel (App.xaml)
            VerticalOffset = 0,
        };
        _menuOwner = owner;
        owner.Background = _hover;
        menu.Closed += (_, _) =>
        {
            if (_openMenu == menu) _openMenu = null;
            if (_menuOwner == owner)
            {
                _menuOwner = null;
                if (!owner.IsMouseOver) owner.Background = Brushes.Transparent;
            }
        };
        _openMenu = menu;
        return menu;
    }

    private void CloseOpenMenu()
    {
        if (_openMenu != null) _openMenu.IsOpen = false;
    }

    private void OpenLogoMenu(Border owner)
    {
        if (_openMenu != null && _menuOwner == owner)
        {
            CloseOpenMenu(); // segundo clique fecha, como no macOS
            return;
        }
        var menu = NewMenu(owner);
        menu.Items.Add(Item("Sobre o MacDock", ShowAbout));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Configurações…", TrayIcon.ShowSettings));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Bloquear", () => MenuBarNative.LockWorkStation()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Suspender…", () => PowerAction(PowerChoice.Suspend)));
        menu.Items.Add(Item("Reiniciar…", () => PowerAction(PowerChoice.Restart)));
        menu.Items.Add(Item("Desligar…", () => PowerAction(PowerChoice.Shutdown)));
        menu.IsOpen = true;
    }

    private void OpenAppMenu(Border owner)
    {
        if (_openMenu != null && _menuOwner == owner)
        {
            CloseOpenMenu();
            return;
        }
        var app = _active;
        if (app == null) return;
        var menu = NewMenu(owner);
        menu.Items.Add(new MenuItem { Header = app.Name, Style = (Style)Application.Current.FindResource("MenuHeader") });
        menu.Items.Add(Item("Nova Janela", () => NewWindow(app)));
        var hide = Item("Ocultar", () => HideApp(app));
        hide.IsEnabled = !app.IsDesktop && app.Windows.Count > 0;
        menu.Items.Add(hide);
        menu.Items.Add(new Separator());
        var quit = Item("Encerrar", () => QuitApp(app));
        quit.IsEnabled = !app.IsDesktop && app.Windows.Count > 0;
        menu.Items.Add(quit);
        menu.IsOpen = true;
    }

    private static MenuItem Item(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }

    // ---------------- Ações do app (as mesmas do menu do Dock) ----------------

    private static void NewWindow(ActiveApp app)
    {
        if (app.IsDesktop)
        {
            AppLauncher.Start("explorer.exe", null);
            return;
        }
        var g = app.Group;
        bool ok = g != null
            ? AppLauncher.LaunchNew(g.Identity.ExePath, g.Identity.Aumid, g.IsPackaged)
            : AppLauncher.LaunchNew(app.ExePath, null, false);
        if (!ok) Log.Write($"Barra de menu: Nova Janela falhou para {app.Name}.");
    }

    /// <summary>Janelas do app que podem receber Ocultar/Encerrar (nunca a área de trabalho ou a barra).</summary>
    private static IEnumerable<IntPtr> SafeWindows(ActiveApp app) =>
        app.IsDesktop ? Array.Empty<IntPtr>()
            : app.Windows.Where(h => User32.IsWindow(h) && !ActiveAppChooser.IsProtectedShellWindow(User32.GetClassName(h)));

    private static void HideApp(ActiveApp app)
    {
        foreach (var h in SafeWindows(app)) WindowActions.Minimize(h);
    }

    private static void QuitApp(ActiveApp app)
    {
        foreach (var h in SafeWindows(app)) WindowActions.Close(h);
    }

    // ---------------- Sistema ----------------

    private void ShowAbout()
    {
        var v = typeof(MenuBarWindow).Assembly.GetName().Version;
        MenuBarDialog.Info("Sobre o MacDock",
            $"Versão {v?.ToString(3)}\nDock e barra de menu estilo macOS para o Windows 11.\nLicença MIT.", _dark);
    }

    private enum PowerChoice
    {
        Suspend,
        Restart,
        Shutdown,
    }

    private static (string Title, string Message, string Confirm) PowerText(PowerChoice c) => c switch
    {
        PowerChoice.Suspend => ("Suspender o computador?", "Os apps continuam abertos e voltam ao acordar.", "Suspender"),
        PowerChoice.Restart => ("Reiniciar o computador agora?", "Salve o seu trabalho: apps abertos serão fechados.", "Reiniciar"),
        _ => ("Desligar o computador agora?", "Salve o seu trabalho: apps abertos serão fechados.", "Desligar"),
    };

    /// <summary>Suspender, Reiniciar e Desligar sempre pedem confirmação (padrão: Cancelar).</summary>
    private void PowerAction(PowerChoice choice)
    {
        var (title, message, confirm) = PowerText(choice);
        if (!MenuBarDialog.Confirm(title, message, confirm, _dark)) return;
        Log.Write($"Barra de menu: {confirm} confirmado pelo usuário.");
        switch (choice)
        {
            case PowerChoice.Suspend:
                System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
                break;
            case PowerChoice.Restart:
                AppLauncher.Start("shutdown.exe", "/r /t 0");
                break;
            case PowerChoice.Shutdown:
                AppLauncher.Start("shutdown.exe", "/s /t 0");
                break;
        }
    }

    // ---------------- Diagnóstico (--teste-menubar) ----------------

    /// <summary>
    /// MACDOCK_MB_DEMO: "logo" abre o menu do logo, "app" o menu do app, "confirmar" mostra a confirmação
    /// de Desligar e fecha sozinha como Cancelar. Nenhuma ação de energia é executada.
    /// </summary>
    internal void RunDemo(string? demo)
    {
        switch (demo?.Trim().ToLowerInvariant())
        {
            case "logo":
                OpenLogoMenu(_logoItem);
                break;
            case "app":
                OpenAppMenu(_appItem);
                break;
            case "confirmar":
                var (title, message, confirm) = PowerText(PowerChoice.Shutdown);
                MenuBarDialog.PreviewAndCancel(title, message, confirm, _dark, TimeSpan.FromSeconds(4));
                break;
        }
    }
}
