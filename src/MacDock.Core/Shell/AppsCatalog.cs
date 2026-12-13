using System.Globalization;
using System.Runtime.InteropServices;
using MacDock.Core.Native;
using MacDock.Core.Settings;

namespace MacDock.Core.Shell;

/// <summary>Um app instalado, como aparece em shell:AppsFolder (a lista "Todos os apps" do Iniciar).</summary>
public sealed record AppEntry(string Name, string ParsingName, string? Aumid, string? TargetPath)
{
    public string LaunchPath => "shell:AppsFolder\\" + ParsingName;

    public PinnedApp ToPinned() => new()
    {
        Name = Name,
        LaunchPath = LaunchPath,
        Aumid = Aumid ?? ParsingName,
        ExePath = TargetPath != null && TargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? TargetPath : null,
    };
}

/// <summary>Lista os apps instalados (Win32 e Store) pela pasta virtual shell:AppsFolder.</summary>
public static class AppsCatalog
{
    private static readonly Guid BHID_EnumItems = new("94F60519-2850-4924-AA5A-D15E84868039");
    private static readonly Guid IID_IEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    private static readonly PROPERTYKEY PKEY_Link_TargetParsingPath = new(new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);
    private const int SIGDN_PARENTRELATIVEPARSING = unchecked((int)0x80018001);

    private static readonly string[] HiddenWords =
    {
        "uninstall", "desinstalar", "unins", "readme", "leia-me", "help", "ajuda", "documentation", "documentação",
    };

    private static readonly string[] HiddenExtensions = { ".url", ".chm", ".txt", ".pdf", ".htm", ".html", ".rtf", ".ini" };

    /// <summary>Filtra desinstaladores, documentos e links da web, como o Launchpad mostra só apps.</summary>
    public static bool IsLaunchable(AppEntry e)
    {
        if (string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.ParsingName)) return false;
        string name = e.Name.ToLowerInvariant();
        if (HiddenWords.Any(w => name.Contains(w))) return false;
        if (e.ParsingName.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;

        string? target = e.TargetPath ?? (e.ParsingName.Contains('\\') ? e.ParsingName : null);
        if (target != null)
        {
            string file = Path.GetFileName(target).ToLowerInvariant();
            if (file.StartsWith("unins")) return false;
            if (HiddenExtensions.Any(x => file.EndsWith(x))) return false;
        }
        return true;
    }

    public static List<AppEntry> Sort(IEnumerable<AppEntry> apps)
    {
        var cmp = StringComparer.Create(new CultureInfo("pt-BR"), ignoreCase: true);
        return apps
            .GroupBy(a => a.ParsingName, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(a => a.Name, cmp)
            .ToList();
    }

    /// <summary>Enumera shell:AppsFolder. Precisa de uma thread STA.</summary>
    public static List<AppEntry> Enumerate()
    {
        var result = new List<AppEntry>();
        Guid iidItem = Shell32.IID_IShellItem;
        if (Shell32.SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iidItem, out object? folderObj) != 0 ||
            folderObj is not IShellItem folder)
            return result;

        IntPtr enumPtr = IntPtr.Zero;
        try
        {
            Guid bhid = BHID_EnumItems, iid = IID_IEnumShellItems;
            if (folder.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out enumPtr) != 0 || enumPtr == IntPtr.Zero) return result;
            var en = (IEnumShellItems)Marshal.GetObjectForIUnknown(enumPtr);
            while (en.Next(1, out IShellItem2? item, out uint fetched) == 0 && fetched == 1 && item != null)
            {
                try
                {
                    var entry = Read(item);
                    if (entry != null && IsLaunchable(entry)) result.Add(entry);
                }
                catch (COMException)
                {
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
            Marshal.ReleaseComObject(en);
        }
        finally
        {
            if (enumPtr != IntPtr.Zero) Marshal.Release(enumPtr);
            Marshal.ReleaseComObject(folder);
        }
        return Sort(result);
    }

    private static AppEntry? Read(IShellItem2 item)
    {
        string? name = GetName(item, Shell32.SIGDN_NORMALDISPLAY);
        string? parsing = GetName(item, SIGDN_PARENTRELATIVEPARSING);
        if (name == null || parsing == null) return null;

        string? aumid = null, target = null;
        Guid iid = Shell32.IID_IPropertyStore;
        if (item.GetPropertyStore(0, ref iid, out object? storeObj) == 0 && storeObj is IPropertyStore store)
        {
            try
            {
                aumid = PropertyStoreHelper.GetString(store, PROPERTYKEY.AppUserModelId);
                target = PropertyStoreHelper.GetString(store, PKEY_Link_TargetParsingPath);
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        return new AppEntry(name, parsing, string.IsNullOrWhiteSpace(aumid) ? null : aumid, string.IsNullOrWhiteSpace(target) ? null : target);
    }

    private static string? GetName(IShellItem2 item, int sigdn)
    {
        if (item.GetDisplayName(sigdn, out IntPtr psz) != 0 || psz == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(psz);
        }
        finally
        {
            Marshal.FreeCoTaskMem(psz);
        }
    }
}
