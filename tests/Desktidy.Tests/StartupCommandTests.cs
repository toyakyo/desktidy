using Desktidy.Services;

namespace Desktidy.Tests;

[TestClass]
public class StartupCommandTests
{
    [TestMethod]
    public void Build_QuotesPath()
    {
        Assert.AreEqual("\"C:\\Program Files\\Desktidy\\Desktidy.exe\"", StartupCommand.Build(@"C:\Program Files\Desktidy\Desktidy.exe"));
    }

    [TestMethod]
    [DataRow("\"C:\\A B\\Desktidy.exe\"", "C:\\A B\\Desktidy.exe")]
    [DataRow("\"C:\\A B\\Desktidy.exe\" --zlog", "C:\\A B\\Desktidy.exe")]
    [DataRow("C:\\Apps\\Desktidy.exe", "C:\\Apps\\Desktidy.exe")]
    [DataRow("C:\\Apps\\Desktidy.exe --zlog", "C:\\Apps\\Desktidy.exe")]
    [DataRow("C:\\My Apps\\Desktidy.EXE /x", "C:\\My Apps\\Desktidy.EXE")]
    public void ExtractExe(string command, string expected)
    {
        Assert.AreEqual(expected, StartupCommand.ExtractExe(command));
    }

    [TestMethod]
    public void ExtractExe_Empty()
    {
        Assert.IsNull(StartupCommand.ExtractExe(null));
        Assert.IsNull(StartupCommand.ExtractExe("  "));
    }

    [TestMethod]
    public void PointsTo_IgnoresCase()
    {
        var exe = Path.Combine(Path.GetTempPath(), "Desktidy", "Desktidy.exe");
        if (OperatingSystem.IsWindows()) // Windows 路徑不分大小寫
            Assert.IsTrue(StartupCommand.PointsTo(StartupCommand.Build(exe.ToUpperInvariant()), exe));
        Assert.IsTrue(StartupCommand.PointsTo(StartupCommand.Build(exe), exe));
        Assert.IsFalse(StartupCommand.PointsTo(StartupCommand.Build(Path.Combine(Path.GetTempPath(), "Old", "Desktidy.exe")), exe));
        Assert.IsFalse(StartupCommand.PointsTo(null, exe));
    }

    [TestMethod]
    public void IsApproved()
    {
        Assert.IsTrue(StartupCommand.IsApproved(null));
        Assert.IsTrue(StartupCommand.IsApproved(new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.IsTrue(StartupCommand.IsApproved(new byte[] { 0x06, 0, 0, 0 }));
        Assert.IsFalse(StartupCommand.IsApproved(new byte[] { 0x03, 0, 0, 0 }));
    }
}
