namespace Desktidy.Services;

/// <summary>螢幕座標上的矩形（實體像素）。</summary>
public readonly record struct Box(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;

    public bool Overlaps(Box o) => X < o.Right && Right > o.X && Y < o.Bottom && Bottom > o.Y;

    public Box Intersect(Box o)
    {
        int x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        int r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r > x && b > y ? new Box(x, y, r - x, b - y) : default;
    }
}

/// <summary>群組擺放的幾何計算（不碰 Win32，方便單元測試）。</summary>
public static class ScreenGeometry
{
    /// <summary>
    /// 在各螢幕的工作區（不含工作列）依序找第一個不與現有群組重疊的位置。
    /// <paramref name="workAreas"/> 第一個應是主螢幕。全部排滿時回傳主螢幕左上角。
    /// </summary>
    public static (int X, int Y) FindFreeSlot(IReadOnlyList<Box> workAreas, IReadOnlyCollection<Box> used, int w, int h, int gap)
    {
        foreach (var area in workAreas)
        {
            for (int y = area.Y + gap; y + h <= area.Bottom; y += h + gap)
                for (int x = area.X + gap; x + w <= area.Right; x += w + gap)
                {
                    var slot = new Box(x, y, w, h);
                    if (!used.Any(u => u.Overlaps(slot))) return (x, y);
                }
        }
        var first = workAreas.Count > 0 ? workAreas[0] : new Box(0, 0, 0, 0);
        return (first.X + gap, first.Y + gap);
    }

    /// <summary>
    /// 群組的標題列是否有足夠部分落在某個螢幕上，能讓使用者抓得到。
    /// </summary>
    public static bool IsReachable(Box rect, IReadOnlyList<Box> workAreas, int titleHeight)
    {
        var title = new Box(rect.X, rect.Y, rect.W, Math.Max(1, titleHeight));
        int needW = Math.Min(40, Math.Max(1, rect.W)), needH = Math.Min(10, Math.Max(1, titleHeight));
        return workAreas.Any(a =>
        {
            var i = title.Intersect(a);
            return i.W >= needW && i.H >= needH;
        });
    }

    /// <summary>
    /// 群組跑到所有螢幕外（拔掉外接螢幕、換解析度、換電腦）時，把它移回最近的螢幕工作區內；
    /// 比螢幕大就縮小。已經抓得到就原樣回傳。
    /// </summary>
    public static Box EnsureReachable(Box rect, IReadOnlyList<Box> workAreas, int titleHeight)
    {
        if (workAreas.Count == 0 || IsReachable(rect, workAreas, titleHeight)) return rect;

        var area = workAreas.OrderBy(a => DistanceSquared(rect, a)).First();
        int w = Math.Min(rect.W, area.W), h = Math.Min(rect.H, area.H);
        int x = Math.Clamp(rect.X, area.X, area.Right - w);
        int y = Math.Clamp(rect.Y, area.Y, area.Bottom - h);
        return new Box(x, y, w, h);
    }

    private static long DistanceSquared(Box r, Box area)
    {
        long cx = r.X + r.W / 2, cy = r.Y + r.H / 2;
        long dx = cx < area.X ? area.X - cx : cx > area.Right ? cx - area.Right : 0;
        long dy = cy < area.Y ? area.Y - cy : cy > area.Bottom ? cy - area.Bottom : 0;
        return dx * dx + dy * dy;
    }
}
