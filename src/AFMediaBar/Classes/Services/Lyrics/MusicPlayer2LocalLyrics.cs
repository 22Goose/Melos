using System.IO;
using System.Text;
using AFMediaBar.Classes.Models;
using TagLib.Id3v2;

namespace AFMediaBar.Classes.Services.Lyrics;

/// <summary>只在后台读取 MusicPlayer2 最近记录的当前曲目，不遍历用户曲库。 / Reads only the active MusicPlayer2 entry on a worker thread.</summary>
internal sealed class MusicPlayer2LocalLyrics(Func<CancellationToken, string?>? locate = null)
{
    private const int MaxTextBytes = 512 * 1024;
    private static readonly Encoding StrictUnicode = new UnicodeEncoding(false, false, true);

    internal async Task<LyricsResult?> FindAsync(LyricsRequest request, CancellationToken token)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        var limited = budget.Token;
        try
        {
            // The player publishes PLAY before replacing recent_list.dat. Retry a mismatch or a short read,
            // never a verified file without lyrics. No file operation runs on the Explorer-attached UI thread.
            return await Task.Run(async () =>
            {
                var recent = (locate ?? LocateRecentList)(limited);
                if (recent is null) return null;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (attempt != 0) await Task.Delay(attempt * 100, limited).ConfigureAwait(false);
                    limited.ThrowIfCancellationRequested();
                    try
                    {
                        if (ReadCurrentPath(recent) is not { } path) continue;
                        using var file = OpenTags(path);
                        if (!Matches(file?.Tag, path, request)) continue;
                        limited.ThrowIfCancellationRequested();
                        var result = ReadLyrics(file, path, request);
                        limited.ThrowIfCancellationRequested();
                        if (ReadCurrentPath(recent) == path) return result;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // A concurrent list rewrite can temporarily truncate or lock the file.
                    }
                }
                return null;
            }, limited).WaitAsync(limited);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Unknown tag formats, offline drives and a stalled disk must not block other sources.
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static string? LocateRecentList(CancellationToken token)
    {
        var player = MusicPlayer2ClientControls.FindMainWindow(null, token);
        if (player is null) return null;
        var directory = MusicPlayer2ClientControls.ResolveConfigDirectory(player.ExecutableDirectory);
        return directory is null ? null : Path.Combine(directory, "recent_list.dat");
    }

    // MusicPlayer2 V2.78 CRecentList::Save (version 0). The front entry is the active list,
    // and only its second CString contains the absolute path. Never guess from favorites or history.
    internal static string? ReadCurrentPath(string recent)
    {
        using var reader = new BinaryReader(File.Open(recent, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        if (reader.ReadInt32() != 0 || reader.ReadInt32() <= 0 || reader.ReadInt32() is < 0 or > 2) return null;
        ReadCString(reader);
        reader.ReadInt32(); // sort order
        var path = ReadCString(reader);
        if (reader.ReadInt32() != 0 || reader.BaseStream.Length - reader.BaseStream.Position < 36) return null; // CUE or partial write
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).Contains(':') || path.Contains('\0') ||
            !MusicPlayer2ClientControls.IsAudioPath(path) ||
            new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable)) return null;
        return Path.GetFullPath(path);
    }

    private static string ReadCString(BinaryReader reader)
    {
        // MFC CArchive UTF-16 marker, then the character count in one, two or four bytes.
        if (reader.ReadByte() != 0xff || reader.ReadUInt16() != 0xfffe) throw new InvalidDataException();
        int length = reader.ReadByte();
        if (length == 0xff) length = reader.ReadUInt16();
        if (length == 0xffff) length = reader.ReadInt32();
        if (length is < 0 or > 32767) throw new InvalidDataException();
        var data = reader.ReadBytes(length * 2);
        if (data.Length != length * 2) throw new EndOfStreamException();
        return StrictUnicode.GetString(data);
    }

    private static TagLib.File? OpenTags(string path)
    {
        try { return TagLib.File.Create(path, TagLib.ReadStyle.None); }
        catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException)
        {
            // MusicPlayer2 can decode formats unavailable to TagLib. Only a matching local
            // filename may supply an adjacent LRC in that case, never a missing recording.
            if (!File.Exists(path)) throw;
            return null;
        }
    }

    private static bool Matches(TagLib.Tag? tag, string path, LyricsRequest request)
    {
        var title = string.IsNullOrWhiteSpace(tag?.Title) ? Path.GetFileNameWithoutExtension(path) : tag.Title;
        var normalized = TrackMetadataNormalizer.NormalizeForEnrichment(title, tag?.FirstPerformer ?? "", request.SourceAppId, tag?.Album);
        static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!Same(normalized.Title, request.Title) && !Same(title, request.Title)) return false;
        if (!string.IsNullOrWhiteSpace(request.Album) && !string.IsNullOrWhiteSpace(tag?.Album) && !Same(request.Album, tag.Album))
            return false;
        return string.IsNullOrWhiteSpace(request.Artist) || string.IsNullOrWhiteSpace(normalized.Artist) ||
            Same(normalized.Artist, request.Artist) || (tag is not null &&
                (Same(tag.JoinedPerformers, request.Artist) || Same(string.Join(" / ", tag.Performers), request.Artist)));
    }

    private static LyricsResult? ReadLyrics(TagLib.File? file, string path, LyricsRequest request)
    {
        var id3 = file?.GetTag(TagLib.TagTypes.Id3v2) as TagLib.Id3v2.Tag;
        if (id3 is not null)
        {
            foreach (var frame in id3.GetFrames<SynchronisedLyricsFrame>())
            {
                if (frame.Type != SynchedTextType.Lyrics || frame.Format != TimestampFormat.AbsoluteMilliseconds ||
                    frame.Text.Length is 0 or > 20000) continue;
                var drafts = new List<LyricLineDraft>();
                foreach (var part in frame.Text)
                    if (part.Time >= 0 && !LyricPlaceholderPolicy.IsPlaceholder(part.Text))
                        drafts.Add(new(part.Time / 1000d, null, part.Text));
                var lines = LyricTimingPolicy.Resolve(drafts, request.DurationSeconds ?? 0);
                if (lines.Count > 0 && (request.DurationSeconds is not > 0 || lines[0].Start < request.DurationSeconds))
                    return new("LocalEmbedded", MergeBilingualRows(new(lines, LyricsSyncType.LineSynced, "SYLT")));
            }
        }

        string? plain = null;
        if (file is not null)
        {
            foreach (var text in EmbeddedText(file, id3).Distinct(StringComparer.Ordinal))
                if (Parse(text, request, ref plain) is { } embedded)
                    return new("LocalEmbedded", embedded);
        }

        // Only the adjacent, same-basename file is eligible. Never search the music folder by song name.
        if (ReadSidecar(Path.ChangeExtension(path, ".lrc")) is { } lrc &&
            Parse(lrc, request, ref plain) is { } sidecar)
            return new("LocalSidecar", sidecar);

        // Plain local words take precedence over a different online recording. Spread the text for
        // reading, explicitly marking it as unsynced so it is not used as vocal or seek evidence.
        if (plain is null) return null;
        var rows = plain.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(row => !LyricPlaceholderPolicy.IsPlaceholder(row)).ToArray();
        if (rows.Length == 0) return null;
        double step = request.DurationSeconds is > 0 and < double.PositiveInfinity
            ? request.DurationSeconds.Value / rows.Length : 5;
        var untimed = rows.Select((row, i) => new LyricLine(i * step, (i + 1) * step, row) { HasExplicitEnd = false }).ToArray();
        return new("LocalText", new(untimed, LyricsSyncType.Unsynced, "Text"));
    }

    private static IEnumerable<string?> EmbeddedText(TagLib.File file, TagLib.Id3v2.Tag? id3)
    {
        // MusicPlayer2 uses an iTunes freeform field in addition to the standard ©lyr atom.
        if (file.GetTag(TagLib.TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
            yield return apple.GetDashBox("com.apple.iTunes", "Lyrics");
        yield return file.Tag.Lyrics;
        if (id3 is not null)
        {
            foreach (var frame in id3.GetFrames<UnsynchronisedLyricsFrame>()) yield return frame.Text;
            foreach (var user in id3.GetFrames<UserTextInformationFrame>())
                if (user.Description.Equals("LYRICS", StringComparison.OrdinalIgnoreCase))
                    yield return string.Join("\n", user.Text);
        }
        if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            foreach (string field in new[] { "LYRICS", "SYNCEDLYRICS", "UNSYNCEDLYRICS" })
                yield return xiph.GetFirstField(field);
        if (file.GetTag(TagLib.TagTypes.Asf) is TagLib.Asf.Tag asf)
            yield return asf.GetDescriptorStrings("LYRICS").FirstOrDefault();
    }

    private static LyricDocument? Parse(string? raw, LyricsRequest request, ref string? plain)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxTextBytes) return null;
        var text = raw.Trim('\uFEFF', '\0').Trim();
        var doc = LyricsTextParser.Parse(text, request: request, filterInfoLines: request.FilterInfoLines);
        if (doc.Lines.Count > 0)
        {
            if (request.DurationSeconds is > 0 && doc.Lines[0].Start >= request.DurationSeconds.Value) return null;
            return MergeBilingualRows(doc);
        }
        if (plain is null && text.Length > 0 && !text.StartsWith('[') && !text.StartsWith('<') &&
            !text.StartsWith('{') && !text.Contains('\0') && !LyricPlaceholderPolicy.IsPlaceholder(text))
            plain = text;
        return null;
    }

    // Some local LRCs store the original and its Chinese translation on two identical time stamps.
    private static LyricDocument MergeBilingualRows(LyricDocument doc)
    {
        static bool Chinese(string text) => text.Any(c => c is >= '\u3400' and <= '\u9fff') &&
            !text.Any(c => c is >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af');
        List<LyricLine>? merged = null;
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            var row = doc.Lines[i];
            if (i + 1 < doc.Lines.Count && doc.Lines[i + 1] is { } other && row.Start == other.Start &&
                row.Translation is null && other.Translation is null && Chinese(row.Text) != Chinese(other.Text))
            {
                merged ??= doc.Lines.Take(i).ToList();
                var (original, translation) = Chinese(row.Text) ? (other, row) : (row, other);
                merged.Add(new LyricLine(original.Start, original.End, original.Text)
                {
                    Words = original.Words, HasExplicitEnd = original.HasExplicitEnd, Translation = translation.Text,
                    Romanization = original.Romanization, IsBackground = original.IsBackground
                });
                i++;
            }
            else merged?.Add(row);
        }
        return merged is null ? doc : doc with { Lines = merged };
    }

    private static string? ReadSidecar(string path)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length is <= 0 or > MaxTextBytes) return null;
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble)) return StrictUnicode.GetString(bytes);
            if (bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble)) return Encoding.BigEndianUnicode.GetString(bytes);
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException)
            {
                return CodePagesEncodingProvider.Instance.GetEncoding(936, EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback)?.GetString(bytes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }
}
