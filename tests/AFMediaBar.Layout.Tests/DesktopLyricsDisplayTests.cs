using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>离线验证桌面卡片歌词行和跳转时间。 / Checks desktop card lyric rows and seek targets offline.</summary>
[TestClass]
[DoNotParallelize]
public sealed class DesktopLyricsDisplayTests
{
    private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type CardType = typeof(DesktopMusicCardWindow);
    private readonly object _card = RuntimeHelpers.GetUninitializedObject(CardType);

    private void Set(string name, object value) => CardType.GetField(name, Members)!.SetValue(_card, value);
    private T Get<T>(string name) => (T)CardType.GetField(name, Members)!.GetValue(_card)!;

    [STATestMethod]
    [DataRow(LyricsLanguageMode.Bilingual)]
    [DataRow(LyricsLanguageMode.OriginalOnly)]
    [DataRow(LyricsLanguageMode.TranslationFirst)]
    public void Bug204_DraggingAcrossIntrosAndGapsKeepsOnePreviewAndCorrectButtonTargets(LyricsLanguageMode mode)
    {
        // Use WPF controls without opening a window, creating a session, or sending seek requests.
        foreach (var field in CardType.GetFields(Members))
        {
            if (field.FieldType == typeof(TextBlock) || field.FieldType == typeof(Button) ||
                field.FieldType == typeof(LyricScrollViewport) ||
                field.Name is "ProgressSlider" or "BarProgressHitHost" or "BarProgressFill" or "SquareProgressHitHost" or "SquareProgressFill")
                field.SetValue(_card, Activator.CreateInstance(field.FieldType));
        }
        foreach (var field in CardType.GetFields(Members).Where(f => f.FieldType == typeof(LyricScrollViewport)))
            Get<LyricScrollViewport>(field.Name).Child = Get<TextBlock>(field.Name[..^"Viewport".Length]);
        Set("_isSeeking", true);
        Set("_activeStyle", DesktopCardStyle.PortraitVinyl);
        Set("_lyricsVisible", true);
        Set("_lyricPresenter", new LyricLinePresenter());
        var lyrics = new LyricsResult("Fake", new LyricDocument([
            new LyricLine(5, 8, "First") { Translation = "第一句" },
            new LyricLine(8, 10, ""),
            new LyricLine(10, 11, "Alternate"),
            new LyricLine(10, 12, "Next") { Translation = "第二句" },
            new LyricLine(12, 14, "Next") { Translation = "第二句" },
            new LyricLine(14, 16, " ")
        ], LyricsSyncType.LineSynced, "LRC"));
        var song = MediaSnapshot.Disconnected with
        {
            IsConnected = true, SourceId = "Fake", Title = "Song", Artist = "Singer", Duration = 16,
            Lyrics = lyrics, CanSeek = true
        };
        void Drag(double seconds, bool seekable = true)
        {
            Set("_snapshot", song with { CanSeek = seekable });
            Get<Slider>("ProgressSlider").Value = seconds / song.Duration;
            CardType.GetMethod("UpdateTimingAndLyrics", Members)!.Invoke(_card, [true]);
        }
        void CheckNext(string text, double? expectedSeek)
        {
            Assert.AreEqual(text, Get<TextBlock>("NextLyricText").Text);
            Assert.AreEqual(text, Get<TextBlock>("WideNextLyricText").Text);
            Assert.AreEqual(text.Length > 0, Get<Button>("NextLyricButton").Visibility == Visibility.Visible);
            Assert.AreEqual(expectedSeek, Get<double?>("_nextLyricSeekSeconds"));
            Assert.AreEqual(expectedSeek.HasValue, Get<Button>("NextLyricButton").IsEnabled);
            Assert.AreEqual(expectedSeek.HasValue, Get<Button>("WideNextLyricButton").IsEnabled);
        }

        var previous = SettingsManager.Current;
        try
        {
            SettingsManager.Replace(new AppSettings { LyricsLanguageMode = mode });
            const string first = "First", next = "Next";
            var translation = mode == LyricsLanguageMode.OriginalOnly ? "" : "第一句";
            Drag(0);
            CheckNext(first, 5);
            Assert.AreNotEqual(first, Get<TextBlock>("CurrentLyricText").Text);
            Assert.AreNotEqual(first, Get<TextBlock>("WideCurrentLyricText").Text);
            Assert.AreEqual(translation, Get<TextBlock>("WideNextSubText").Text);

            Assert.IsTrue(Get<TextBlock>("WideNextLyricText").Opacity > Get<TextBlock>("WideCurrentLyricText").Opacity);
            Assert.IsTrue(Get<TextBlock>("WideNextSubText").Opacity > Get<TextBlock>("WideCurrentLyricText").Opacity);
            Drag(6);
            Assert.IsTrue(Get<TextBlock>("WideNextLyricText").Opacity < Get<TextBlock>("WideCurrentLyricText").Opacity);
            Assert.AreEqual(first, Get<TextBlock>("CurrentLyricText").Text);
            Assert.AreEqual(translation, Get<TextBlock>("CurrentSubLyricText").Text);
            Assert.AreEqual(translation, Get<TextBlock>("WideCurrentSubText").Text);
            Assert.AreEqual(first, Get<TextBlock>("BarPrimaryText").Text);
            Assert.AreEqual(translation.Length > 0 ? translation : next, Get<TextBlock>("BarSecondaryText").Text);
            Assert.AreEqual(first, Get<TextBlock>("SquareLyricText").Text);
            CheckNext(next, 10);
            Drag(9);
            CheckNext(next, 10);
            Assert.AreNotEqual(next, Get<TextBlock>("CurrentLyricText").Text);
            Assert.AreEqual(5d, Get<double?>("_prevLyricSeekSeconds"));
            Drag(10);
            Assert.AreEqual(next, Get<TextBlock>("CurrentLyricText").Text);
            Assert.AreEqual(5d, Get<double?>("_prevLyricSeekSeconds"));
            CheckNext(next, 12); // genuinely repeated chorus
            Drag(15);
            Assert.AreEqual("♪", Get<TextBlock>("CurrentLyricText").Text);
            Assert.AreEqual("", Get<TextBlock>("WideCurrentSubText").Text);
            CheckNext("", null);
            Assert.AreEqual(12d, Get<double?>("_prevLyricSeekSeconds"));
            Drag(2, seekable: false);
            CheckNext(first, null);
            Assert.AreNotEqual(first, Get<TextBlock>("CurrentLyricText").Text);
        }
        finally { SettingsManager.Replace(previous); }
    }
}
