using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static AFMediaBar.Classes.Services.PanelColorFieldPolicy;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class TaylorSwiftCardTests
{
    private static BitmapSource Sleeve(params int[] colors)
    {
        const int size = 36;
        int[] pixels = new int[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            int cell = i / size / 12 * 3 + i % size / 12;
            pixels[i] = unchecked((int)0xFF000000) | colors[cell % colors.Length];
        }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static ColorFieldPalette Card(string? title, string artist = "Taylor Swift", BitmapSource? artwork = null)
    {
        var raw = ResolveCardStage(artwork ?? Sleeve(0x8073C2), Colors.Blue, null, PlayerVisualTheme.Default,
            highContrast: false, new CardAlbum(artist, title));
        return FinishAlbumSurface(raw, raw.PrintInk ?? Colors.Blue);
    }

    [TestMethod]
    [DataRow("Taylor Swift", true)]
    [DataRow("Fearless", true)]
    [DataRow("Fearless (Platinum Edition)", false)]
    [DataRow("Fearless (Taylor's Version)", true)]
    [DataRow("Speak Now", false)]
    [DataRow("Speak Now (Deluxe Edition)", false)]
    [DataRow("Speak Now (Taylor’s Version)", false)]
    [DataRow("Speak Now - World Tour Live", false)]
    [DataRow("Red", false)]
    [DataRow("Red (Deluxe Edition)", false)]
    [DataRow("Red (Taylor’s Version)", false)]
    [DataRow("1989", true)]
    [DataRow("1989 (Deluxe Edition)", true)]
    [DataRow("1989 (Taylor’s Version) [Deluxe]", true)]
    [DataRow("reputation", false)]
    [DataRow("Lover (Live From Paris)", false)]
    [DataRow("folklore (deluxe version)", true)]
    [DataRow("folklore: the long pond studio sessions", false)]
    [DataRow("evermore (deluxe version)", false)]
    [DataRow("Midnights (3am Edition)", false)]
    [DataRow("Midnights (The Til Dawn Edition)", false)]
    [DataRow("THE TORTURED POETS DEPARTMENT", true)]
    [DataRow("THE TORTURED POETS DEPARTMENT: THE ANTHOLOGY", false)]
    [DataRow("The Life of a Showgirl", false)]
    [DataRow("The Life of a Showgirl + “A Look Behind the Curtain”", false)]
    [DataRow("The Life of a Showgirl (Track by Track Version)", true)]
    [DataRow("The Life of a Showgirl + Acoustic Collection", true)]
    [DataRow("The Life of a Showgirl: The Encore", false)]
    [DataRow("Patient Zero - Single", true)]
    [DataRow("Elizabeth Taylor", true)]
    [DataRow("Opalite - Single", false)]
    [DataRow("I Knew It, I Knew You (From \"Toy Story 5\") - Single", true)]
    [DataRow("Christmas Tree Farm", false)]
    [DataRow("The Taylor Swift Holiday Collection - EP", false)]
    public void EditionKeepsLyricsLegibleAcrossTheSurface(string title, bool light)
    {
        var p = Card(title);
        Assert.IsTrue(p.IsEdition);
        Assert.AreEqual(light, p.IsLightSurface);
        Assert.IsFalse(p.UsesCloudPink);
        Assert.IsNotNull(p.PaperRailInk);
        foreach (var surface in new[] { p.FieldStart, p.FieldMid, p.FieldEnd, p.Orb1Core, p.Orb2Core, p.Orb3Core })
        {
            var ink = p.LyricUnsung;
            byte Channel(byte fg, byte bg) => (byte)Math.Round((fg * ink.A + bg * (255 - ink.A)) / 255d);
            var unsung = Color.FromRgb(Channel(ink.R, surface.R), Channel(ink.G, surface.G), Channel(ink.B, surface.B));
            foreach (var text in new[] { p.LyricSung, p.LyricPeak, unsung })
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(text, surface) >= 4.5, $"{text} on {surface}");
        }
        Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(p.OrbButtonInk, p.OrbButtonStart) > 4.5);
    }

    [TestMethod]
    public void PinkStaysPaleAndOtherEditionsKeepTheirOwnColors()
    {
        var pink = Card("Lover", "泰勒·斯威夫特");
        Assert.IsTrue(pink.UsesCloudPink);
        Assert.AreEqual(Color.FromRgb(255, 199, 211), pink.FieldMid);
        Assert.AreEqual(Color.FromRgb(255, 230, 235), pink.LyricSung);
        Assert.IsFalse(Soften(pink).UsesCloudPink);
        var red = Card("Red (Taylor’s Version)", "Taylor Swift / Ed Sheeran").FieldMid;
        Assert.IsTrue(red.R > red.B * 2 && red.R > red.G * 2);
        var night = Card("Midnights", "taylor swift").FieldMid;
        Assert.IsTrue(night.B > night.R * 2);
        Assert.AreNotEqual(Card("The Life of a Showgirl").FieldMid, Card("The Life of a Showgirl: The Encore").FieldMid);
    }

    [TestMethod]
    public void SkySleeveDisambiguatesAReissueWhenAlbumIsMissingOrAbbreviated()
    {
        // Rounded nine-region means from a compressed sky cover. No photo fixture.
        var sky = Sleeve(0x83A1B6, 0x95A3AC, 0x96B1C3, 0x9CAEBB, 0x8D5E48, 0xA0A8AF, 0xB4B5B5, 0xB19B8B, 0xC4A995);
        var expected = Card("1989 (Taylor's Version)");
        Assert.AreNotEqual(Card("1989"), expected);
        Assert.AreEqual(expected, Card(null, artwork: sky));
        Assert.AreEqual(expected, Card("1989", artwork: sky));
        Assert.IsFalse(Card("1989", "Taylor Swift Tribute Band", sky).IsEdition);
        Assert.IsFalse(Card("1989", "Another Artist", sky).IsEdition);
        Assert.IsFalse(Card(null, artwork: Sleeve(0x9CAEBB)).IsEdition);
    }

    [TestMethod]
    public void NoAlbumOverridesForManualThemesOrHighContrast()
    {
        var art = Sleeve(0xABCDEF);
        var album = new CardAlbum("Taylor Swift", "Lover");
        Assert.IsFalse(ResolveCardStage(null, Colors.Red, null, PlayerVisualTheme.Default, false, album).IsEdition);
        Assert.IsFalse(ResolveCardStage(art, Colors.Red, null, PlayerVisualTheme.Default, true, album).IsEdition);
        Assert.IsFalse(ResolveCardStage(art, Colors.Red, null, PlayerVisualTheme.SolidColor, false, album).IsEdition);
        Assert.IsFalse(Card("Red - Live Tribute").IsEdition);
        Assert.AreEqual(Card("Red", "Other"), Card(null, "Other"));
    }

    [TestMethod]
    public void LateAlbumNameRepaintsTheSameSleeveOnce()
    {
        var before = MediaSnapshot.Disconnected with { Artist = "Taylor Swift", Artwork = Sleeve(0x778899) };
        var named = before with { QQAlbumTitle = "Lover" };
        Assert.IsFalse(TaskbarFullPanelWindow.IsTimelineOnlyUpdate(before, named));
        Assert.IsTrue(TaskbarFullPanelWindow.IsTimelineOnlyUpdate(named, named with { Position = 12 }));
        Assert.IsTrue(CardAlbum.From(named).ChangesPalette(CardAlbum.From(named with { Artist = "Other" })));
    }
}
