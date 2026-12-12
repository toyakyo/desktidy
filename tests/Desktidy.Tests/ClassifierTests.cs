using Desktidy.Models;
using Desktidy.Services;

namespace Desktidy.Tests;

[TestClass]
public class ClassifierTests : TempDirTest
{
    private static readonly string BundledFile = Path.Combine(AppContext.BaseDirectory, "data", "categories.json");

    private static Classifier Default() => new(Classifier.ReadEmbeddedDefault());

    [TestMethod]
    public void EmbeddedDefault_MatchesBundledFile()
    {
        Assert.AreEqual(File.ReadAllText(BundledFile), Classifier.ReadEmbeddedDefault());
    }

    [TestMethod]
    public void Load_UsesFile_WhenValid()
    {
        var c = Classifier.Load(BundledFile);
        Assert.IsFalse(c.UsedEmbeddedDefault);
    }

    [TestMethod]
    public void Load_FallsBack_WhenFileMissing()
    {
        var c = Classifier.Load(Path.Combine(Root, "nope.json"));
        Assert.IsTrue(c.UsedEmbeddedDefault);
        Assert.AreEqual("瀏覽器", c.Classify(Shortcut("Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe")));
    }

    [TestMethod]
    public void Load_FallsBack_WhenFileInvalid()
    {
        var bad = Path.Combine(Root, "bad.json");
        File.WriteAllText(bad, "{ \"categories\": [ ");
        Assert.IsTrue(Classifier.Load(bad).UsedEmbeddedDefault);

        File.WriteAllText(bad, "{ \"something\": 1 }"); // 合法 JSON 但缺欄位
        Assert.IsTrue(Classifier.Load(bad).UsedEmbeddedDefault);
    }

    [TestMethod]
    public void Classify_SpecialGroups()
    {
        var c = Default();
        Assert.AreEqual("系統工具", c.Classify(new DesktopItem { Name = "資源回收筒", Path = "::{645FF040-5081-101B-9F08-00AA002F954E}" }));
        Assert.AreEqual("網站捷徑", c.Classify(new DesktopItem { Name = "Some Site", Path = Path.Combine(Root, "Some Site.url") }));
        Assert.AreEqual("其他", c.Classify(new DesktopItem { Name = "zzqqxx", Path = Path.Combine(Root, "zzqqxx.lnk") }));
    }

    [TestMethod]
    public void Classify_Folder()
    {
        var dir = Path.Combine(Root, "我的資料");
        Directory.CreateDirectory(dir);
        Assert.AreEqual("資料夾與檔案", Default().Classify(new DesktopItem { Name = "我的資料", Path = dir, IsFolder = true }));
    }

    [TestMethod]
    public void Classify_ExtensionFallback()
    {
        var c = Default();
        Assert.AreEqual("辦公文件", c.Classify(new DesktopItem { Name = "zzqq報告", Path = Path.Combine(Root, "zzqq報告.pdf") }));
        Assert.AreEqual("影音娛樂", c.Classify(new DesktopItem { Name = "zzqq", Path = Path.Combine(Root, "zzqq.mp4") }));
    }

    [TestMethod]
    public void Classify_ByExeName_WhenShortcutNameUnknown()
    {
        Assert.AreEqual("瀏覽器", Default().Classify(Shortcut("我的上網工具", @"C:\Program Files\Mozilla Firefox\firefox.exe")));
    }

    [TestMethod]
    public void Normalize_KeepsLettersDigitsAndCjk()
    {
        Assert.AreEqual("visualstudiocode2026", Classifier.Normalize("Visual Studio Code (2026)"));
        Assert.AreEqual("小畫家3d", Classifier.Normalize("小畫家 3D"));
    }

    [TestMethod]
    public void CategoryNames_IncludeSpecialGroups()
    {
        var names = Default().CategoryNames.ToList();
        CollectionAssert.Contains(names, "其他");
        CollectionAssert.Contains(names, "網站捷徑");
        CollectionAssert.Contains(names, "資料夾與檔案");
    }

    private DesktopItem Shortcut(string name, string target) =>
        new() { Name = name, Path = Path.Combine(Root, name + ".lnk"), Target = target };
}
