using Desktidy.Models;
using System.IO;

namespace Desktidy.Services;

public static class DesktopScanner
{
    public static List<DesktopItem> Scan()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        var list = new List<DesktopItem>();
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
            {
                var name = System.IO.Path.GetFileName(entry);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var isDir = Directory.Exists(entry);
                string? target = null;
                if (!isDir && entry.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    target = ResolveShortcut(entry);
                list.Add(new DesktopItem
                {
                    Name = System.IO.Path.GetFileNameWithoutExtension(entry),
                    Path = entry,
                    Target = target,
                    IsFolder = isDir,
                });
            }
        }
        list.AddRange(ScanSystemIcons());
        return list;
    }

    // 桌面上的「本機 / 資源回收筒」等系統圖示不是桌面資料夾裡的檔案，需另外加入（依「桌面圖示設定」的顯示狀態）
    private static readonly (string Guid, string Fallback, bool DefaultShown)[] SystemIcons =
    {
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "本機", false),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "資源回收筒", true),
        ("{59031a47-3f72-44a7-89c5-5595fe6b30ee}", "使用者檔案", false),
        ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "網路", false),
        ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", "控制台", false),
    };

    private static IEnumerable<DesktopItem> ScanSystemIcons()
    {
        foreach (var (guid, fallback, shown) in SystemIcons)
        {
            if (!IsShownOnDesktop(guid, shown)) continue;
            var path = "::" + guid;
            yield return new DesktopItem { Name = DisplayName(path) ?? fallback, Path = path };
        }
    }

    private static bool IsShownOnDesktop(string guid, bool defaultShown)
    {
        foreach (var sub in new[] { "NewStartPanel", "ClassicStartMenu" })
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\" + sub);
                if (k?.GetValue(guid) is int v) return v == 0;
            }
            catch { }
        }
        return defaultShown;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO fi, uint size, uint flags);

    private static string? DisplayName(string path)
    {
        try
        {
            var fi = new SHFILEINFO();
            SHGetFileInfo(path, 0, ref fi, (uint)System.Runtime.InteropServices.Marshal.SizeOf<SHFILEINFO>(), 0x200 /* SHGFI_DISPLAYNAME */);
            return string.IsNullOrWhiteSpace(fi.szDisplayName) ? null : fi.szDisplayName;
        }
        catch { return null; }
    }

    // 以 IShellLinkW 讀取捷徑目標（不用 WScript.Shell，並確實釋放 COM 物件）。
    // 只讀檔案內容、不呼叫 Resolve，所以不會為了找目標去連網路磁碟。
    private static string? ResolveShortcut(string lnk)
    {
        object? obj = null;
        try
        {
            obj = new CShellLink();
            ((IPersistFile)obj).Load(lnk, 0 /* STGM_READ */);
            var sb = new System.Text.StringBuilder(1024);
            ((IShellLinkW)obj).GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            var target = sb.ToString();
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch { return null; }
        finally { if (obj != null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(obj); }
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink { }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("000214F9-0000-0000-C000-000000000046"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([System.Runtime.InteropServices.Out, System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile,
            int cch, IntPtr pfd, uint fFlags);
        // 其餘方法用不到，但 vtable 順序必須完整宣告到 GetPath 為止（GetPath 是第一個方法）
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("0000010b-0000-0000-C000-000000000046"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [System.Runtime.InteropServices.PreserveSig] int IsDirty();
        void Load([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    }
}
