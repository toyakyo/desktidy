using Desktidy.Models;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Desktidy.Services;

public class Classifier
{
    private record Cat(string Id, string Name, int Priority, string[] Keywords);

    private readonly List<Cat> _cats;
    private readonly Dictionary<string, string[]> _ext;

    /// <summary>內嵌在程式裡的預設分類檔名稱（data\categories.json 不見或格式錯誤時使用）。</summary>
    public const string EmbeddedResourceName = "Desktidy.categories.json";

    /// <summary>是否因為外部分類檔讀不到而改用內嵌預設。</summary>
    public bool UsedEmbeddedDefault { get; private set; }

    /// <summary>以分類檔的 JSON 內容建立。格式不對會拋出例外。</summary>
    public Classifier(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        _cats = root.GetProperty("categories").EnumerateArray().Select(c => new Cat(
            c.GetProperty("id").GetString()!,
            c.GetProperty("name").GetString()!,
            c.GetProperty("priority").GetInt32(),
            c.GetProperty("keywords").EnumerateArray().Select(k => Normalize(k.GetString()!)).Where(k => k.Length > 0).Distinct().ToArray()))
            .OrderBy(c => c.Priority).ToList();
        _ext = root.GetProperty("extensionFallback").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!.ToLowerInvariant()).ToArray());
    }

    /// <summary>
    /// 讀取分類檔：優先用 exe 旁邊的 data\categories.json（使用者可自行增修）；
    /// 檔案不存在或格式錯誤時記錄原因並改用內嵌的預設分類，不讓程式在啟動時當掉。
    /// </summary>
    public static Classifier Load(string jsonPath)
    {
        try
        {
            if (File.Exists(jsonPath)) return new Classifier(File.ReadAllText(jsonPath));
            Log.Warn($"找不到分類檔 {jsonPath}，改用內建預設分類");
        }
        catch (Exception ex)
        {
            Log.Error($"分類檔 {jsonPath} 讀取或格式錯誤，改用內建預設分類", ex);
        }
        return new Classifier(ReadEmbeddedDefault()) { UsedEmbeddedDefault = true };
    }

    public static string ReadEmbeddedDefault()
    {
        using var s = typeof(Classifier).Assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException("內建分類資源遺失：" + EmbeddedResourceName);
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>所有可用群組名稱（供「移至群組」選單使用）。</summary>
    public IEnumerable<string> CategoryNames =>
        _cats.OrderBy(c => c.Name).Select(c => c.Name).Concat(new[] { "資料夾與檔案", "網站捷徑", "其他" });

    public static string Normalize(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant())
            if (char.IsLetterOrDigit(ch) || ch > 0x2E80) sb.Append(ch);
        return sb.ToString();
    }

    public string Classify(DesktopItem item)
    {
        if (item.Path.StartsWith("::{")) return "系統工具"; // 本機、資源回收筒等系統圖示
        if (item.IsFolder || (item.Target != null && Directory.Exists(item.Target)))
        {
            // 資料夾只與 AI 工具群組比對（例如 SD 輸出資料夾），其餘歸資料夾群組
            var n = Normalize(item.Name);
            var ai = _cats.FirstOrDefault(c => c.Id == "ai");
            if (ai != null && ai.Keywords.Any(k => k.Length > 3 && n.Contains(k))) return ai.Name;
            return "資料夾與檔案";
        }
        var ext = Path.GetExtension(item.Path).ToLowerInvariant();
        if (ext is ".url" or ".website") return "網站捷徑";

        var exeName = item.Target != null ? Path.GetFileNameWithoutExtension(item.Target) : "";
        var candidates = new[] { Normalize(item.Name), Normalize(exeName) }.Where(s => s.Length > 0).ToArray();

        foreach (var cat in _cats)
        {
            foreach (var kw in cat.Keywords.OrderByDescending(k => k.Length))
            {
                foreach (var c in candidates)
                {
                    // 短關鍵字只做完全比對，避免 ie/ea/ark 等誤判
                    bool hit = kw.Length <= 3 ? c == kw : c.Contains(kw);
                    if (hit) return cat.Name;
                }
            }
        }

        // 副檔名備援（一般檔案，或目標是文件的捷徑）
        var e2 = item.Target != null ? Path.GetExtension(item.Target).ToLowerInvariant() : ext;
        foreach (var (group, exts) in _ext)
            if (exts.Contains(e2))
                return group switch { "document" => "辦公文件", "media" => "影音娛樂", "design" => "設計創作", "dev" => "開發工具", _ => "資料夾與檔案" };

        return "其他";
    }
}
