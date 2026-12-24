using System.IO;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 限制哪些外部顶层窗口可以被当作任务栏的一部分；截图、录屏和普通应用浮层不得触发媒体栏避让。
/// Restricts which external top-level windows can count as taskbar chrome; capture, recording, and ordinary app overlays must not
/// move the media bar.
/// </summary>
public static class TaskbarOverlayOwnerPolicy
{
    // BUG-452. The Win10 taskbar widget can extend below the screen. Only a real pointer
    // hit qualifies it. Never reserve space for an ordinary browser, flyout or a Z-order match.
    internal static bool IsSodaTaskbarWidget(string? process, string windowClass, RECT window, RECT tray, bool hit)
    {
        int thickness = tray.Bottom - tray.Top;
        // At 175% the widget is 72 px high on a 70 px bar, with their bottom edges flush.
        int topOverhang = tray.Top - window.Top;
        return hit && thickness > 0 && tray.Right - tray.Left > thickness &&
            string.Equals(Path.GetFileNameWithoutExtension(process), "SodaMusic", StringComparison.OrdinalIgnoreCase) &&
            windowClass == "Chrome_WidgetWin_1" && topOverhang >= 0 &&
            (topOverhang == 0 || (window.Bottom == tray.Bottom && topOverhang <= Math.Ceiling(thickness * 0.05))) &&
            window.Left >= tray.Left && window.Right <= tray.Right && window.Right > window.Left &&
            window.Bottom >= tray.Bottom && window.Bottom - window.Top <= 2 * thickness &&
            window.Right - window.Left <= 10 * thickness;
    }

    private static readonly HashSet<string> ShellProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "SearchUI",
        "SearchApp",
        "SearchHost",
        "ShellExperienceHost",
        "ShellHost",
        "StartMenuExperienceHost"
    };

    private static readonly HashSet<string> ContainedThirdPartyTaskbarWidgets = new(StringComparer.OrdinalIgnoreCase)
    {
        // BtcTaskbar 在任务栏带内以顶层工具窗占位（社区 PR #15，Passiflora_edulis / s17765152890-gif）。
        // BtcTaskbar reserves a taskbar slot via a top-level tool window (community PR #15 by Passiflora_edulis / s17765152890-gif).
        "BtcTaskbar",
        "TrafficMonitor"
    };

    /// <summary>判断候选窗口是否由 Windows Shell 的任务栏体验进程拥有。/ Determines whether a candidate is owned by a Windows Shell taskbar experience process.</summary>
    public static bool IsShellOwned(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        ShellProcessNames.Contains(Path.GetFileNameWithoutExtension(processName));

    /// <summary>判断候选进程是否为受支持的任务栏内嵌第三方小组件（必须完全落在任务栏矩形内才计入占用）。/ Determines whether a process is a supported third-party taskbar-embedded widget (counted only when fully contained inside the taskbar).</summary>
    public static bool IsContainedTaskbarWidgetProcess(string? processName) =>
        !string.IsNullOrWhiteSpace(processName) &&
        ContainedThirdPartyTaskbarWidgets.Contains(Path.GetFileNameWithoutExtension(processName));

    /// <summary>判断窗口矩形是否非空且完整落在任务栏矩形边界内。/ Determines whether a window rectangle is non-empty and completely contained within the taskbar bounds.</summary>
    public static bool IsFullyContainedInTaskbar(RECT windowRect, RECT taskbarRect) =>
        windowRect.Right > windowRect.Left &&
        windowRect.Bottom > windowRect.Top &&
        windowRect.Left >= taskbarRect.Left &&
        windowRect.Right <= taskbarRect.Right &&
        windowRect.Top >= taskbarRect.Top &&
        windowRect.Bottom <= taskbarRect.Bottom;

    /// <summary>
    /// 判断覆盖在任务栏上的外部顶层窗口是否允许计入任务栏占用区：放行 Windows Shell 体验进程，以及完整落在任务栏内的受支持第三方行情/工具条（如 BtcTaskbar），拒绝弹出设置窗或提示浮层。
    /// Determines whether a foreign top-level overlay may reserve taskbar space: allows Windows Shell experience processes and supported third-party taskbar slots (such as BtcTaskbar) only when fully contained inside the taskbar, rejecting popups, tooltips, and settings windows.
    /// </summary>
    public static bool IsAllowedOverlayOwner(string? processName, RECT windowRect, RECT taskbarRect) =>
        IsShellOwned(processName) ||
        (IsContainedTaskbarWidgetProcess(processName) && IsFullyContainedInTaskbar(windowRect, taskbarRect));
}
