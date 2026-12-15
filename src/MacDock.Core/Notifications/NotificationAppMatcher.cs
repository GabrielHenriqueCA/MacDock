using MacDock.Core.Windows;

namespace MacDock.Core.Notifications;

/// <summary>
/// Liga o app de uma notificação (AppInfo.AppUserModelId e nome) a um app do Dock.
/// Ordem: AUMID igual; AUMID de app sem pacote no formato de caminho
/// ("{GUID-da-pasta}\...\app.exe") com o mesmo nome de executável; por fim, mesmo nome exibido.
/// </summary>
public static class NotificationAppMatcher
{
    public static bool Matches(string? notificationAumid, string? notificationName, AppIdentity app, string? appName)
    {
        if (!string.IsNullOrWhiteSpace(notificationAumid))
        {
            if (!string.IsNullOrEmpty(app.Aumid) && string.Equals(notificationAumid, app.Aumid, StringComparison.OrdinalIgnoreCase))
                return true;

            string? exe = ExeFromPathAumid(notificationAumid);
            if (exe != null && !string.IsNullOrEmpty(app.ExePath) && !AppIdentity.IsHostExecutable(app.ExePath) &&
                string.Equals(exe, Path.GetFileName(app.ExePath), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return !string.IsNullOrWhiteSpace(notificationName) && !string.IsNullOrWhiteSpace(appName) &&
               string.Equals(notificationName.Trim(), appName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"{1AC14E77-...}\WindowsPowerShell\v1.0\powershell.exe" → "powershell.exe"; outros formatos → null.</summary>
    public static string? ExeFromPathAumid(string aumid)
    {
        if (!aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        int slash = Math.Max(aumid.LastIndexOf('\\'), aumid.LastIndexOf('/'));
        if (slash < 0) return null;
        string name = aumid[(slash + 1)..];
        return name.Length > 4 ? name : null;
    }
}
