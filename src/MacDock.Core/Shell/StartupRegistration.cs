using Microsoft.Win32;

namespace MacDock.Core.Shell;

/// <summary>Inicia com o Windows via HKCU\Software\Microsoft\Windows\CurrentVersion\Run (só a conta do usuário).</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "MacDock";

    /// <summary>Pasta de instalação por usuário (dotnet publish), sem precisar de administrador.</summary>
    public static string InstallFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MacDock");

    /// <summary>Executáveis de build (bin\Debug, bin\Release) não são registrados, para não prender a pasta do projeto.</summary>
    public static bool IsInstalledPath(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        string normalized = exePath.Replace('/', '\\');
        return !normalized.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)
            && !normalized.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase);
    }

    public static string CommandFor(string exePath) => "\"" + exePath + "\"";

    public static string? GetRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) as string;
    }

    public static void Register(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, CommandFor(exePath));
    }

    public static void Unregister()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
