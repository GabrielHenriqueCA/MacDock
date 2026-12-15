using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MacDock.Core.Native;

/// <summary>P/Invokes para resolver PIDLs (Taskband\Favorites) e observar a chave do registro.</summary>
public static class Shell32Pidl
{
    public const int SIGDN_NORMALDISPLAY = 0;
    public const int SIGDN_DESKTOPABSOLUTEPARSING = unchecked((int)0x80028000);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetNameFromIDList(IntPtr pidl, int sigdnName, out IntPtr ppszName);

    /// <summary>Nome de um ITEMIDLIST absoluto (bytes com o terminador 0x0000), ou null.</summary>
    public static string? GetName(byte[] pidl, int sigdn)
    {
        if (pidl.Length < 2) return null;
        IntPtr mem = Marshal.AllocCoTaskMem(pidl.Length);
        try
        {
            Marshal.Copy(pidl, 0, mem, pidl.Length);
            if (SHGetNameFromIDList(mem, sigdn, out IntPtr psz) != 0 || psz == IntPtr.Zero) return null;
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
            Marshal.FreeCoTaskMem(mem);
        }
    }
}

public static class Advapi32Notify
{
    public const uint REG_NOTIFY_CHANGE_NAME = 0x1;
    public const uint REG_NOTIFY_CHANGE_LAST_SET = 0x4;
    public const uint REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;

    [DllImport("advapi32.dll")]
    public static extern int RegNotifyChangeKeyValue(SafeRegistryHandle hKey, [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
        uint dwNotifyFilter, SafeWaitHandle hEvent, [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous);
}
