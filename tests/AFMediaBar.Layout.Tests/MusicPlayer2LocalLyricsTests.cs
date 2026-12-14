using System.IO;
using System.Text;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证本地音轨、同名歌词与联网匹配的优先级。 / Exercises MusicPlayer2 local lyric precedence and recording boundaries.</summary>
[TestClass]
public sealed class MusicPlayer2LocalLyricsTests
{
    private static readonly LyricsRequest Track = new("Song", "Artist", "Album", 120, null, SourceAppId: "MusicPlayer2.exe");
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Melos461-");
    private string Recent => Path.Combine(_folder.FullName, "recent_list.dat");
    private string Audio => Path.Combine(_folder.FullName, "本地录音.mp3");
    private string Sidecar => Path.ChangeExtension(Audio, ".lrc");
    private readonly Online _online = new();
    private int _reads;
    private LyricsService Service => new(_online) { LocalLyrics = new(_ => { Interlocked.Increment(ref _reads); return Recent; }) };

    private sealed class Online : ILyricsProvider
    {
        public string SourceName => LyricsSourceCatalog.QQMusic;
        internal int Calls;
        public Task<LyricsResult?> GetLyricsAsync(LyricsRequest request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult<LyricsResult?>(new(SourceName, LyricsTextParser.Parse("[00:01.00]Online")));
        }
    }

    [TestCleanup]
    public void Cleanup() => _folder.Delete(true);

    private void MakeRecording(string? lyrics = null)
    {
        // Silent MPEG-1 Layer III frames, 128 kbps at 44100 Hz. Exercise real tags with no external encoder.
        using (var audio = File.Create(Audio))
        {
            var frame = new byte[417];
            frame[0] = 0xff; frame[1] = 0xfb; frame[2] = 0x90; frame[3] = 0x64;
            for (int i = 0; i < 40; i++) audio.Write(frame);
        }
        using var file = TagLib.File.Create(Audio);
        file.Tag.Title = Track.Title;
        file.Tag.Performers = [Track.Artist];
        file.Tag.Album = Track.Album;
        file.Tag.Lyrics = lyrics;
        file.Save();
        WriteCurrent(Audio);
    }

    private void WriteCurrent(string path, int version = 0, int cue = 0)
    {
        using var writer = new BinaryWriter(File.Create(Recent));
        void CString(string value)
        {
            writer.Write((byte)0xff);
            writer.Write((ushort)0xfffe);
            if (value.Length >= 255) { writer.Write((byte)0xff); writer.Write((ushort)value.Length); }
            else writer.Write((byte)value.Length);
            writer.Write(Encoding.Unicode.GetBytes(value));
        }

        writer.Write(version);
        writer.Write(1);
        writer.Write(1);
        CString(new string('列', 260));
        writer.Write(0);
        CString(path);
        writer.Write(cue);
        writer.Write(new byte[36]);
    }

    [TestMethod]
    public async Task Bug461_EmbeddedTimedWordsWinWithOriginalAndTranslationIntact()
    {
        MakeRecording("[00:01.00]A voice\n[00:01.00]声音\n[00:05.00]The sky");
        File.WriteAllText(Sidecar, "[00:02.00]Other recording");
        var result = await Service.GetLyricsAsync(Track, default);
        Assert.AreEqual("LocalEmbedded", result?.Source);
        var lines = result!.Document.Lines;
        Assert.AreEqual(2, lines.Count);
        Assert.AreEqual("A voice", lines[0].Text);
        Assert.AreEqual("声音", lines[0].Translation);
        Assert.AreEqual(5d, lines[0].End);
        Assert.AreEqual(0, _online.Calls);
    }

    [TestMethod]
    public async Task Bug461_SynchronisedId3MillisecondsTakePriorityOverUntimedLyrics()
    {
        MakeRecording("Plain words");
        using (var file = TagLib.File.Create(Audio))
        {
            var tag = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
            tag.AddFrame(new TagLib.Id3v2.SynchronisedLyricsFrame("fixture", "eng", TagLib.Id3v2.SynchedTextType.Lyrics)
            {
                Format = TagLib.Id3v2.TimestampFormat.AbsoluteMilliseconds,
                Text = [new(1150, "First phrase"), new(3250, "Second phrase")]
            });
            file.Save();
        }
        var result = await Service.GetLyricsAsync(Track, default);
        Assert.AreEqual("LocalEmbedded", result?.Source);
        Assert.AreEqual(1.15d, result!.Document.Lines[0].Start);
        Assert.AreEqual("Second phrase", result.Document.Lines[1].Text);
        Assert.AreEqual(0, _online.Calls);
    }

    [TestMethod]
    [DataRow(936)]
    [DataRow(1200)]
    [DataRow(65001)]
    public async Task Bug461_TimedSidecarBeatsUntimedTextAndOnline(int page)
    {
        MakeRecording("Unrelated plain text");
        var encoding = page == 936 ? CodePagesEncodingProvider.Instance.GetEncoding(page)! : Encoding.GetEncoding(page);
        File.WriteAllText(Sidecar, "[00:04.10]月光\n[00:08.00]星空", encoding);
        var result = await Service.GetLyricsAsync(Track, default);
        Assert.AreEqual("LocalSidecar", result?.Source);
        Assert.AreEqual("月光", result!.Document.Lines[0].Text);
        Assert.AreEqual(0, _online.Calls);
    }

    [TestMethod]
    public async Task Bug461_UntimedLocalTextIsReadableButNotAConfirmedVocalTimeline()
    {
        MakeRecording("第一行\n第二行");
        var result = await new LyricsService { LocalLyrics = new(_ => Recent) }.GetLyricsAsync(Track, default);
        Assert.AreEqual("LocalText", result?.Source);
        Assert.AreEqual(LyricsSyncType.Unsynced, result!.Document.SyncType);
        Assert.AreEqual(60d, result.Document.Lines[1].Start);
        Assert.IsFalse(result.Document.Lines[1].HasExplicitEnd);
        Assert.AreEqual(PanelMelodyStageMode.Hidden, PanelMelodyPolicy.ResolveMode(true, true, result.Document, null, 90, 120));
    }

    [TestMethod]
    public async Task Bug461_DifferentRecordingOtherPlayerAndPlaceholderDoNotHijackTheLookup()
    {
        MakeRecording("[00:00.00]暂无歌词");
        File.WriteAllText(Path.Combine(_folder.FullName, "Song.lrc"), "[00:01.00]Not the same basename");
        Assert.AreEqual(_online.SourceName, (await Service.GetLyricsAsync(Track, default))?.Source);
        File.WriteAllText(Sidecar, "[00:01.00]Private recording");
        foreach (var request in new[] { Track with { Artist = "Other" }, Track with { Album = "Other" },
                     Track with { Title = "Other" }, Track with { SourceAppId = "Spotify.exe" } })
            Assert.AreEqual(_online.SourceName, (await Service.GetLyricsAsync(request, default))?.Source);
        Assert.AreEqual(4, _reads);
        Assert.AreEqual(5, _online.Calls);
    }

    [TestMethod]
    public void Bug461_RejectsUnknownListVersionCueStreamsNetworkAndPartialEntries()
    {
        WriteCurrent(Audio, version: 1);
        Assert.IsNull(MusicPlayer2LocalLyrics.ReadCurrentPath(Recent));
        WriteCurrent(Audio, cue: 3);
        Assert.IsNull(MusicPlayer2LocalLyrics.ReadCurrentPath(Recent));
        foreach (string path in new[] { @"\\host\share\song.mp3", @"C:\song.dat:other.mp3", "https://example.test/song.mp3", @"C:\song.txt" })
        {
            WriteCurrent(path);
            Assert.IsNull(MusicPlayer2LocalLyrics.ReadCurrentPath(Recent));
        }
        WriteCurrent(Audio);
        using (var file = File.OpenWrite(Recent)) file.SetLength(file.Length - 1);
        Assert.IsNull(MusicPlayer2LocalLyrics.ReadCurrentPath(Recent));
    }

    [TestMethod]
    public async Task Bug461_UnsupportedTagFormatCanStillUseTheMatchingFilename()
    {
        string path = Path.Combine(_folder.FullName, "Artist - Song.tak");
        File.WriteAllBytes(path, [1, 2, 3]);
        File.WriteAllText(Path.ChangeExtension(path, ".lrc"), "[00:01.00]The road");
        WriteCurrent(path);
        Assert.AreEqual("LocalSidecar", (await Service.GetLyricsAsync(Track, default))?.Source);
        Assert.AreEqual(0, _online.Calls);
    }

    [TestMethod]
    public async Task Bug461_CancelledTrackCannotFallThroughToOnlineSearch()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new LyricsService(_online)
        {
            LocalLyrics = new(_ => { cancellation.Cancel(); return Recent; })
        };
        try
        {
            await service.GetLyricsAsync(Track, cancellation.Token);
            Assert.Fail("A retired local request returned a result.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        Assert.AreEqual(0, _online.Calls);
    }

    [TestMethod]
    public async Task Bug461_ReopeningChecksNewLocalLyricsWithoutReadingDiskOnEachClockTick()
    {
        MakeRecording();
        var builder = new MediaSnapshotBuilder(Service);
        try
        {
            LyricsResult? Read() => builder.GetLyrics("test", "MusicPlayer2.exe", "Song", "Artist", "Album", 31, 120, false);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            builder.EnrichmentCompleted += () => ready.TrySetResult();
            Read();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(_online.SourceName, Read()?.Source);
            builder.ResetSelectedLyrics();
            File.WriteAllText(Sidecar, "[00:04.00]My own text");
            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Read();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (int i = 0; i < 25; i++) Assert.AreEqual("LocalSidecar", Read()?.Source);
            Assert.AreEqual(2, _reads);
            Assert.AreEqual(1, _online.Calls);
        }
        finally { builder.DisposeStandaloneLyrics(); }
    }
}
