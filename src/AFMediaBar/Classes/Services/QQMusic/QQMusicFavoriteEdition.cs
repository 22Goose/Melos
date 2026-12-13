using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services.QQMusic;

/// <summary>核对收藏目标的专辑与轨号。 / Check album and track evidence before resolving a favorite target.</summary>
internal readonly record struct QQMusicFavoriteEdition(RecordingAlbum Album, long TrackNumber, bool RequireTrackNumber)
{
    internal static QQMusicFavoriteEdition For(LyricsRequest request, bool requireTrackNumber = false) =>
        new(RecordingAlbum.From(request.Album), request.QQTrackNumber, requireTrackNumber);

    internal static bool NeedsNumber(MediaSnapshot song, MediaSnapshot? previous, bool previouslyRequired)
    {
        if (previous is null || song.QQTrackNumber <= 0 || previous.QQTrackNumber <= 0 ||
            song.Title != previous.Title || song.Artist != previous.Artist ||
            !string.Equals(previous.SourceId, song.SourceId, StringComparison.OrdinalIgnoreCase))
            return false;

        // A known change in track number can be the only proof of a different song
        // on the same release. Don't lose that fact when its duration subsequently arrives.
        var prior = RecordingAlbum.From(previous.QQAlbumTitle);
        var current = RecordingAlbum.From(song.QQAlbumTitle);
        return (previouslyRequired || previous.QQTrackNumber != song.QQTrackNumber) &&
            (prior.Name is null || current.Name is null || prior.Matches(current));
    }

    internal bool Accepts(RecordingAlbum album, long number) =>
        (Album.Name is null || Album.Matches(album)) &&
        (TrackNumber <= 0 || (number > 0 ? number == TrackNumber : !RequireTrackNumber));

    internal bool Accepts(QQMusicFavoriteLikedTrack item) => Accepts(item.Release, item.TrackNumber);
}
