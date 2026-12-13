using MacDock.Core.Shell;

namespace MacDock.Core.Setup;

/// <summary>O que o MacDock.exe faz ao abrir.</summary>
public enum StartupAction
{
    /// <summary>Abre o Dock normalmente (cópia instalada, build de desenvolvimento ou flag de teste).</summary>
    RunDock,
    /// <summary>Exe baixado (fora da pasta de instalação): oferece instalar.</summary>
    OfferInstall,
    /// <summary><c>--desinstalar</c>.</summary>
    Uninstall,
}

/// <summary>
/// Parte pura do instalador de dois cliques: caminhos, decisão de instalar e comandos.
/// Tudo por usuário (HKCU e pastas do perfil), sem administrador.
/// </summary>
public static class InstallPlan
{
    public const string UninstallFlag = "--desinstalar";
    public const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock";
    public const string Publisher = "MacDock contributors";
    public const string ExeName = "MacDock.exe";
    public const string ShortcutName = "MacDock.lnk";
    /// <summary>Evento nomeado que pede para a instância em execução sair de forma limpa (devolve a barra).</summary>
    public const string QuitEventName = @"Local\MacDock.Quit";

    public static string InstallFolder => StartupRegistration.InstallFolder;
    public static string InstalledExe => Path.Combine(InstallFolder, ExeName);
    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutName);

    /// <summary>Configurações (%APPDATA%\MacDock) e cache/ícones (%LOCALAPPDATA%\MacDock).</summary>
    public static IReadOnlyList<string> DataFolders => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock"),
    };

    /// <summary>Flags de diagnóstico que nunca disparam instalação.</summary>
    public static bool IsDiagnosticFlag(string arg) =>
        arg.StartsWith("--teste-", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("--listar-apps", StringComparison.OrdinalIgnoreCase);

    public static StartupAction Decide(string? exePath, IReadOnlyList<string> args, string installFolder)
    {
        if (args.Any(a => a.Equals(UninstallFlag, StringComparison.OrdinalIgnoreCase))) return StartupAction.Uninstall;
        if (args.Any(IsDiagnosticFlag)) return StartupAction.RunDock;
        if (string.IsNullOrWhiteSpace(exePath)) return StartupAction.RunDock;
        if (!StartupRegistration.IsInstalledPath(exePath)) return StartupAction.RunDock; // bin\ ou obj\
        string? dir = Path.GetDirectoryName(Normalize(exePath));
        if (dir != null && SamePath(dir, installFolder)) return StartupAction.RunDock;
        return StartupAction.OfferInstall;
    }

    public static string UninstallString(string installedExe) => "\"" + installedExe + "\" " + UninstallFlag;

    /// <summary>"1.0.0.0" → "1.0.0"; informativa "1.0.0+abc" → "1.0.0".</summary>
    public static string DisplayVersion(string? informational, Version? version)
    {
        if (!string.IsNullOrWhiteSpace(informational))
        {
            int plus = informational.IndexOf('+');
            return plus > 0 ? informational[..plus] : informational;
        }
        if (version == null) return "0.0.0";
        return version.Build >= 0 ? $"{version.Major}.{version.Minor}.{version.Build}" : $"{version.Major}.{version.Minor}";
    }

    /// <summary>EstimatedSize do registro é em KB.</summary>
    public static int EstimatedSizeKb(long bytes) => (int)Math.Min(int.MaxValue, Math.Max(1, (bytes + 1023) / 1024));

    /// <summary>
    /// Restos de uma instalação antiga (publish com várias dlls) que atrapalhariam o exe único.
    /// Só nomes de build do .NET; scripts e outros arquivos ficam.
    /// </summary>
    public static bool IsLegacyLeftover(string fileName)
    {
        string n = Path.GetFileName(fileName);
        if (n.Equals(ExeName, StringComparison.OrdinalIgnoreCase)) return false;
        return n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || n.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
            || n.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
            || n.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Só aceita apagar a pasta se ela for exatamente a pasta de instalação (…\Programs\MacDock),
    /// com caminho absoluto e sem aspas (o caminho vai para uma linha de comando do cmd).
    /// </summary>
    public static bool IsSafeFolderToRemove(string folder, string installFolder)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(installFolder)) return false;
        if (folder.IndexOfAny(new[] { '"', '%', '&', '|', '<', '>', '^', '\r', '\n' }) >= 0) return false;
        if (!Path.IsPathFullyQualified(folder) || !Path.IsPathFullyQualified(installFolder)) return false;
        string f = Normalize(folder), i = Normalize(installFolder);
        if (!SamePath(f, i)) return false;
        return f.EndsWith(@"\Programs\MacDock", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Argumentos do cmd que esperam ~3 s (o exe precisa ter saído) e apagam a pasta.
    /// ping em vez de timeout: timeout falha sem console de entrada.
    /// </summary>
    public static string RemoveFolderCommand(string folder, string installFolder)
    {
        if (!IsSafeFolderToRemove(folder, installFolder))
            throw new ArgumentException("Pasta recusada: não é a pasta de instalação do MacDock.", nameof(folder));
        string f = Normalize(folder);
        return $"/d /c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{f}\"";
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path.Replace('/', '\\')).TrimEnd('\\');

    private static bool SamePath(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
}
