using System.Diagnostics;
using System.Runtime.InteropServices;
using MacDock.Core.Native;
using MacDock.Core.Settings;

namespace MacDock.Core.Shell;

public static class RecycleBinService
{
    public static bool IsEmpty()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return Shell32.SHQueryRecycleBinW(null, ref info) != 0 || info.i64NumItems == 0;
    }

    public static void Open() => AppLauncher.StartShell("shell:RecycleBinFolder");

    /// <summary>Esvazia com a confirmação padrão do Windows.</summary>
    public static void Empty(IntPtr owner) => Shell32.SHEmptyRecycleBinW(owner, null, 0);
}

public static class AppLauncher
{
    /// <summary>Abre um app fixado (.lnk, .exe ou "shell:AppsFolder\AUMID").</summary>
    public static bool Launch(PinnedApp app)
    {
        if (app.LaunchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return StartShell(app.LaunchPath);
        return Start(app.LaunchPath, app.Arguments);
    }

    /// <summary>Nova instância de um app em execução não fixado.</summary>
    public static bool LaunchNew(string? exePath, string? aumid, bool packaged)
    {
        if (packaged && !string.IsNullOrEmpty(aumid)) return StartShell("shell:AppsFolder\\" + aumid);
        if (!string.IsNullOrEmpty(exePath)) return Start(exePath, null);
        if (!string.IsNullOrEmpty(aumid)) return StartShell("shell:AppsFolder\\" + aumid);
        return false;
    }

    public static bool StartShell(string shellPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", shellPath) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public static bool Start(string path, string? args)
    {
        try
        {
            var psi = new ProcessStartInfo(path) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(args)) psi.Arguments = args;
            Process.Start(psi);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }

    public static void ShowInExplorer(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
