using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services;

/// <summary>针对稳定应用来源标识执行 SMTC 允许列表判断。 / Applies the SMTC allow-list to stable application source identifiers.</summary>
public static class MediaSourceFilterPolicy
{
    public static bool IsAllowed(string? sourceId, SmtcSourceFilterSettings settings)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || MediaSourceKindPolicy.IsAlwaysBlockedSource(sourceId))
            return false;
        settings = settings.Normalize();
        if (!settings.AllowOtherMediaSources && !MediaSourceKindPolicy.IsSupportedMusicSource(sourceId))
            return false;
        if (!settings.Enabled)
            return true;
        return IsListed(sourceId.Trim(), settings.AllowedSourceIds!);
    }

    // Stored membership is independent of both switches. Unknown applications match only their own ID.
    internal static bool IsListed(string sourceId, IEnumerable<string> entries)
    {
        if (entries.Contains(sourceId, StringComparer.OrdinalIgnoreCase)) return true;
        var family = MediaSourceKindPolicy.TryResolveCanonicalFamily(sourceId);
        return family is not null && entries.Any(entry =>
            string.Equals(MediaSourceKindPolicy.TryResolveCanonicalFamily(entry), family, StringComparison.Ordinal));
    }
}
