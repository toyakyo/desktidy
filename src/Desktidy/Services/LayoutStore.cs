using System.IO;
using System.Text.Json;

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
    public static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktidy", "layout.json");

    private Dictionary<string, GroupRect> _data = new();

    public LayoutStore()
    {
        try
        {
            if (File.Exists(FilePath))
                _data = JsonSerializer.Deserialize<Dictionary<string, GroupRect>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { _data = new(); }
    }

    public GroupRect? Get(string name) => _data.TryGetValue(name, out var r) ? r : null;

    public void Set(string name, GroupRect r)
    {
        _data[name] = r;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// <summary>「項目路徑 → 字串」的持久化對照表：用於手動分類覆蓋（overrides.json）與顯示名稱（aliases.json）。</summary>
public class OverrideStore
{
    private readonly string FilePath;

    private Dictionary<string, string> _data = new();

    public OverrideStore(string fileName = "overrides.json")
    {
        FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desktidy", fileName);
        try
        {
            if (File.Exists(FilePath))
                _data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { _data = new(); }
    }

    private static string Key(string path) => path.ToLowerInvariant();

    public string? Get(string path) => _data.TryGetValue(Key(path), out var g) ? g : null;

    public void Set(string path, string? group)
    {
        if (group == null) _data.Remove(Key(path)); else _data[Key(path)] = group;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
