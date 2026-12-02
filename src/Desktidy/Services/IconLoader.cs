using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Desktidy.Services;

public static class IconLoader
{
    private static readonly Dictionary<string, BitmapSource?> Cache = new();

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
        if (Cache.TryGetValue(path, out var c)) return c;
        var bmp = FromShell(path) ?? FromAssociated(path);
        Cache[path] = bmp;
        return bmp;
    }

    /// <summary>丟掉快取，下次載入時重新向系統取圖示（例如資源回收筒清空後）。</summary>
    public static void Invalidate(string path) => Cache.Remove(path);

    // 以 Shell 取得 64px 圖示（不含捷徑小箭頭，支援透明）
    private static BitmapSource? FromShell(string path)
    {
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory);
            if (factory.GetImage(new SIZE { cx = 64, cy = 64 }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out var hbm) != 0 || hbm == IntPtr.Zero)
                return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                // 轉成 Pbgra32 以保留 alpha
                var conv = new FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
                conv.Freeze();
                return conv;
            }
            finally { DeleteObject(hbm); }
        }
        catch { return null; }
    }

    private static BitmapSource? FromAssociated(string path)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;
            var bmp = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
