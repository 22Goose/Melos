using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 用常见问句核对目的地，不允许为了命中而丢掉限制词。
/// Checks question-style settings queries without losing constraints or inventing controls.
/// </summary>
[TestClass]
public sealed class SettingsQuestionSearchTests
{
    [DataTestMethod]
    [DataRow("桌面卡片怎么打开？", "DesktopCard.Settings.Open.Title")]
    [DataRow("桌面卡片怎麼開啟？", "DesktopCard.Settings.Open.Title")]
    [DataRow("How do I open the desktop card?", "DesktopCard.Settings.Open.Title")]
    [DataRow("HOW CAN I turn off the desktop card?", "DesktopCard.Settings.Open.Title")]
    [DataRow("桌面卡片如何恢复位置", "DesktopCard.Settings.ResetPosition.Title")]
    [DataRow("请问，胶囊怎么隐藏？", "DisplayModes.Placement.Row.Enabled.Title")]
    [DataRow("請問，膠囊怎麼隱藏？", "DisplayModes.Placement.Row.Enabled.Title")]
    [DataRow("How do I set a fixed width?", "DisplayModes.Width.Row.Fixed.Title")]
    [DataRow("频谱如何关闭", "Media.Spectrum.Visible.Title")]
    [DataRow("进度条怎么拖动", "DisplayModes.Row.CapsuleProgressSeek.Title")]
    [DataRow("怎麼顯示歌詞？", "Lyrics.Row.ShowLyrics.Title")]
    [DataRow("怎么打开双行歌词？", "Lyrics.Row.TwoLine.Title")]
    [DataRow("如何同步歌词", "Panel.LyricTiming.Title")]
    [DataRow("How to start with Windows?", "About.Row.Startup.Title")]
    public void Bug309_QuestionsStillIdentifyTheSpecificAction(string query, string target)
    {
        foreach (var language in Languages)
        {
            var first = SettingsSearchPolicy.Search(query, SettingsSearchIndex.Build(language)).FirstOrDefault();
            Assert.AreEqual(target, first.TargetKey, $"{language} / {query}");
        }
    }

    [DataTestMethod]
    [DataRow("怎么显示出来")]
    [DataRow("怎麼顯示出來")]
    [DataRow("show again")]
    public void Bug309_GenericRecoveryOffersBothPlayerSurfaces(string query)
    {
        foreach (var language in Languages)
        {
            var hits = SettingsSearchPolicy.Search(query, SettingsSearchIndex.Build(language));
            CollectionAssert.AreEqual(new[] { "DisplayModes.Placement.Row.Enabled.Title", "DesktopCard.Settings.Open.Title" },
                hits.Take(2).Select(h => h.TargetKey).ToArray());
        }
    }

    [DataTestMethod]
    [DataRow("托盘滚轮怎么切歌")]
    [DataRow("如何自动接管网页")]
    [DataRow("怎么显示歌词xyz")]
    [DataRow("How do I show the lyrics zzzz?")]
    [DataRow("How to")]
    [DataRow("How do I?")]
    [DataRow("请问，怎么？")]
    [DataRow("如何")]
    public void Bug309_UnsupportedAndIncompleteQuestionsDoNotGuess(string query)
    {
        foreach (var language in Languages)
            Assert.AreEqual(0, SettingsSearchPolicy.Search(query, SettingsSearchIndex.Build(language)).Count,
                $"{language} / {query}");
    }

    [TestMethod]
    public void Bug309_LiteralLabelsAndAvailabilityRemainAuthoritative()
    {
        var entry = new SettingsSearchEntry(SettingsPageKey.Application, 0, "应用", "滚轮怎么用", "", [])
            { GroupKey = "example", TargetKey = "Update.Portable.Title" };
        SettingsSearchEntry[] entries = [entry];
        Assert.AreEqual("Update.Portable.Title", SettingsSearchPolicy.Search("滚轮怎么用？", entries).Single().TargetKey);
        entries[0] = entry with { Title = "更新便携版" };
        Assert.AreEqual("Update.Portable.Title", SettingsSearchPolicy.Search("如何更新便携版？", entries).Single().TargetKey);
        Assert.AreEqual(0, SettingsSearchPolicy.Search("如何更新便携版？", entries, isPortable: false).Count);
        Assert.AreEqual(0, SettingsSearchPolicy.Search("How to 播放？", entries).Count);
    }

    private static readonly LocalizationLanguage[] Languages =
        [LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English];
}
