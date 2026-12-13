using System.Text.Json;

namespace AFMediaBar.Classes.Services.QQMusic;

/// <summary>统一读取 QQ 音乐的歌曲字段。 / Shared QQ Music song fields.</summary>
internal static class QQMusicJson
{
    internal static string? ReadNonEmptyString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(property, out var value) ||
            value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    internal static IReadOnlyList<string> ReadArtists(JsonElement song)
    {
        var list = new List<string>();
        if (song.TryGetProperty("singer", out var singer))
        {
            if (singer.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in singer.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    // Prefer clean "name" before "title" because search results sometimes wrap "title" in <em> tags.
                    var name = ReadNonEmptyString(entry, "name") ?? ReadNonEmptyString(entry, "title");
                    if (!string.IsNullOrEmpty(name))
                    {
                        var cleaned = QQMusicTrackMatchScorer.StripHtml(name).Trim();
                        if (cleaned.Length > 0)
                        {
                            list.Add(cleaned);
                        }
                    }
                }
            }
            else if (singer.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(singer.GetString()))
            {
                list.Add(QQMusicTrackMatchScorer.StripHtml(singer.GetString()!).Trim());
            }
        }

        if (list.Count == 0)
        {
            var flat = ReadNonEmptyString(song, "singername") ?? ReadNonEmptyString(song, "artist");
            if (flat is not null)
            {
                var cleaned = QQMusicTrackMatchScorer.StripHtml(flat).Trim();
                if (cleaned.Length > 0) list.Add(cleaned);
            }
        }
        return list;
    }

    internal static long ReadTrackNumber(JsonElement song) =>
        MusicJsonNumber.ReadInt(song, "index_album") is > 0 and var number ? number : 0;

    internal static string? ReadAlbum(JsonElement song)
    {
        if (song.TryGetProperty("album", out var album) && album.ValueKind == JsonValueKind.Object)
        {
            var name = ReadNonEmptyString(album, "name") ?? ReadNonEmptyString(album, "title");
            if (!string.IsNullOrEmpty(name))
            {
                return QQMusicTrackMatchScorer.StripHtml(name).Trim();
            }
        }

        var flat = ReadNonEmptyString(song, "albumname");
        return string.IsNullOrEmpty(flat) ? null : QQMusicTrackMatchScorer.StripHtml(flat).Trim();
    }
}
