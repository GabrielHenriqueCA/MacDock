namespace MacDock.Core.MenuBar;

/// <summary>O que a barra faz quando a janela da frente muda.</summary>
public enum ActiveAppKind
{
    /// <summary>Mantém o app anterior (menu do próprio MacDock, menu Iniciar, Alt+Tab, bandeja).</summary>
    Keep,

    /// <summary>Área de trabalho em foco: mostra o Explorador, como o Finder no macOS.</summary>
    Desktop,

    /// <summary>App normal: mostra o nome dele.</summary>
    App,
}

/// <summary>Escolha do app ativo da barra de menu (regra pura, sem chamadas ao sistema).</summary>
public static class ActiveAppChooser
{
    public const string DesktopName = "Explorador de Arquivos";

    private static readonly HashSet<string> DesktopClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW",
    };

    /// <summary>Janelas passageiras do shell: ganhar o foco não troca o app da barra.</summary>
    private static readonly HashSet<string> TransientShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "ForegroundStaging", "MultitaskingViewFrame", "TaskSwitcherWnd", "TaskListThumbnailWnd",
        "#32768", // menu pop-up
    };

    public static ActiveAppKind Classify(IntPtr foreground, string? className, bool isOwnProcess)
    {
        if (foreground == IntPtr.Zero || isOwnProcess) return ActiveAppKind.Keep;
        string cls = className ?? string.Empty;
        if (DesktopClasses.Contains(cls)) return ActiveAppKind.Desktop;
        if (TransientShellClasses.Contains(cls)) return ActiveAppKind.Keep;
        return ActiveAppKind.App;
    }

    /// <summary>
    /// Janelas do shell que nunca podem receber Ocultar/Encerrar (WM_CLOSE na área de trabalho abre a
    /// caixa "Desligar o Windows").
    /// </summary>
    public static bool IsProtectedShellWindow(string? className) =>
        className != null && (DesktopClasses.Contains(className) || TransientShellClasses.Contains(className));

    /// <summary>
    /// Nome exibido: o do grupo do Dock (mesmo nome que aparece no balão), senão a descrição do .exe,
    /// senão o nome do arquivo. Null quando nada serve (a barra mantém o app anterior).
    /// </summary>
    public static string? ChooseName(string? groupName, string? fileDescription, string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(groupName)) return groupName.Trim();
        if (!string.IsNullOrWhiteSpace(fileDescription)) return fileDescription.Trim();
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            string name = Path.GetFileNameWithoutExtension(exePath.Trim());
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        return null;
    }
}
