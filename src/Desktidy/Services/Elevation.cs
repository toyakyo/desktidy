using System.Security.Principal;

namespace Desktidy.Services;

public static class Elevation
{
    /// <summary>本程式是否以系統管理員權限（提權後）執行。</summary>
    public static readonly bool IsElevated = Check();

    private static bool Check()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}
