using System.Text.Json.Serialization;

namespace AFMediaBar.Classes.Settings;

internal sealed record UpdateInstallDeferral(string Version, DateTimeOffset UntilUtc);

/// <summary>
/// 更新下载器的用户设置。
///
/// 保存检查和跳过版本的偏好。下载仍需用户发起，文件与哈希记在更新目录的 <c>pending.json</c>。
/// User settings for the update downloader.
/// Stores check preferences and skipped versions. Downloads are user-initiated and the file and hash live in
/// <c>pending.json</c> in the update directory.
/// </summary>
/// <param name="AutoCheckEnabled">启动后是否自动检查版本清单。/ Whether to check the version manifest automatically after startup.</param>
/// <param name="SkippedVersion">用户跳过的版本号；为 null 时表示没有跳过任何版本。/ Version the user skipped, or null.</param>
/// <param name="LastCheckUtc">最近一次检查尝试的时间（成功与失败都记）。/ Time of the last check attempt, successful or not.</param>
/// <param name="LastCheckSucceeded">最近一次检查是否成功；为 null 表示从未检查过。/ Whether the last check succeeded, or null when never checked.</param>
/// <param name="LastSeenVersion">用户已阅过欢迎或更新引导的版本号；为 null 表示升级自更早版本。/ Last application version whose welcome or update banner was seen by the user, or null when upgrading from an older version.</param>
/// <param name="SnoozedVersion">用户选择“稍后再更”暂缓提示的版本号；为 null 表示未暂缓。/ Version the user snoozed via "remind me later", or null when none is snoozed.</param>
/// <param name="SnoozedUntilUtc">暂缓提示截止的 UTC 时间；当 <paramref name="SnoozedVersion"/> 为 null 时自动清空。/ UTC timestamp until which the update card is snoozed; cleared when <paramref name="SnoozedVersion"/> is null.</param>
public readonly record struct UpdateSettings(
    bool AutoCheckEnabled,
    string? SkippedVersion,
    DateTimeOffset? LastCheckUtc,
    bool? LastCheckSucceeded,
    string? LastSeenVersion = null,
    string? SnoozedVersion = null,
    DateTimeOffset? SnoozedUntilUtc = null)
{
    // An abnormal recovery can lose the user's skip decision. Keep the restriction
    // across restarts even if pending.json is locked while the profile is recovered.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PendingInstallNeedsReview { get; init; }

    // This is independent of the install reminder and of later version bumps.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal bool CapsulePullGuideSeen { get; init; }

    // A hint for ordering the next manifest's existing choices, never a download URL.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? LastVerifiedDownloadHost { get; init; }

    // Normally the single reminder below also covers the pending package. A second
    // reminder for a newer offer must not release that package before its own deadline.
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal UpdateInstallDeferral? PendingInstallDeferral { get; init; }

    /// <summary>跳过版本号的最大保存长度，避免设置文件里出现任意长文本。/ Maximum stored length of a skipped version string.</summary>
    public const int MaximumSkippedVersionLength = 32;

    /// <summary>默认设置：自动检查开启，未跳过或暂缓任何版本，没有检查记录。/ Defaults: automatic checking is on, nothing is skipped or snoozed, and no check has run yet.</summary>
    public static UpdateSettings Default { get; } = new(true, null, null, null, null, null, null);

    /// <summary>
    /// 归一化用户可编辑字段。
    ///
    /// 刻意不做时间比较：纯设置模型不允许依赖当前时间，否则同一份设置在不同时刻归一化出不同结果。
    /// "时间戳位于未来"由排期策略按"视为已到期"处理，而不是在写入时抹掉它。
    /// Normalizes the user-editable fields.
    ///
    /// Deliberately clock-free: a pure settings model must not depend on the current time, otherwise the same
    /// stored values normalize differently at different moments. A timestamp in the future is handled by the
    /// schedule policy as "due now" instead of being erased while writing.
    /// </summary>
    /// <returns>归一化后的设置。/ Normalized settings.</returns>
    public UpdateSettings Normalize()
    {
        var skipped = NormalizeVersionString(SkippedVersion);
        var lastSeen = NormalizeVersionString(LastSeenVersion);
        var snoozed = NormalizeVersionString(SnoozedVersion);
        var pending = NormalizeVersionString(PendingInstallDeferral?.Version);
        return this with
        {
            SkippedVersion = skipped,
            LastVerifiedDownloadHost = LastVerifiedDownloadHost is { Length: > 0 and <= 253 } host &&
                Uri.CheckHostName(host) != UriHostNameType.Unknown ? host : null,
            LastSeenVersion = lastSeen,
            SnoozedVersion = snoozed,
            SnoozedUntilUtc = snoozed is null ? null : SnoozedUntilUtc,
            PendingInstallDeferral = pending is null ? null : PendingInstallDeferral! with { Version = pending }
        };
    }

    private static string? NormalizeVersionString(string? raw)
    {
        var value = raw?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Length > MaximumSkippedVersionLength
            ? value[..MaximumSkippedVersionLength]
            : value;
    }
}
