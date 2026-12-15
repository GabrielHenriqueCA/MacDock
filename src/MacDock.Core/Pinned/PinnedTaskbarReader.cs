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

    /// <summary>
    /// Fixados na ORDEM real da barra (Taskband\Favorites), incluindo apps da Store. Atalhos da pasta
    /// que o blob não cita vão para o fim. Sem blob legível, cai na pasta de .lnk e avisa em
    /// <paramref name="warn"/>.
    /// </summary>
    public static List<PinnedApp> Read(string? folder = null, Action<string>? warn = null)
    {
        folder ??= DefaultFolder;
        var ordered = ReadTaskband(out string? problem);
        if (ordered is null)
        {
            warn?.Invoke("Taskband\\Favorites ilegível (" + problem + "); usando a pasta de atalhos, sem a ordem da barra.");
            return ReadFolder(folder);
        }
        foreach (var app in ReadFolder(folder))
            if (!ordered.Any(o => TaskbandFavorites.SameApp(o, app))) ordered.Add(app);
        return ordered;
    }

    /// <summary>Lê o valor binário Favorites (só leitura). Null se não existir.</summary>
    public static byte[]? ReadFavoritesBlob()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(TaskbandFavorites.RegistryKeyPath, writable: false);
            return key?.GetValue(TaskbandFavorites.ValueName) as byte[];
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Fixados na ordem do Taskband, resolvidos pelo shell; null se o blob faltar ou não passar no parse.</summary>
    public static List<PinnedApp>? ReadTaskband(out string? problem)
    {
        byte[]? blob = ReadFavoritesBlob();
        problem = blob is null ? "valor ausente" : blob.Length == 0 ? "valor vazio" : null;
        if (problem != null) return null;
        var list = TaskbandFavorites.Build(blob, ResolvePidl, ReadOne);
        if (list is null) problem = "formato inesperado";
        return list;
    }

    /// <summary>Traduz um PIDL absoluto pelo shell (SIGDN_DESKTOPABSOLUTEPARSING e nome de exibição).</summary>
    public static ResolvedPidl? ResolvePidl(byte[] pidl)
    {
        string? parsing = Shell32Pidl.GetName(pidl, Shell32Pidl.SIGDN_DESKTOPABSOLUTEPARSING);
        if (string.IsNullOrWhiteSpace(parsing)) return null;
        return new ResolvedPidl(parsing, Shell32Pidl.GetName(pidl, Shell32Pidl.SIGDN_NORMALDISPLAY));
    }

    /// <summary>Método antigo: só os .lnk da pasta User Pinned\TaskBar, em ordem alfabética.</summary>
    public static List<PinnedApp> ReadFolder(string? folder = null)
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
