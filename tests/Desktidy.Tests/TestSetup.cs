using Desktidy.Services;

[assembly: DoNotParallelize] // 測試會改寫靜態的資料夾設定

namespace Desktidy.Tests;

/// <summary>每個測試使用獨立的暫存資料夾，不會碰到真正的 %LocalAppData%\Desktidy。</summary>
public abstract class TempDirTest
{
    protected string Root { get; private set; } = "";

    [TestInitialize]
    public void CreateTemp()
    {
        Root = Path.Combine(Path.GetTempPath(), "desktidy-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        AppPaths.DataDir = Path.Combine(Root, "data");
        AppPaths.LegacyDataDir = Path.Combine(Root, "legacy");
    }

    [TestCleanup]
    public void DeleteTemp()
    {
        try { Directory.Delete(Root, recursive: true); } catch { }
    }
}
