using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace Desktidy.Services;

/// <summary>
/// 設定檔讀寫：先寫暫存檔再以 File.Replace 換上（同時留一份 .bak），寫到一半斷電也不會把原本的設定弄壞。
/// 讀取失敗時把壞檔另存成 .corrupt-時間，再試 .bak，並寫進記錄。
/// </summary>
public static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All), // 中文直接存成可讀文字
    };

    public static T? Read<T>(string path) where T : class
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var value = JsonSerializer.Deserialize<T>(File.ReadAllText(candidate), Options);
                if (value == null) throw new JsonException("內容是 null");
                if (candidate != path) Log.Warn($"{path} 無法讀取，已改用備份 {candidate}");
                return value;
            }
            catch (Exception ex)
            {
                Log.Error($"讀取設定檔 {candidate} 失敗", ex);
                if (candidate == path) Quarantine(path);
            }
        }
        return null;
    }

    public static void Write<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(fs, value, Options);
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, path);
        }
        catch (Exception ex)
        {
            Log.Error($"寫入設定檔 {path} 失敗", ex);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    /// <summary>把讀不了的檔案另存起來（方便事後查看），原檔留著等下次成功寫入時覆蓋。</summary>
    private static void Quarantine(string path)
    {
        try { File.Copy(path, $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true); }
        catch (Exception ex) { Log.Warn($"無法備份壞掉的設定檔 {path}", ex); }
    }
}
