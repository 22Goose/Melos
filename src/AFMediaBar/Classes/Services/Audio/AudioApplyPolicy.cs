using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 封装音频选择和音量应用的延迟、版本淘汰及生命周期判断。
/// Encapsulates delay, version supersession, and lifecycle decisions for audio changes.
/// </summary>
public static class AudioApplyPolicy
{
    /// <summary>输出设备预览延迟（毫秒）。/ Output-device preview delay in milliseconds.</summary>
    public const int OutputDevicePreviewDelayMilliseconds = 1200;

    /// <summary>滚轮每一步的媒体音量变化（百分点）。 / Media volume change per wheel step in percentage points.</summary>
    internal const int MediaVolumeStepPercent = 2;

    /// <summary>应用音量拖动延迟（毫秒）。/ Application-volume drag delay in milliseconds.</summary>
    public const int ApplicationVolumeDelayMilliseconds = 100;

    /// <summary>
    /// 判断延迟任务是否仍然是当前有效任务。
    /// Determines whether a delayed operation is still current.
    /// </summary>
    public static bool IsCurrent(bool disposed, int scheduledVersion, int currentVersion) =>
        !disposed && scheduledVersion == currentVersion;

    // 旧端点即使切回同一 ID 也不能复用操作。 / Leaving and returning to the same ID invalidates a preview.
    internal static bool CanApplyOutput(int expectedVersion, int currentVersion, string? expectedId, string? currentId) =>
        expectedVersion == currentVersion &&
        (expectedId is null || string.Equals(expectedId, currentId, StringComparison.OrdinalIgnoreCase));

    // 刷新时保留当前端点的预览，切换后从新默认项开始。 / Keep a live preview only for its original output.
    internal static int OutputIndex(IReadOnlyList<AudioDeviceOption> devices, int version, (int Version, string Id)? preview)
    {
        var index = devices.Count == 0 ? -1 : 0;
        for (int i = 0; i < devices.Count; i++)
        {
            if (preview is { } active && active.Version == version &&
                string.Equals(active.Id, devices[i].Id, StringComparison.OrdinalIgnoreCase)) return i;
            if (devices[i].IsDefault) index = i;
        }
        return index;
    }

    internal static IReadOnlyList<AudioDeviceOption> RebaseOutput(IReadOnlyList<AudioDeviceOption> devices, string? id)
    {
        if (!devices.Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase))) return [];
        return devices.Select(d => d with { IsDefault = string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase) }).ToArray();
    }
}
