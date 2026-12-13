using System.Runtime.InteropServices;
using MacDock.Core.Native;

namespace MacDock.Core.Windows;

/// <summary>Leitura de propriedades do shell (AUMID da janela, nome de exibição de itens).</summary>
public static class ShellProperties
{
    public static string? GetWindowAumid(IntPtr hwnd)
    {
        Guid iid = Shell32.IID_IPropertyStore;
        if (Shell32.SHGetPropertyStoreForWindow(hwnd, ref iid, out object? obj) != 0 || obj is not IPropertyStore store)
            return null;
        try
        {
            string? value = PropertyStoreHelper.GetString(store, PROPERTYKEY.AppUserModelId);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    public static string? GetDisplayName(string parsingName)
    {
        Guid iid = Shell32.IID_IShellItem;
        if (Shell32.SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out object? obj) != 0 || obj is not IShellItem item)
            return null;
        try
        {
            if (item.GetDisplayName(Shell32.SIGDN_NORMALDISPLAY, out IntPtr psz) != 0 || psz == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUni(psz);
            }
            finally
            {
                Marshal.FreeCoTaskMem(psz);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }
}
