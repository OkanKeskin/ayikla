using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ayikla.Infrastructure.Actions;

/// <summary>
/// Çöp kutusu öğelerini Gezgin'in "Seçili öğeleri geri yükle" komutuyla tek seferde geri yükler (Aşama 22). Öğe başına
/// Shell.Application "undelete" çağrısı ~65 ms sürüyordu; çoklu seçimde tek kabuk işlemidir. STA iş parçacığında çağrılmalı.
/// Yalnız geri yükleme yapar: çöpten silme / boşaltma komutu hiçbir yolda çağrılmaz.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class RecycleBinShell
{
    private const int CsidlBitBucket = 10;
    private const uint ShcontfFolders = 0x20;
    private const uint ShcontfNonFolders = 0x40;
    private const uint ShgdnForParsing = 0x8000;
    private const uint CmfNormal = 0;
    private const int StrRetSize = 272; // STRRET (x64: 4 + hizalama + 260), fazlası zararsız

    private static readonly Guid ShellFolderId = new("000214E6-0000-0000-C000-000000000046");
    private static readonly Guid ContextMenuId = new("000214E4-0000-0000-C000-000000000046");

    /// <summary>Verilen <c>$R</c> yollarına karşılık gelen çöp öğelerini tek "undelete" komutuyla geri yükler.</summary>
    /// <returns>Komut çalıştırıldıysa true; öğe bulunamadıysa ya da kabuk reddettiyse false (çağıran tek tek dener).</returns>
    public static bool RestoreTogether(IReadOnlyCollection<string> recycledPaths)
    {
        var wanted = new HashSet<string>(recycledPaths, StringComparer.OrdinalIgnoreCase);
        var children = new List<IntPtr>();
        IntPtr binPidl = IntPtr.Zero, binPointer = IntPtr.Zero, menuPointer = IntPtr.Zero, menu = IntPtr.Zero, verb = IntPtr.Zero;
        IShellFolder? desktop = null, bin = null;
        IContextMenu? contextMenu = null;
        try
        {
            Marshal.ThrowExceptionForHR(SHGetDesktopFolder(out desktop));
            Marshal.ThrowExceptionForHR(SHGetSpecialFolderLocation(IntPtr.Zero, CsidlBitBucket, out binPidl));
            var shellFolderId = ShellFolderId;
            Marshal.ThrowExceptionForHR(desktop.BindToObject(binPidl, IntPtr.Zero, ref shellFolderId, out binPointer));
            bin = (IShellFolder)Marshal.GetObjectForIUnknown(binPointer);

            Marshal.ThrowExceptionForHR(bin.EnumObjects(IntPtr.Zero, ShcontfFolders | ShcontfNonFolders, out var items));
            if (items is null)
            {
                return false;
            }

            try
            {
                while (wanted.Count > 0 && items.Next(1, out var child, out var fetched) == 0 && fetched == 1)
                {
                    if (ParsingName(bin, child) is { } path && wanted.Remove(path))
                    {
                        children.Add(child);
                    }
                    else
                    {
                        Marshal.FreeCoTaskMem(child);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(items);
            }

            if (children.Count == 0)
            {
                return false;
            }

            var contextMenuId = ContextMenuId;
            if (bin.GetUIObjectOf(IntPtr.Zero, (uint)children.Count, [.. children], ref contextMenuId, IntPtr.Zero, out menuPointer) != 0)
            {
                return false;
            }

            contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown(menuPointer);
            menu = CreatePopupMenu();
            if (contextMenu.QueryContextMenu(menu, 0, 1, 0x7FFF, CmfNormal) < 0)
            {
                return false;
            }

            verb = Marshal.StringToHGlobalAnsi("undelete");
            // Pencere bastırılmaz (CMIC_MASK_FLAG_NO_UI yok): denemede bayrakla dolu özgün yoldaki dosyanın üzerine sessizce
            // yazıldı. Dolu yollar çağırandan önce elenir; arada biri yeniden oluşursa Windows sorar, üzerine yazmaz.
            var invoke = new CmInvokeCommandInfo
            {
                cbSize = Marshal.SizeOf<CmInvokeCommandInfo>(),
                lpVerb = verb,
                nShow = 1,
            };
            return contextMenu.InvokeCommand(ref invoke) == 0;
        }
        finally
        {
            foreach (var child in children)
            {
                Marshal.FreeCoTaskMem(child);
            }

            if (verb != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(verb);
            }

            if (menu != IntPtr.Zero)
            {
                DestroyMenu(menu);
            }

            if (contextMenu is not null)
            {
                Marshal.ReleaseComObject(contextMenu);
            }

            if (menuPointer != IntPtr.Zero)
            {
                Marshal.Release(menuPointer);
            }

            if (bin is not null)
            {
                Marshal.ReleaseComObject(bin);
            }

            if (binPointer != IntPtr.Zero)
            {
                Marshal.Release(binPointer);
            }

            if (binPidl != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(binPidl);
            }

            if (desktop is not null)
            {
                Marshal.ReleaseComObject(desktop);
            }
        }
    }

    /// <summary>Çöp öğesinin ayrıştırma adı: <c>C:\$Recycle.Bin\SID\$Rxxxx.ext</c>.</summary>
    private static string? ParsingName(IShellFolder folder, IntPtr child)
    {
        var strRet = Marshal.AllocCoTaskMem(StrRetSize);
        try
        {
            if (folder.GetDisplayNameOf(child, ShgdnForParsing, strRet) != 0)
            {
                return null;
            }

            return StrRetToBSTR(strRet, child, out var name) == 0 ? name : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(strRet);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CmInvokeCommandInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
    }

    [ComImport]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig]
        int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, IntPtr pchEaten, out IntPtr ppidl, IntPtr pdwAttributes);

        [PreserveSig]
        int EnumObjects(IntPtr hwnd, uint grfFlags, out IEnumIdList? ppenumIDList);

        [PreserveSig]
        int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);

        [PreserveSig]
        int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int GetAttributesOf(uint cidl, IntPtr apidl, ref uint rgfInOut);

        [PreserveSig]
        int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);

        [PreserveSig]
        int GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr pName);

        [PreserveSig]
        int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
    }

    [ComImport]
    [Guid("000214F2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumIdList
    {
        [PreserveSig]
        int Next(uint celt, out IntPtr rgelt, out uint pceltFetched);

        [PreserveSig]
        int Skip(uint celt);

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int Clone(out IEnumIdList ppenum);
    }

    [ComImport]
    [Guid("000214E4-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);

        [PreserveSig]
        int InvokeCommand(ref CmInvokeCommandInfo pici);

        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder(out IShellFolder ppshf);

    [DllImport("shell32.dll")]
    private static extern int SHGetSpecialFolderLocation(IntPtr hwndOwner, int nFolder, out IntPtr ppidl);

    [DllImport("shlwapi.dll")]
    private static extern int StrRetToBSTR(IntPtr pstr, IntPtr pidl, [MarshalAs(UnmanagedType.BStr)] out string pbstr);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);
}
