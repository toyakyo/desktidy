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

    private static string? ResolveShortcut(string lnk)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic sc = shell.CreateShortcut(lnk);
            string target = sc.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch { return null; }
    }
}
