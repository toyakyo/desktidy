using Desktidy.Services;

namespace Desktidy.Tests;

[TestClass]
public class GeometryTests
{
    private static readonly Box Primary = new(0, 0, 1920, 1040);          // 1080p，工作列 40px
    private static readonly Box Left = new(-2560, 0, 2560, 1400);         // 主螢幕左邊的 1440p

    [TestMethod]
    public void FindFreeSlot_StartsTopLeftOfPrimary()
    {
        Assert.AreEqual((16, 16), ScreenGeometry.FindFreeSlot(new[] { Primary, Left }, Array.Empty<Box>(), 320, 240, 16));
    }

    [TestMethod]
    public void FindFreeSlot_SkipsUsedSlots()
    {
        var used = new[] { new Box(16, 16, 320, 240) };
        Assert.AreEqual((352, 16), ScreenGeometry.FindFreeSlot(new[] { Primary }, used, 320, 240, 16));
    }

    [TestMethod]
    public void FindFreeSlot_UsesSecondMonitor_WhenPrimaryFull()
    {
        var small = new Box(0, 0, 400, 300);
        var used = new[] { new Box(16, 16, 320, 240) };
        Assert.AreEqual((-2560 + 16, 16), ScreenGeometry.FindFreeSlot(new[] { small, Left }, used, 320, 240, 16));
    }

    [TestMethod]
    public void FindFreeSlot_AllFull_FallsBackToPrimaryCorner()
    {
        var small = new Box(100, 50, 400, 300);
        var used = new[] { new Box(0, 0, 1000, 1000) };
        Assert.AreEqual((116, 66), ScreenGeometry.FindFreeSlot(new[] { small }, used, 320, 240, 16));
    }

    [TestMethod]
    public void EnsureReachable_LeavesVisibleGroupAlone()
    {
        var r = new Box(-1000, 100, 320, 240);
        Assert.AreEqual(r, ScreenGeometry.EnsureReachable(r, new[] { Primary, Left }, 30));
    }

    [TestMethod]
    public void EnsureReachable_PullsBackGroupFromUnpluggedMonitor()
    {
        // 原本在左邊的螢幕，拔掉後只剩主螢幕
        var r = new Box(-1000, 100, 320, 240);
        var moved = ScreenGeometry.EnsureReachable(r, new[] { Primary }, 30);
        Assert.AreEqual(new Box(0, 100, 320, 240), moved);
        Assert.IsTrue(ScreenGeometry.IsReachable(moved, new[] { Primary }, 30));
    }

    [TestMethod]
    public void EnsureReachable_TitleBarUnderTaskbar_IsMovedUp()
    {
        var r = new Box(200, 1050, 320, 240); // 標題列在工作列後面
        Assert.AreEqual(new Box(200, 800, 320, 240), ScreenGeometry.EnsureReachable(r, new[] { Primary }, 30));
    }

    [TestMethod]
    public void EnsureReachable_ShrinksGroupLargerThanScreen()
    {
        var r = new Box(5000, 5000, 3000, 2000);
        Assert.AreEqual(new Box(0, 0, 1920, 1040), ScreenGeometry.EnsureReachable(r, new[] { Primary }, 30));
    }
}
