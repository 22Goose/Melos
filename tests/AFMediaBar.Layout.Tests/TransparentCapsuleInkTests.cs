using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>自动文字叠在实际任务栏上的可读性。 / Automatic ink over the sampled taskbar.</summary>
[TestClass, DoNotParallelize]
public sealed class TransparentCapsuleInkTests
{
    private static MediaSnapshot Track(uint argb)
    {
        var art = BitmapSource.Create(40, 40, 96, 96, PixelFormats.Bgra32, null,
            Enumerable.Repeat(argb, 40 * 40).ToArray(), 160);
        art.Freeze();
        return MediaSnapshot.Disconnected with
        {
            IsConnected = true, IsPlaying = true, Title = "Moon", SourceId = "local.fixture", Artwork = art
        };
    }

    [STATestMethod]
    public void Bug438_ObscuredTitleClearsTheLastSampleAndRejectsALateResult()
    {
        if (SystemParameters.HighContrast) Assert.Inconclusive("The system controls high contrast ink.");
        var saved = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings();
            var bar = new TaskBarMediaControl();
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            bar.UpdateSongInfo(Track(0xFF181C24) with { Artwork = null });
            var title = (TextBlock)bar.FindName("SongTitle");
            Color Ink() => ((SolidColorBrush)title.Foreground).Color;
            using var session = new AdaptiveForegroundSamplingSession(new ScreenBackgroundSampler(), bar.Dispatcher,
                () => null, bar.ApplyAdaptiveForegroundDecision);
            WindowsThemeDetector.GetWindowsTheme(out _, out var theme);
            var expected = theme == WindowsThemeDetector.ThemeMode.Dark ? Colors.White : CapsuleContrastPolicy.DarkText;
            var old = PlayerForegroundPolicy.Resolve([expected]);
            session.ApplyIfCurrent(0, old);
            Assert.AreNotEqual(expected, Ink());
            session.ResetForThemeChange(bar.ApplyAppearanceSettings);
            Assert.AreEqual(expected, Ink());
            session.ApplyIfCurrent(0, old);
            Assert.AreEqual(expected, Ink());
            session.ApplyIfCurrent(1, old);
            Assert.AreNotEqual(expected, Ink());
        }
        finally { SettingsManager.Current = saved; }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SamePolarityCanRequireDifferentInkOnMoveAndSongChange(bool exposed)
    {
        if (SystemParameters.HighContrast) Assert.Inconclusive("The system controls high contrast ink.");
        var saved = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings();
            var bar = new TaskBarMediaControl();
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            var title = (TextBlock)bar.FindName("SongTitle");
            var dark = Track(0xFF181C24);
            var light = Track(0xFFF2F4F8);
            var sample = Color.FromRgb(144, 144, 144);
            Color Ink() => ((SolidColorBrush)title.Foreground).Color;
            void Check(Color background)
            {
                var text = CapsuleContrastPolicy.Composite(Ink(), background);
                Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(text, background) >= 4.5,
                    $"Foreground {Ink()} on {background}");
            }

            var bright = PlayerForegroundPolicy.Resolve([Colors.White], null, exposed);
            var middle = PlayerForegroundPolicy.Resolve([sample], bright, exposed);
            Assert.AreEqual(bright?.UsesLightText, middle?.UsesLightText);
            Assert.AreEqual(bright?.NeedsContrastShadow, middle?.NeedsContrastShadow);
            bar.ApplyAdaptiveForegroundDecision(bright);
            bar.UpdateSongInfo(dark);
            var albumInk = Ink();
            Check(Colors.White);

            bar.ApplyAdaptiveForegroundDecision(middle);
            Check(sample);
            Assert.AreEqual(CapsuleContrastPolicy.DarkText, Ink());
            var stable = title.Foreground;
            foreach (byte gray in new byte[] { 145, 143, 144 })
            {
                bar.ApplyAdaptiveForegroundDecision(PlayerForegroundPolicy.Resolve([Color.FromRgb(gray, gray, gray)], middle, exposed));
                Assert.AreSame(stable, title.Foreground);
            }
            bar.ApplyAdaptiveForegroundDecision(middle);
            bar.UpdateSongInfo(light);
            Check(sample);
            Assert.AreNotEqual(CapsuleContrastPolicy.DarkText, Ink(), "Keep readable cover ink.");
            bar.UpdateSongInfo(dark);
            Check(sample);
            bar.ApplyAdaptiveForegroundDecision(bright);
            Assert.AreEqual(albumInk, Ink());
        }
        finally { SettingsManager.Current = saved; }
    }

    [STATestMethod]
    [DataRow(CapsuleBackgroundMode.Transparent, true)]
    [DataRow(CapsuleBackgroundMode.Transparent, false)]
    [DataRow(CapsuleBackgroundMode.AlbumColor, false)]
    public void MidtonesUseReadableAutomaticInkWithoutOverridingManualChoices(CapsuleBackgroundMode mode, bool withCover)
    {
        if (SystemParameters.HighContrast) Assert.Inconclusive("The system controls high contrast ink.");
        var saved = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings
            {
                TaskbarExperience = TaskbarExperienceSettings.Default with { CapsuleBackgroundMode = mode }
            };
            var bar = new TaskBarMediaControl();
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            var track = Track(0xFFF2F4F8);
            bar.UpdateSongInfo(withCover ? track : track with { Artwork = null });
            var title = (TextBlock)bar.FindName("SongTitle");
            Color Ink() => ((SolidColorBrush)title.Foreground).Color;
            foreach (byte gray in new byte[] { 108, 116, 120, 126, 128, 132, 144, 160 })
            {
                var bg = Color.FromRgb(gray, gray, gray);
                bar.ApplyAdaptiveForegroundDecision(PlayerForegroundPolicy.Resolve([bg], null, exposed: true));
                Assert.IsTrue(CapsuleContrastPolicy.Legible(Ink(), Colors.Transparent, bg, 1), $"Foreground {Ink()} on {bg}");
            }
            var prior = new PlayerForegroundDecision(true, false);
            foreach (byte gray in new byte[] { 118, 119, 120, 125, 130, 134, 119, 118, 117 })
            {
                var bg = Color.FromRgb(gray, gray, gray);
                prior = PlayerForegroundPolicy.Resolve([bg], prior, exposed: false)!.Value;
                bar.ApplyAdaptiveForegroundDecision(prior);
                Assert.IsTrue(CapsuleContrastPolicy.Legible(Ink(), Colors.Transparent, bg, 1));
                if (gray == 119 && withCover)
                {
                    Assert.AreEqual(Colors.Black, Ink());
                    Assert.AreSame(VinylPlaceholder.RimBrush(false, false, true),
                        ((Border)bar.FindName("SongImageBorder")).BorderBrush);
                }
            }
            var surface = Color.FromRgb(137, 137, 137);
            bar.ApplyAdaptiveForegroundDecision(PlayerForegroundPolicy.Resolve([surface], new(false, true), exposed: false));
            var shadow = (DropShadowEffect)title.Effect;
            var behind = CapsuleContrastPolicy.Composite(shadow.Color, surface, shadow.Opacity);
            var text = CapsuleContrastPolicy.Composite(Ink(), behind);
            Assert.IsTrue(PanelArtworkPalettePolicy.ContrastRatio(text, surface) >= 4.5);

            foreach (var choice in new[] { PlayerForegroundMode.LightText, PlayerForegroundMode.DarkText })
            {
                var settings = SettingsManager.Current;
                settings.Appearance = settings.Appearance with { PlayerForegroundMode = choice };
                bar.ApplyAppearanceSettings();
                Assert.AreEqual(choice == PlayerForegroundMode.LightText ? Colors.White : CapsuleContrastPolicy.DarkText, Ink());
            }
        }
        finally { SettingsManager.Current = saved; }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AutomaticLyricInkIsReadableWhenTheCurrentLineReplacesTheTitle(bool exposed)
    {
        if (SystemParameters.HighContrast) Assert.Inconclusive("The system controls high contrast ink.");
        var saved = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings { LyricsEnabled = true };
            var bar = new TaskBarMediaControl();
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            var lyrics = (TextBlock)bar.FindName("SongLyrics");
            var song = Track(0xFF181C24) with
            {
                IsPlaying = false, Duration = 180, Position = 12,
                Lyrics = new LyricsResult("Test", LyricsTextParser.Parse("[00:01]Moon"))
            };
            bar.UpdateSongInfo(song);
            Assert.AreEqual(Visibility.Visible, ((Grid)bar.FindName("SongLyricsPanel")).Visibility);
            PlayerForegroundDecision? previous = null;
            foreach (byte gray in new byte[] { 239, 130, 126, 119, 118, 115, 35, 113, 118, 119, 144 })
            {
                var surface = Color.FromRgb(gray, gray, gray);
                previous = PlayerForegroundPolicy.Resolve([surface], previous, exposed);
                bar.ApplyAdaptiveForegroundDecision(previous);
                var ink = ((SolidColorBrush)lyrics.Foreground).Color;
                Assert.IsTrue(CapsuleContrastPolicy.Legible(ink, Colors.Transparent, surface, 1),
                    $"Lyric {ink} on {surface}");
            }
            var readable = ((SolidColorBrush)lyrics.Foreground).Color;
            Assert.AreNotEqual(Colors.Black, readable, "Restore album ink once it becomes readable.");
            Assert.AreNotEqual(CapsuleContrastPolicy.DarkText, readable);
        }
        finally { SettingsManager.Current = saved; }
    }

    [STATestMethod]
    [DataRow(118)]
    [DataRow(133)]
    [DataRow(169)]
    public void AOneLevelOscillationCannotAlternateReadableInks(int low)
    {
        if (SystemParameters.HighContrast) Assert.Inconclusive("The system controls high contrast ink.");
        var saved = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings();
            var bar = new TaskBarMediaControl();
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            bar.UpdateSongInfo(Track(0xFF181C24));
            var title = (TextBlock)bar.FindName("SongTitle");
            PlayerForegroundDecision? previous = null;
            Brush? stable = null;
            for (int i = 0; i < 8; i++)
            {
                byte gray = (byte)(low + i % 2);
                var surface = Color.FromRgb(gray, gray, gray);
                previous = PlayerForegroundPolicy.Resolve([surface], previous, exposed: true);
                bar.ApplyAdaptiveForegroundDecision(previous);
                var ink = (SolidColorBrush)title.Foreground;
                Assert.IsTrue(CapsuleContrastPolicy.Legible(ink.Color, Colors.Transparent, surface, 1));
                if (i == 1) stable = ink;
                if (i > 1) Assert.AreSame(stable, ink);
            }
        }
        finally { SettingsManager.Current = saved; }
    }

    [STATestMethod]
    public void GlassAndInnerLightSnapTogetherWhenTextPolarityChanges()
    {
        if (SystemParameters.HighContrast) Assert.Inconclusive("The system controls high contrast ink.");
        var saved = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings();
            using var host = new HwndSource(new HwndSourceParameters("Capsule contrast", 310, 42)
            {
                PositionX = -32000, PositionY = -32000,
                WindowStyle = unchecked((int)0x90000000), // WS_VISIBLE | WS_POPUP
                ExtendedWindowStyle = 0x08000080 // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            });
            var bar = new TaskBarMediaControl();
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            host.RootVisual = bar;
            bar.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Assert.IsTrue(bar.IsLoaded && bar.IsVisible);
            bar.UpdateSongInfo(Track(0xFF506D9E));

            var glow = (GradientStop)bar.FindName("AmbientGlowGradBloom");
            var title = (TextBlock)bar.FindName("SongTitle");
            PlayerForegroundDecision? sample = null;
            void SetBackdrop(byte tone)
            {
                sample = PlayerForegroundPolicy.Resolve([Color.FromRgb(tone, tone, tone)], sample, exposed: true);
                bar.ApplyAdaptiveForegroundDecision(sample);
            }
            SetBackdrop(239);
            SetBackdrop(119);
            SetBackdrop(118);
            var before = glow.Color;
            Assert.AreEqual(Colors.Black, ((SolidColorBrush)title.Foreground).Color);
            SetBackdrop(117);
            Assert.AreEqual(Colors.White, ((SolidColorBrush)title.Foreground).Color);
            Assert.IsFalse(glow.HasAnimatedProperties, "The old tint cannot fade behind the new text.");
            Assert.AreNotEqual(before, glow.Color);
            host.RootVisual = null;
        }
        finally { SettingsManager.Current = saved; }
    }
}
