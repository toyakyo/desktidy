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
        return list;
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
