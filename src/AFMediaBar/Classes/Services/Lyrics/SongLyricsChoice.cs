using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services.Lyrics;

/// <summary>
/// 用户为单首歌选定的歌词条目。仅保存曲目标识和来源条目，不保存歌词或歌名。
/// A user-selected lyric entry for one recording. Stores identifiers, never lyrics or titles.
/// </summary>
public sealed record SongLyricsChoice(string Track, string Provider, string Entry)
{
    internal const int Capacity = 64;

    internal bool Valid =>
        Track is { Length: 64 } && Track.All(char.IsAsciiHexDigit) &&
        LyricsSourceCatalog.IsKnown(Provider) && Entry is { Length: > 0 and <= 256 } &&
        !string.IsNullOrWhiteSpace(Entry);

    internal static LyricsRequest Request(MediaSnapshot track)
    {
        var album = track.LyricsAlbum ?? track.QQAlbumTitle ?? track.KugouSession?.Album ?? "";
        var metadata = track.NormalizeLyricsMetadata
            ? TrackMetadataNormalizer.NormalizeForEnrichment(track.Title, track.Artist, track.SourceId, album)
            : new NormalizedTrackMetadata(track.Title, track.Artist);
        return new LyricsRequest(string.IsNullOrWhiteSpace(metadata.Title) ? track.Title : metadata.Title,
            metadata.Artist, album, track.Duration,
            track.NetEaseRecordingId is { Length: > 0 } id && id.All(char.IsAsciiDigit) ? id : null,
            SourceAppId: track.SourceId) { QQTrackNumber = track.QQTrackNumber };
    }

    // A stable ID wins. Otherwise keep versions, album, player and a whole-second
    // duration in the lookup key. Never fall back to a title-only preference.
    internal static string? Key(LyricsRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.SourceAppId) || string.IsNullOrWhiteSpace(request.Title))
            return null;

        static string Field(string? value)
        {
            var s = value?.Trim().ToUpperInvariant() ?? "";
            return s.Length.ToString(CultureInfo.InvariantCulture) + ":" + s;
        }

        string identity;
        if (request.NetEaseSongId is { Length: > 0 } id && id.All(char.IsAsciiDigit))
            identity = "netease:" + id;
        else if (request.DurationSeconds is > 0 and < 86400 && !string.IsNullOrWhiteSpace(request.Artist))
            identity = Field(request.SourceAppId) + Field(request.Title) + Field(request.Artist) + Field(request.Album) +
                Math.Round(request.DurationSeconds.Value, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
        else
            return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    internal static SongLyricsChoice? Find(AppSettings settings, LyricsRequest request)
    {
        var records = settings.SongLyricsChoices;
        if (records.Count == 0 || Key(request) is not { } key) return null;
        return records.FirstOrDefault(choice => choice.Track == key);
    }

    internal static bool Remember(AppSettings settings, LyricsRequest request, LyricsAlternative? selected)
    {
        if (Key(request) is not { } key) return false;
        var next = settings.SongLyricsChoices.Where(x => x.Track != key).ToList();
        if (selected is not null)
        {
            var choice = new SongLyricsChoice(key, selected.Provider, selected.Lyrics.TimingKey ?? "");
            if (!choice.Valid) return false;
            next.Insert(0, choice);
        }
        settings.SongLyricsChoices = next;
        return true;
    }
}

internal sealed record LyricsAlternative(string Provider, LyricsResult Lyrics)
{
    internal static bool CanDisplay(LyricsResult? result) => result is not null &&
        result.Document.Lines.Any(line => !string.IsNullOrWhiteSpace(line.Text));
}
