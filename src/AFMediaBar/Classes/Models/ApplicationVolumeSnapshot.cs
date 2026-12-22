namespace AFMediaBar.Classes.Models;

/// <summary>应用音频会话的聚合快照。 / Aggregated snapshot of an application's audio sessions.</summary>
public sealed record ApplicationVolumeSnapshot(
    string ProcessName,
    string DisplayName,
    int VolumePercent,
    bool IsMuted,
    bool IsCurrentMedia,
    byte[]? IconData)
{
    // Session instance IDs are private to routing. Never include them in diagnostics.
    internal string[] SessionIds { get; init; } = [];
    internal bool HasActiveSession { get; init; }
    internal string? SourceId { get; init; }
    internal int SourceVersion { get; init; }
    internal int OutputVersion { get; init; }

    internal bool SameRoute(ApplicationVolumeSnapshot? other) =>
        other is not null && string.Equals(ProcessName, other.ProcessName, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(SourceId, other.SourceId, StringComparison.OrdinalIgnoreCase) &&
        SourceVersion == other.SourceVersion && OutputVersion == other.OutputVersion &&
        SessionIds.AsSpan().SequenceEqual(other.SessionIds);
}
