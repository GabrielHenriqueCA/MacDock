using System.Diagnostics;
using MacDock.Core.Icons;
using MacDock.Core.Native;

namespace MacDock.Core.Windows;

public sealed record WindowInfo(IntPtr Handle, string Title, bool IsMinimized, uint ProcessId);

/// <summary>Janelas de um mesmo app (mesmo AUMID ou executável), em ordem Z (mais recente primeiro).</summary>
public sealed class AppGroup
{
    public AppGroup(string key, AppIdentity identity, bool isPackaged, string displayName)
    {
        Key = key;
        Identity = identity;
        IsPackaged = isPackaged;
        DisplayName = displayName;
    }

    public string Key { get; }
    public AppIdentity Identity { get; }
    public bool IsPackaged { get; }
    public string DisplayName { get; }
    public List<WindowInfo> Windows { get; } = new();
}

public static class WindowEnumerator
{
    /// <summary>Lista as janelas de nível superior visíveis, em ordem Z (EnumWindows).</summary>
    public static List<WindowCandidate> EnumerateVisible()
    {
        var list = new List<WindowCandidate>();
        User32.EnumWindowsProc proc = (hwnd, _) =>
        {
            if (User32.IsWindowVisible(hwnd)) list.Add(Describe(hwnd));
            return true;
        };
        User32.EnumWindows(proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        return list;
    }

    public static WindowCandidate Describe(IntPtr hwnd)
    {
        User32.GetWindowThreadProcessId(hwnd, out uint pid);
        return new WindowCandidate(
            hwnd,
            User32.GetWindowText(hwnd),
            User32.GetClassName(hwnd),
            User32.IsWindowVisible(hwnd),
            Dwmapi.IsCloaked(hwnd),
            User32.GetExStyle(hwnd),
            User32.GetWindow(hwnd, User32.GW_OWNER),
            pid);
    }
}

/// <summary>Enumera as janelas que apareceriam na barra e agrupa por app.</summary>
public sealed class WindowService
{
    private sealed record ProcInfo(string? ExePath, string? Aumid);

    private readonly Dictionary<uint, ProcInfo> _procCache = new();
    private readonly Dictionary<string, string> _nameCache = new(StringComparer.OrdinalIgnoreCase);

    public List<AppGroup> GetGroups(uint ownProcessId)
    {
        var groups = new List<AppGroup>();
        var seenPids = new HashSet<uint>();

        foreach (var c in WindowEnumerator.EnumerateVisible())
        {
            if (!WindowFilter.ShouldShow(c, ownProcessId)) continue;
            seenPids.Add(c.ProcessId);

            var identity = ResolveIdentity(c, out bool packaged);
            var info = new WindowInfo(c.Handle, c.Title, User32.IsIconic(c.Handle), c.ProcessId);

            AppGroup? group = null;
            foreach (var g in groups)
            {
                if (g.Identity.Matches(identity))
                {
                    group = g;
                    break;
                }
            }

            if (group is null)
            {
                group = new AppGroup(identity.Key, identity, packaged, DisplayNameFor(identity, packaged, c.Title));
                groups.Add(group);
            }

            group.Windows.Add(info);
        }

        // Evita crescer sem limite (pids são reutilizados).
        foreach (var pid in _procCache.Keys.Where(p => !seenPids.Contains(p)).ToList())
            _procCache.Remove(pid);

        return groups;
    }

    private AppIdentity ResolveIdentity(WindowCandidate c, out bool packaged)
    {
        string? aumid = ShellProperties.GetWindowAumid(c.Handle);
        var proc = GetProc(c.ProcessId);
        string? exe = proc.ExePath;
        string? procAumid = proc.Aumid;

        // Apps UWP: a janela pertence ao ApplicationFrameHost; o app real está na CoreWindow filha.
        if (AppIdentity.IsHostExecutable(exe))
        {
            uint childPid = FindCoreWindowProcess(c.Handle, c.ProcessId);
            if (childPid != 0)
            {
                var child = GetProc(childPid);
                exe = child.ExePath ?? exe;
                procAumid = child.Aumid ?? procAumid;
            }
        }

        aumid ??= procAumid;
        packaged = procAumid != null;
        return new AppIdentity(aumid, exe);
    }

    private static uint FindCoreWindowProcess(IntPtr frame, uint framePid)
    {
        uint found = 0;
        User32.EnumWindowsProc proc = (child, _) =>
        {
            User32.GetWindowThreadProcessId(child, out uint pid);
            if (pid != framePid && User32.GetClassName(child) == "Windows.UI.Core.CoreWindow")
            {
                found = pid;
                return false;
            }
            return true;
        };
        User32.EnumChildWindows(frame, proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        return found;
    }

    private ProcInfo GetProc(uint pid)
    {
        if (_procCache.TryGetValue(pid, out var info)) return info;
        info = new ProcInfo(Kernel32.GetProcessPath(pid), Kernel32.GetProcessAumid(pid));
        _procCache[pid] = info;
        return info;
    }

    private string DisplayNameFor(AppIdentity id, bool packaged, string windowTitle)
    {
        string cacheKey = id.Key;
        if (_nameCache.TryGetValue(cacheKey, out var cached)) return cached;

        string? name = null;
        if (packaged && !string.IsNullOrEmpty(id.Aumid))
            name = ShellProperties.GetDisplayName("shell:AppsFolder\\" + id.Aumid);

        if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrEmpty(id.ExePath) && !packaged)
        {
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(id.ExePath);
                name = string.IsNullOrWhiteSpace(fvi.FileDescription) ? null : fvi.FileDescription.Trim();
            }
            catch (Exception)
            {
                name = null;
            }
            name ??= Path.GetFileNameWithoutExtension(id.ExePath);
        }

        if (string.IsNullOrWhiteSpace(name)) name = windowTitle;
        _nameCache[cacheKey] = name;
        return name;
    }
}
