using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证播放器默认与单曲偏移的完整范围。 / Covers the full range of per-player and per-track lyric timing.</summary>
[TestClass]
[DoNotParallelize]
public sealed class LyricTimingDeltaTests
{
    [TestMethod]
    public void Bug542_DefaultChangesNeverPublishAnIntermediateTrackOffset()
    {
        const string song = "KuGou:duet";
        const string source = "KuGou.exe";
        var player = LyricTimingPolicy.CreatePlayerKey(source);
        var previous = SettingsManager.Current;
        var seen = new List<int>();
        void Observe(object? sender, SettingsChangedEventArgs e)
        {
            if (e.PropertyName is nameof(AppSettings.PlayerLyricTimingOffsets) or nameof(AppSettings.LyricTimingOffsets))
                seen.Add(LyricTimingPolicy.ResolveEffectiveOffsetTenths(song, source));
        }

        try
        {
            SettingsManager.Replace(new AppSettings());
            LyricTimingPolicy.ApplyTrackEffectiveOffset(song, player, 6);
            SettingsManager.SettingsChanged += Observe;
            LyricTimingPolicy.SaveAsPlayerDefault(song, player, 6);
            Assert.IsTrue(seen.Count > 0 && seen.All(value => value == 6), string.Join(",", seen));

            LyricTimingPolicy.ApplyTrackEffectiveOffset(song, player, 0);
            seen.Clear();
            LyricTimingPolicy.ClearPlayerDefault(song, player);
            Assert.IsTrue(seen.Count > 0 && seen.All(value => value == 0), string.Join(",", seen));

            LyricTimingPolicy.SaveAsPlayerDefault(null, player, 6);
            LyricTimingPolicy.ApplyTrackEffectiveOffset(song, player, 4);
            Assert.AreEqual(-2, LyricTimingPolicy.ClearPlayerDefault(song, player));
        }
        finally
        {
            SettingsManager.SettingsChanged -= Observe;
            SettingsManager.Replace(previous);
        }
    }

    [TestMethod]
    public void Bug192_EveryVisibleOffsetIsReachableAgainstEveryPlayerDefault()
    {
        for (var player = LyricTimingAdjustment.MinimumTenths; player <= LyricTimingAdjustment.MaximumTenths; player++)
        for (var desired = LyricTimingAdjustment.MinimumTenths; desired <= LyricTimingAdjustment.MaximumTenths; desired++)
        {
            var delta = LyricTimingPolicy.ComputeTrackDeltaTenths(desired, player);
            Assert.AreEqual(desired, LyricTimingPolicy.ResolveEffectiveOffsetTenths(delta, player));
        }
    }

    [TestMethod]
    public void Bug192_BothExtremesSurviveRestartAndResetWithoutChangingLegacyKeys()
    {
        const string songA = "QQMusic:mid:a";
        const string songB = "NetEase:222";
        var qq = LyricTimingPolicy.CreatePlayerKey(QQMusicPlaybackMonitor.SourceId);
        var other = LyricTimingPolicy.CreatePlayerKey("cloudmusic.exe");
        var previous = SettingsManager.Current;
        var folder = Directory.CreateTempSubdirectory("Melos-Timing-");
        try
        {
            using (var persistence = new SettingsPersistenceService(folder.FullName))
            {
                File.WriteAllText(persistence.SettingsPath, $$$"""
                    {"schemaVersion": {{{SettingsPersistenceService.CurrentSchemaVersion}}}, "settings": {"lyricTimingOffsets": {"QQMusic:mid:legacy": 12} } }
                    """);
                persistence.Initialize();
                Assert.AreEqual(12, SettingsManager.GetLyricTimingOffset("QQMusic:mid:legacy"));
                LyricTimingPolicy.SaveAsPlayerDefault(songA, qq, 100);
                LyricTimingPolicy.SaveAsPlayerDefault(songB, other, -100);
                Assert.AreEqual(-100, LyricTimingPolicy.ApplyTrackEffectiveOffset(songA, qq, -100));
                Assert.AreEqual(100, LyricTimingPolicy.ApplyTrackEffectiveOffset(songB, other, 100));
                persistence.Flush();
            }
            SettingsManager.Replace(new AppSettings());
            using var restored = new SettingsPersistenceService(folder.FullName);
            restored.Initialize();
            Assert.AreEqual(-200, SettingsManager.GetLyricTimingOffset(songA));
            Assert.AreEqual(200, SettingsManager.GetLyricTimingOffset(songB));
            Assert.AreEqual(-100, LyricTimingPolicy.ResolveEffectiveOffsetTenths(songA, "QQMusic.exe"));
            Assert.AreEqual(100, LyricTimingPolicy.ResolveEffectiveOffsetTenths(songB, "cloudmusic.exe"));
            Assert.AreEqual(100, LyricTimingPolicy.ResolveEffectiveOffsetTenths("QQMusic:mid:new", "QQMusic.exe"));
            Assert.AreEqual(12, SettingsManager.GetLyricTimingOffset("QQMusic:mid:legacy"));
            Assert.AreEqual(100, LyricTimingPolicy.ResetTrackOrPlayerOffset(songA, qq));
            Assert.AreEqual(0, SettingsManager.GetLyricTimingOffset(songA));
            Assert.AreEqual(-100, LyricTimingPolicy.ResetTrackOrPlayerOffset(songB, other));
        }
        finally
        {
            SettingsManager.Replace(previous);
            folder.Delete(recursive: true);
        }
    }
}
