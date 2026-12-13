namespace MacDock.Core.Windows;

/// <summary>Identidade de um app: AUMID (quando houver) e caminho do executável.</summary>
public sealed record AppIdentity(string? Aumid, string? ExePath)
{
    /// <summary>Executáveis que hospedam vários apps; não servem para casar por caminho.</summary>
    private static readonly HashSet<string> HostExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "applicationframehost.exe",
        "wwahost.exe",
        "rundll32.exe",
        "dllhost.exe",
    };

    public string Key => !string.IsNullOrEmpty(Aumid)
        ? "aumid:" + Aumid.ToLowerInvariant()
        : "exe:" + (ExePath ?? string.Empty).ToLowerInvariant();

    public bool Matches(AppIdentity other)
    {
        if (!string.IsNullOrEmpty(Aumid) && !string.IsNullOrEmpty(other.Aumid) &&
            string.Equals(Aumid, other.Aumid, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrEmpty(ExePath) && !string.IsNullOrEmpty(other.ExePath) &&
            string.Equals(ExePath, other.ExePath, StringComparison.OrdinalIgnoreCase) &&
            !IsHostExecutable(ExePath))
            return true;

        return false;
    }

    public static bool IsHostExecutable(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        return HostExecutables.Contains(Path.GetFileName(path));
    }
}
