using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Views.Windows.FocusLyricsWindow;

namespace AFMediaBar.Layout.Tests;

/// <summary>专注页的专辑配色和封面交付。 / Artwork and album palette delivery for the Focus page.</summary>
[TestClass]
public sealed class FocusAlbumPaletteTests
{
    private static MediaSnapshot Song(int rgb)
    {
        var pixels = Enumerable.Repeat(unchecked((int)0xFF000000) | rgb, 36 * 36).ToArray();
        var art = BitmapSource.Create(36, 36, 96, 96, PixelFormats.Bgra32, null, pixels, 36 * 4);
        art.Freeze();
        return MediaSnapshot.Disconnected with { IsConnected = true, Artwork = art, Artist = "孙燕姿" };
    }

    private static AlbumSleeve? Select(MediaSnapshot song, AlbumSleeve? previous = null) =>
        AlbumSleeve.Select(song, previous, useInk: true, soften: false, highContrast: false);

    [TestMethod]
    public async Task Bug674_LateQqTimingReusesThePreparedCover()
    {
        var song = Song(0x657DA7) with { IsPlaying = true, SourceId = "Tencent.QQMusic", Duration = 200.5 };
        var cover = Select(song)!;
        await cover.PrepareAsync();
        var document = new LyricDocument([new LyricLine(21.715, 25, "第一句")], LyricsSyncType.LineSynced, "Lrc");
        var timed = song with { Position = 2.9, Lyrics = new LyricsResult("QQMusic", document) };
        var next = Select(timed, cover)!;
        Assert.AreSame(cover, next);
        Assert.AreSame(cover.Data, next.Data);
        Assert.IsTrue(next.Data.Length > 0);
        Assert.IsNotNull(next.Palette);
    }

    [TestMethod]
    public async Task Bug673_UnscaledDecodedCoverCanBePrintedOnAnotherThread()
    {
        var source = BitmapSource.Create(640, 640, 96, 96, PixelFormats.Bgra32, null, new byte[640 * 640 * 4], 640 * 4);
        var data = EncodeSleeve(source);
        using var stream = new System.IO.MemoryStream(Convert.FromBase64String(data[(data.IndexOf(',') + 1)..]));
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        var print = await Task.Factory.StartNew(() => EncodeSleeve(frame),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        StringAssert.StartsWith(print, "data:image/jpeg;base64,");
    }

    [TestMethod]
    [DataRow(0xDA4918)]
    [DataRow(0x548DF3)]
    [DataRow(0xB7B7B7)]
    public async Task OriginalCoverProducesTheStandardCardFieldWithoutOpeningACard(int rgb)
    {
        var song = Song(rgb);
        var sleeve = Select(song)!;
        Assert.AreSame(sleeve, Select(song with { Position = 2 }, sleeve));
        await sleeve.PrepareAsync();
        var pigment = CapsuleGlowPolicy.ExtractArtworkProgressColors(song.Artwork);
        var accent = PanelArtworkPalettePolicy.Resolve(song.Artwork).Accent;
        var raw = PanelColorFieldPolicy.ResolveCardStage(song.Artwork, accent, pigment?.Secondary,
            PlayerVisualTheme.Default, highContrast: false);
        var card = PanelColorFieldPolicy.FinishAlbumSurface(raw,
            raw.PrintInk ?? (pigment is { IsChromatic: true } colors ? colors.Primary : null));
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        Assert.AreEqual(new AlbumPalette(Hex(card.FieldStart), Hex(card.FieldMid), Hex(card.FieldEnd),
            Hex(card.OuterAura), Hex(card.LyricSung), card.IsLightSurface), sleeve.Palette);
        Assert.AreSame(sleeve, Select(song with { IsPlaying = true, Title = "同一专辑的下一首" }, sleeve));
        StringAssert.StartsWith(sleeve.Data, "data:image/jpeg;base64,");
        if (rgb == 0xB7B7B7) Assert.IsNull(sleeve.Accent);
    }

    [TestMethod]
    public async Task LateAlbumNameReusesTheJpegAndAppliesTheMatchingEdition()
    {
        var song = Song(0x8073C2) with { Artist = "Taylor Swift" };
        var first = Select(song)!;
        await first.PrepareAsync();
        var named = song with { QQAlbumTitle = "Lover" };
        var pink = Select(named, first)!;
        Assert.AreNotSame(first, pink);
        Assert.IsNull(pink.Palette);
        await pink.PrepareAsync();
        Assert.AreSame(first.Data, pink.Data);
        Assert.AreSame(pink, Select(named with { Position = 25 }, pink));
        Assert.AreEqual("#FFC7D3", pink.Palette!.Mid);
        Assert.AreEqual("#791F3E", pink.Palette.Ink);
        Assert.IsTrue(pink.Palette.Light);

        var red = Select(named with { LyricsAlbum = "Red" }, pink)!;
        await red.PrepareAsync();
        Assert.AreEqual("#9E0A2D", red.Palette!.Mid);
        Assert.IsFalse(red.Palette.Light);
        var other = Select(named with { Artist = "Another artist" }, red)!;
        await other.PrepareAsync();
        Assert.AreEqual(first.Palette, other.Palette);
    }

    [TestMethod]
    public async Task MissingOrDisconnectedArtClearsThePreviousRequestAndALateResultStaysWithItsOwner()
    {
        var previous = Select(Song(0xBB4411))!;
        var nextTrack = Song(0x194699);
        var missing = Select(nextTrack with { Artwork = null }, previous);
        Assert.IsNull(missing);
        var current = Select(nextTrack, missing)!;
        Assert.AreEqual("", current.Data);
        Assert.IsNull(current.Palette);
        await current.PrepareAsync();
        var latest = current.Palette;
        await previous.PrepareAsync();
        Assert.AreNotEqual(previous.Palette, latest);
        Assert.AreSame(latest, current.Palette);
        Assert.IsNull(Select(nextTrack with { IsConnected = false }, current));
    }

    [TestMethod]
    public async Task PaletteHonorsTheStandardCardsSoftAndHighContrastPreferences()
    {
        var song = Song(0x8073C2) with { Artist = "Taylor Swift", QQAlbumTitle = "Midnights" };
        var normal = Select(song)!;
        await normal.PrepareAsync();
        var soft = AlbumSleeve.Select(song, normal, useInk: true, soften: true, highContrast: false)!;
        await soft.PrepareAsync();
        var high = AlbumSleeve.Select(song, soft, useInk: true, soften: true, highContrast: true)!;
        await high.PrepareAsync();
        var generic = Select(song with { Artist = "Other" })!;
        await generic.PrepareAsync();
        var json = JsonSerializer.SerializeToElement(normal.Palette, JsonSerializerOptions.Web);
        Assert.AreEqual("#102D64", json.GetProperty("mid").GetString());
        Assert.IsFalse(json.GetProperty("light").GetBoolean());
        Assert.AreNotEqual(normal.Palette, soft.Palette);
        Assert.AreNotEqual(normal.Palette, high.Palette);
        Assert.AreNotEqual(soft.Palette, high.Palette);
        Assert.AreNotEqual(generic.Palette, normal.Palette);
    }
}
