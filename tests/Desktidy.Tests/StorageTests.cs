using Desktidy.Services;

namespace Desktidy.Tests;

[TestClass]
public class StorageTests : TempDirTest
{
    [TestMethod]
    public void JsonFile_RoundTrip_KeepsBackupOfPreviousVersion()
    {
        var path = Path.Combine(Root, "a.json");
        JsonFile.Write(path, new Dictionary<string, string> { ["k"] = "一" });
        JsonFile.Write(path, new Dictionary<string, string> { ["k"] = "二" });

        Assert.AreEqual("二", JsonFile.Read<Dictionary<string, string>>(path)!["k"]);
        Assert.IsTrue(File.Exists(path + ".bak"));
        Assert.IsFalse(File.Exists(path + ".tmp"));
        StringAssert.Contains(File.ReadAllText(path), "二"); // 中文存成可讀文字
    }

    [TestMethod]
    public void JsonFile_CorruptFile_UsesBackupAndKeepsCopy()
    {
        var path = Path.Combine(Root, "a.json");
        JsonFile.Write(path, new Dictionary<string, string> { ["k"] = "good" });
        JsonFile.Write(path, new Dictionary<string, string> { ["k"] = "newer" });
        File.WriteAllText(path, "{ broken"); // 模擬寫到一半斷電

        var value = JsonFile.Read<Dictionary<string, string>>(path);
        Assert.AreEqual("good", value!["k"]);
        Assert.AreEqual(1, Directory.GetFiles(Root, "a.json.corrupt-*").Length);
    }

    [TestMethod]
    public void JsonFile_Missing_ReturnsNull()
    {
        Assert.IsNull(JsonFile.Read<Dictionary<string, string>>(Path.Combine(Root, "none.json")));
    }

    [TestMethod]
    public void LayoutStore_PersistsAndDeletes()
    {
        var s = new LayoutStore();
        s.Set("遊戲", new GroupRect(10, 20, 300, 200, Title: "Games"));
        Assert.AreEqual(new GroupRect(10, 20, 300, 200, Title: "Games"), new LayoutStore().Get("遊戲"));

        LayoutStore.DeleteFile();
        Assert.IsNull(new LayoutStore().Get("遊戲"));
    }

    [TestMethod]
    public void MigrateLegacy_CopiesOnceAndDoesNotOverwrite()
    {
        Directory.CreateDirectory(AppPaths.LegacyDataDir);
        File.WriteAllText(Path.Combine(AppPaths.LegacyDataDir, "layout.json"), "{\"A\":{\"X\":1,\"Y\":2,\"W\":3,\"H\":4}}");
        File.WriteAllText(Path.Combine(AppPaths.LegacyDataDir, "aliases.json"), "{}");

        AppPaths.MigrateLegacy();
        Assert.AreEqual(1, new LayoutStore().Get("A")!.X);
        Assert.IsTrue(File.Exists(AppPaths.File("aliases.json")));
        Assert.IsTrue(File.Exists(Path.Combine(AppPaths.LegacyDataDir, "layout.json")), "舊檔保留");

        new LayoutStore().Set("A", new GroupRect(99, 2, 3, 4));
        AppPaths.MigrateLegacy();
        Assert.AreEqual(99, new LayoutStore().Get("A")!.X, "新位置已有檔案時不覆蓋");
    }
}

[TestClass]
public class DesktopKeyTests : TempDirTest
{
    private string _desktop = "", _public = "";

    [TestInitialize]
    public void SetDesktops()
    {
        _desktop = Path.Combine(Root, "Users", "toya", "OneDrive", "Desktop");
        _public = Path.Combine(Root, "Users", "Public", "Desktop");
        DesktopKey.UserDesktop = _desktop;
        DesktopKey.PublicDesktop = _public;
    }

    [TestMethod]
    public void Of_IsRelativeToDesktop()
    {
        Assert.AreEqual("desktop:chrome.lnk", DesktopKey.Of(Path.Combine(_desktop, "Chrome.lnk")));
        Assert.AreEqual("public:steam.lnk", DesktopKey.Of(Path.Combine(_public, "Steam.lnk")));
        Assert.AreEqual("::{645ff040-5081-101b-9f08-00aa002f954e}", DesktopKey.Of("::{645FF040-5081-101B-9F08-00AA002F954E}"));
    }

    [TestMethod]
    public void Normalize_ConvertsOldFullPathKeys_EvenAfterDesktopMoved()
    {
        // 1.3.0 存的是小寫完整路徑；桌面後來被 OneDrive 接管
        var old = Path.Combine(Root, "users", "toya", "desktop", "chrome.lnk").ToLowerInvariant();
        Assert.AreEqual("desktop:chrome.lnk", DesktopKey.Normalize(old));
        var oldPublic = Path.Combine(Root, "users", "public", "desktop", "steam.lnk").ToLowerInvariant();
        Assert.AreEqual("public:steam.lnk", DesktopKey.Normalize(oldPublic));
        Assert.AreEqual("desktop:x.lnk", DesktopKey.Normalize("desktop:x.lnk"));
    }

    [TestMethod]
    public void OverrideStore_MigratesKeysAndRewritesFile()
    {
        var oldKey = Path.Combine(Root, "users", "toya", "desktop", "chrome.lnk").ToLowerInvariant();
        JsonFile.Write(AppPaths.File("overrides.json"), new Dictionary<string, string> { [oldKey] = "工作" });

        var store = new OverrideStore();
        Assert.AreEqual("工作", store.Get(Path.Combine(_desktop, "Chrome.lnk")));
        Assert.AreEqual("工作", store.Snapshot()(Path.Combine(_desktop, "chrome.LNK")));
        var saved = JsonFile.Read<Dictionary<string, string>>(AppPaths.File("overrides.json"))!;
        CollectionAssert.AreEqual(new[] { "desktop:chrome.lnk" }, saved.Keys.ToArray());

        store.Set(Path.Combine(_desktop, "Chrome.lnk"), null);
        Assert.IsNull(new OverrideStore().Get(Path.Combine(_desktop, "Chrome.lnk")));
    }
}
