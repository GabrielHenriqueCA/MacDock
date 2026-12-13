using System.Runtime.InteropServices;
using System.Text;
using MacDock.Core.Native;
using MacDock.Core.Settings;

namespace MacDock.Core.Pinned;

public sealed record ShortcutInfo(string? TargetPath, string? Arguments, string? Aumid);

/// <summary>Lê atalhos .lnk via IShellLinkW / IPropertyStore.</summary>
public static class ShortcutReader
{
    private const uint STGM_READ = 0;

    public static ShortcutInfo? Read(string lnkPath)
    {
        Type? type = Type.GetTypeFromCLSID(Shell32.CLSID_ShellLink);
        if (type is null) return null;
        object? obj = null;
        try
        {
            obj = Activator.CreateInstance(type);
            if (obj is not IPersistFile file || file.Load(lnkPath, STGM_READ) != 0) return null;
            var link = (IShellLinkW)obj;

            var sb = new StringBuilder(1024);
            string? target = link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0) == 0 ? sb.ToString() : null;
            sb.Clear();
            string? args = link.GetArguments(sb, sb.Capacity) == 0 ? sb.ToString() : null;

            string? aumid = null;
            if (obj is IPropertyStore store)
                aumid = PropertyStoreHelper.GetString(store, PROPERTYKEY.AppUserModelId);

            return new ShortcutInfo(
                string.IsNullOrWhiteSpace(target) ? null : target,
                string.IsNullOrWhiteSpace(args) ? null : args,
                string.IsNullOrWhiteSpace(aumid) ? null : aumid);
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }
}

/// <summary>Lê os apps fixados atuais da barra de tarefas do usuário (atalhos .lnk).</summary>
public static class PinnedTaskbarReader
{
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

    private const string ExplorerAumid = "Microsoft.Windows.Explorer";

    public static List<PinnedApp> Read(string? folder = null)
    {
        folder ??= DefaultFolder;
        var result = new List<PinnedApp>();
        if (!Directory.Exists(folder)) return result;

        foreach (var lnk in Directory.EnumerateFiles(folder, "*.lnk").OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
        {
            var app = ReadOne(lnk);
            if (app != null) result.Add(app);
        }

        return result;
    }

    /// <summary>Lê um atalho fixado (.lnk) como item do Dock.</summary>
    public static PinnedApp? ReadOne(string lnk)
    {
        if (!File.Exists(lnk)) return null;
        var info = ShortcutReader.Read(lnk);
        string? exe = info?.TargetPath;
        string? aumid = info?.Aumid;

        // O atalho do Explorador aponta para um item do shell, não para um .exe.
        if (string.IsNullOrEmpty(exe) && string.Equals(aumid, ExplorerAumid, StringComparison.OrdinalIgnoreCase))
            exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        return new PinnedApp
        {
            Name = DisplayName(lnk),
            LaunchPath = lnk,
            ExePath = exe,
            Aumid = aumid,
        };
    }

    /// <summary>Nome localizado do atalho (ex.: "Explorador de Arquivos"), ou o nome do arquivo.</summary>
    public static string DisplayName(string lnkPath)
    {
        string? name = MacDock.Core.Windows.ShellProperties.GetDisplayName(lnkPath);
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(lnkPath) : name;
    }
}
