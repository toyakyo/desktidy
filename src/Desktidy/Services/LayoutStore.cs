using System.IO;

namespace Desktidy.Services;

/// <summary>群組的位置、大小與樣式。Opacity 為百分比 (10–100)。</summary>
public record GroupRect(
    int X, int Y, int W, int H,
    string Color = "#202428", int Opacity = 70, int IconSize = 36,
    string? Title = null,        // 群組顯示名稱（null = 使用預設）
    bool ShowNames = true,       // 是否顯示圖示名稱
    int Spacing = 2,             // 圖示間距（像素）
    bool Locked = false,         // 鎖定位置與大小
    bool Collapsed = false);     // 收合成只剩標題列

public class LayoutStore
{
    public static string FilePath => AppPaths.File("layout.json");

    private readonly Dictionary<string, GroupRect> _data;

    public LayoutStore()
    {
        _data = JsonFile.Read<Dictionary<string, GroupRect>>(FilePath) ?? new();
    }

    public GroupRect? Get(string name) => _data.TryGetValue(name, out var r) ? r : null;

    public void Set(string name, GroupRect r)
    {
        _data[name] = r;
        JsonFile.Write(FilePath, _data);
    }

    /// <summary>重設排列：刪除版面檔（含備份），下次重新自動排列。</summary>
    public static void DeleteFile()
    {
        foreach (var f in new[] { FilePath, FilePath + ".bak" })
        {
            try { if (File.Exists(f)) File.Delete(f); }
            catch (Exception ex) { Log.Warn($"刪除 {f} 失敗", ex); }
        }
    }
}

/// <summary>
/// 「桌面項目 → 字串」的持久化對照表：用於手動分類覆蓋（overrides.json）與顯示名稱（aliases.json）。
/// 鍵用「相對於桌面」的寫法（desktop:檔名 / public:檔名），桌面改由 OneDrive 同步或搬家後仍然對得上。
/// 舊版用完整路徑當鍵，讀取時會自動轉換。
/// </summary>
public class OverrideStore
{
    private readonly string _filePath;
    private readonly Dictionary<string, string> _data = new();

    public OverrideStore(string fileName = "overrides.json")
    {
        _filePath = AppPaths.File(fileName);
        var raw = JsonFile.Read<Dictionary<string, string>>(_filePath) ?? new();
        bool migrated = false;
        foreach (var (k, v) in raw)
        {
            var key = DesktopKey.Normalize(k);
            if (key != k) migrated = true;
            _data[key] = v;
        }
        if (migrated) JsonFile.Write(_filePath, _data);
    }

    public string? Get(string path) => _data.TryGetValue(DesktopKey.Of(path), out var g) ? g : null;

    public void Set(string path, string? value)
    {
        var key = DesktopKey.Of(path);
        if (value == null) _data.Remove(key); else _data[key] = value;
        JsonFile.Write(_filePath, _data);
    }

    /// <summary>目前內容的複本，可在背景執行緒安全查詢。</summary>
    public Func<string, string?> Snapshot()
    {
        var copy = new Dictionary<string, string>(_data);
        return path => copy.TryGetValue(DesktopKey.Of(path), out var g) ? g : null;
    }
}

/// <summary>把桌面項目的完整路徑轉成與桌面位置無關的鍵。</summary>
public static class DesktopKey
{
    public static string UserDesktop { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string PublicDesktop { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    /// <summary>目前桌面上某個項目的鍵。</summary>
    public static string Of(string path)
    {
        if (path.StartsWith("::", StringComparison.Ordinal)) return path.ToLowerInvariant(); // 本機、資源回收筒等系統圖示
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileName(path);
        if (SamePath(dir, UserDesktop)) return "desktop:" + name.ToLowerInvariant();
        if (SamePath(dir, PublicDesktop)) return "public:" + name.ToLowerInvariant();
        return path.ToLowerInvariant();
    }

    /// <summary>
    /// 把舊版存的鍵（小寫完整路徑）轉成新格式。除了目前的桌面路徑，也接受「上一層資料夾叫 Desktop 或與目前桌面同名」的舊路徑，
    /// 這樣桌面從 C:\Users\x\Desktop 搬到 OneDrive\Desktop 後，舊設定仍能沿用。
    /// </summary>
    public static string Normalize(string key)
    {
        if (key.StartsWith("desktop:", StringComparison.Ordinal) || key.StartsWith("public:", StringComparison.Ordinal)) return key;
        if (key.StartsWith("::", StringComparison.Ordinal)) return key.ToLowerInvariant();
        var known = Of(key);
        if (known != key.ToLowerInvariant()) return known;
        var dir = Path.GetDirectoryName(key);
        if (string.IsNullOrEmpty(dir)) return key.ToLowerInvariant();
        var folder = Path.GetFileName(dir);
        if (folder.Equals("desktop", StringComparison.OrdinalIgnoreCase) ||
            folder.Equals(Path.GetFileName(UserDesktop.TrimEnd('\\', '/')), StringComparison.OrdinalIgnoreCase))
        {
            // 公用桌面的父資料夾通常是 Public
            var parent = Path.GetFileName(Path.GetDirectoryName(dir) ?? "");
            var prefix = parent.Equals("public", StringComparison.OrdinalIgnoreCase) ? "public:" : "desktop:";
            return prefix + Path.GetFileName(key).ToLowerInvariant();
        }
        return key.ToLowerInvariant();
    }

    private static bool SamePath(string a, string b) =>
        !string.IsNullOrEmpty(b) &&
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
