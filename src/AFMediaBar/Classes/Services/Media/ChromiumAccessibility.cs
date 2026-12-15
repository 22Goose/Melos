using System.Runtime.InteropServices;
using Accessibility;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 通过 Chromium 提供的无障碍服务查询网页控件。 / Queries Chromium's accessibility service for web controls.
/// </summary>
internal static class ChromiumAccessibility
{
    // The caller owns one reference on success.
    internal static nint AcquireAccessible2(IAccessible node)
    {
        if (node is not IComServiceProvider provider) return 0;
        var service = typeof(IAccessible).GUID;
        var iid = new Guid("E89F726E-C4F4-4C19-BB19-B647D7FA8478");
        return provider.QueryService(ref service, ref iid, out var result) >= 0 ? result : 0;
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IComServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out nint result);
    }
}
