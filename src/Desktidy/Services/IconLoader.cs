using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Desktidy.Services;

/// <summary>
/// 取得桌面項目的圖示。可在背景執行緒呼叫（回傳的圖都已 Freeze）。
/// 快取以「路徑 + 檔案修改時間」為準：同名捷徑換了圖示會重新讀取；並限制快取數量，不會無限長大。
/// </summary>
public static class IconLoader
{
    private const int MaxEntries = 1024;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (DateTime Stamp, BitmapSource? Bitmap)> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    public static BitmapSource? Load(string path)
    {
        var stamp = Stamp(path);
        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var c) && c.Stamp == stamp) return c.Bitmap;
        }
        var bmp = FromShell(path) ?? FromAssociated(path);
        lock (Gate)
        {
            if (Cache.Count >= MaxEntries) Cache.Clear();
            Cache[path] = (stamp, bmp);
        }
        return bmp;
    }

    /// <summary>丟掉快取，下次載入時重新向系統取圖示（例如資源回收筒清空後）。</summary>
    public static void Invalidate(string path)
    {
        lock (Gate) Cache.Remove(path);
    }

    /// <summary>移除已不在桌面上的項目。</summary>
    public static void Prune(IEnumerable<string> livePaths)
    {
        var live = new HashSet<string>(livePaths, StringComparer.OrdinalIgnoreCase);
        lock (Gate)
        {
            foreach (var k in Cache.Keys.Where(k => !live.Contains(k)).ToList()) Cache.Remove(k);
        }
    }

    private static DateTime Stamp(string path)
    {
        if (path.StartsWith("::", StringComparison.Ordinal)) return default; // 系統圖示：只靠 Invalidate 更新
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Directory.GetLastWriteTimeUtc(path); }
        catch { return default; }
    }

    // 以 Shell 取得 64px 圖示（不含捷徑小箭頭，支援透明）
    private static BitmapSource? FromShell(string path)
    {
        IShellItemImageFactory? factory = null;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            if (factory.GetImage(new SIZE { cx = 64, cy = 64 }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out var hbm) != 0 || hbm == IntPtr.Zero)
                return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                // 轉成 Pbgra32 以保留 alpha
                return Detach(new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0));
            }
            finally { DeleteObject(hbm); }
        }
        catch { return null; }
        finally { if (factory != null) Marshal.ReleaseComObject(factory); }
    }

    private static BitmapSource? FromAssociated(string path)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            return Detach(new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0));
        }
        catch { return null; }
    }

    /// <summary>複製成與系統資源無關的點陣圖並 Freeze，才能在背景執行緒建立、在 UI 執行緒使用。</summary>
    private static BitmapSource Detach(BitmapSource src)
    {
        int w = src.PixelWidth, h = src.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        src.CopyPixels(pixels, stride, 0);
        var copy = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        copy.Freeze();
        return copy;
    }
}
