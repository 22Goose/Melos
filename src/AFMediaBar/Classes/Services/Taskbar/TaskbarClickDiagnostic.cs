using AFMediaBar.Classes.Models;
using static AFMediaBar.Classes.Interop.NativeMethods;

namespace AFMediaBar.Classes.Services;

// Higher values carry stronger evidence. A hidden bar contributes no samples.
internal enum TaskbarClickState { NotVisible, Clear, Inconclusive, Covered }

internal readonly record struct TaskbarClickReport(TaskbarClickState State, string? ApplicationName = null)
{
    internal TaskbarClickReport Combine(TaskbarClickReport other) => State >= other.State ? this : other;
}

/// <summary>
/// 只在用户检查时抽样胶囊的中线、两端与上下区域。不会发送点击、修改避让范围或记录命中的窗口。
/// Samples the capsule body and end controls on request, without sending clicks, changing layout or recording hits.
/// </summary>
internal static class TaskbarClickDiagnostic
{
    internal static TaskbarClickReport Check(TrayIconBounds bounds, nint bar, nint tray)
    {
        if (bar == 0 || tray == 0 || !IsWindowVisible(bar) ||
            GetWindowThreadProcessId(tray, out var shellPid) == 0 || shellPid <= 0)
            return new(TaskbarClickState.Inconclusive);

        var result = new TaskbarClickReport(TaskbarClickState.NotVisible);
        foreach (var point in Samples(bounds))
        {
            result = result.Combine(CheckPoint(point, bar, tray, shellPid));
            if (result.State == TaskbarClickState.Covered)
                break;
        }
        return result;
    }

    private static TaskbarClickReport CheckPoint(POINT point, nint bar, nint tray, int shellPid)
    {
        var hit = WindowFromPoint(point);
        if (hit == bar)
            return new(TaskbarClickState.Clear);

        // Shell surfaces and other Melos windows (e.g. a tooltip) are ambiguous.
        var root = hit == 0 ? 0 : GetAncestor(hit, GA_ROOT);
        if (root == 0 || root == tray || GetWindowThreadProcessId(root, out var pid) == 0 ||
            pid <= 0 || pid == Environment.ProcessId || pid == shellPid)
            return new(TaskbarClickState.Inconclusive);

        var name = TaskbarOccupiedAreaProbe.ReadProcessName(pid);
        if (WindowFromPoint(point) != hit || GetWindowThreadProcessId(root, out var confirmed) == 0 || confirmed != pid)
            return new(TaskbarClickState.Inconclusive);

        return new(TaskbarClickState.Covered, name);
    }

    internal static IEnumerable<POINT> Samples(TrayIconBounds bounds)
    {
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0)
            yield break;

        bool vertical = width < height;
        int length = Math.Max(width, height);
        int thickness = Math.Min(width, height);
        POINT PointAt(int along, int across) => new()
        {
            X = bounds.Left + (vertical ? across : along),
            Y = bounds.Top + (vertical ? along : across)
        };

        for (int i = 1; i <= 9; i++)
            yield return PointAt(length * i / 10, thickness / 2);

        // Keep the extra probes inside the rounded body, including on narrow idle capsules.
        if (thickness < 4)
            yield break;
        int inset = thickness / 2;
        if (inset < length / 10)
        {
            yield return PointAt(inset, thickness / 2);
            yield return PointAt(length - 1 - inset, thickness / 2);
        }
        int span = length - 1 - 2 * inset;
        for (int i = 0; i <= (span > 0 ? 4 : 0); i++)
        {
            int along = inset + span * i / 4;
            yield return PointAt(along, thickness / 4);
            yield return PointAt(along, thickness - 1 - thickness / 4);
        }
    }
}
