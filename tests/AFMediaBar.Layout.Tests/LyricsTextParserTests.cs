using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 歌词文本解析的集成测试：类型识别、逐字时间轴、译文匹配、信息行过滤与无时间轴回落。
/// Integration tests for lyric text parsing: type detection, syllable timelines, translation matching, info-line
/// filtering, and the untimed fallback.
/// </summary>
[TestClass]
public sealed class LyricsTextParserTests
{
    [TestMethod]
    [DataRow("-1200", 16.2)]
    [DataRow("+150", 14.85)]
    [DataRow(" 150 ", 14.85)]
    [DataRow(" -1200 ", 16.2)]
    [DataRow("150", 14.85)]
    [DataRow("15400", -0.4)]
    [DataRow("invalid", 15.0)]
    [DataRow("9999999999", 15.0)]
    [DataRow("-2147483648", 15.0)]
    public void Bug616_LrcOffsetIsSignedMillisecondsAppliedOnce(string offset, double firstStart)
    {
        var lines = LyricsTextParser.Parse(
            $"[offset:{offset}]\n[00:15.00]First\n[00:22.00]Second", filterInfoLines: false).Lines;

        Assert.AreEqual(2, lines.Count);
        Assert.AreEqual(firstStart, lines[0].Start, 0.000001);
        Assert.AreEqual(firstStart + 7, lines[0].End, 0.000001);
        Assert.AreEqual(firstStart + 7, lines[1].Start, 0.000001);
    }

    [TestMethod]
    public void Bug616_JoinedMetadataUsesTheLastOffsetOnceAndKeepsRepeatedStamps()
    {
        var lines = LyricsTextParser.Parse(
            "[ti:Song][offset:150] [offset:-1200]\n[00:15.00][00:22.00]Chorus", filterInfoLines: false).Lines;

        CollectionAssert.AreEqual(new[] { 16.2, 23.2 }, lines.Select(line => line.Start).ToArray());
    }

    [TestMethod]
    public void Bug616_EachStreamHasItsOwnOffsetAndTimedTextStaysLiteral()
    {
        var line = LyricsTextParser.Parse(
            "[ti:Song]\r\n[offset:-1200]\r\n[00:15.00]First [offset:+200]",
            "[offset:+800]\n[00:17.00]第一句",
            "[offset: -700 ]\n[00:15.50]first", filterInfoLines: false).Lines.Single();

        Assert.AreEqual(16.2, line.Start);
        Assert.AreEqual("First [offset:+200]", line.Text);
        Assert.AreEqual("第一句", line.Translation);
        Assert.AreEqual("first", line.Romanization);
    }

    [TestMethod]
    public void Bug616_QrcKeepsNativeWordOffsetWhileMatchingShiftedLrc()
    {
        var line = LyricsTextParser.Parse(
            "[offset:-1200]\n[15000,1000]First(15000,500)word(15500,500)",
            "[offset:+800]\n[00:17.00]第一句", filterInfoLines: false).Lines.Single();

        Assert.AreEqual(16.2, line.Start);
        Assert.AreEqual(16.7, line.Words[1].Start);
        Assert.AreEqual(17.2, line.Words[1].End);
        Assert.AreEqual("第一句", line.Translation);
    }

    [TestMethod]
    public void Bug617_ShortLinesKeepTheirOwnTranslationAndRomanizationWithFallback()
    {
        var lines = LyricsTextParser.Parse(
            "[00:01.00]Hello\n[00:01.35]you\n[00:05.50]there",
            "[00:01.00]你好\n[00:05.50]//",
            "[00:01.35]yu\n[00:05.50]／／", null, null, false,
            "[00:01.35]你\n[00:05.50]此处",
            "[00:01.00]he-lo\n[00:05.50]ther").Lines;

        CollectionAssert.AreEqual(new[] { "你好", "你", "此处" }, lines.Select(line => line.Translation).ToArray());
        CollectionAssert.AreEqual(new[] { "he-lo", "yu", "ther" }, lines.Select(line => line.Romanization).ToArray());
    }

    [TestMethod]
    public void Bug617_SkippedLoadingRowCannotConsumeTheFirstSungLinesTranslation()
    {
        var lines = LyricsTextParser.Parse(
            "[00:01.00]歌词加载中\n[00:01.35]First\n[00:04.00]Second",
            "[00:01.10]第一句", "[00:01.15]first", null, null, false).Lines;

        Assert.AreEqual("First", lines[0].Text);
        Assert.AreEqual("第一句", lines[0].Translation);
        Assert.AreEqual("first", lines[0].Romanization);
    }

    [TestMethod]
    public void Bug617_ProviderNoLyricsMessageDoesNotHideFallbackText()
    {
        var lines = LyricsTextParser.Parse(
            "[00:04.00]First\n[00:09.00]Second",
            "[00:04.00]暂无歌词\n[00:09.00]A line about lyrics", "[00:04.00]No lyrics", null, null, false,
            "[00:04.00]第一句", "[00:04.00]first").Lines;

        Assert.AreEqual("第一句", lines[0].Translation);
        Assert.AreEqual("first", lines[0].Romanization);
        Assert.AreEqual("A line about lyrics", lines[1].Translation);
    }

    [TestMethod]
    public void Bug617_ASecondaryLineOnlyBelongsToItsClosestStartAndPrimaryStillWins()
    {
        var lines = LyricsTextParser.Parse(
            "[00:01.00]Hello\n[00:01.35]you\n[00:01.60]there",
            "[00:01.34]你", "[00:01.01]he-lo", null, null, false,
            "[00:01.35]旧译", null).Lines;

        Assert.IsNull(lines[0].Translation);
        Assert.AreEqual("你", lines[1].Translation);
        Assert.IsNull(lines[2].Translation);
        Assert.AreEqual("he-lo", lines[0].Romanization);
        Assert.IsNull(lines[1].Romanization);
    }

    [TestMethod]
    public void Bug617_PlaceholdersDoNotBlockFallbackAndToleranceIsInclusive()
    {
        var lines = LyricsTextParser.Parse(
            "[00:01.00]First\n[00:05.00]Second\n[00:10.00]Third",
            "[00:01.00]//\n[00:05.00]—\n[00:10.00]&#47;&#47;", null, null, null, false,
            "[00:00.500]第一句\n[00:05.500]第二句\n[00:10.501]超出", null).Lines;

        Assert.AreEqual("第一句", lines[0].Translation);
        Assert.AreEqual("第二句", lines[1].Translation);
        Assert.IsNull(lines[2].Translation);
    }

    [TestMethod]
    public void Bug584_OpeningPartialCreditKeepsTheLyricsAndRespectsFilterSettings()
    {
        const string text = "[00:00.64]Ensemble - Alice/Bob/Carol/Dana\n[00:04.00]A line of music\n[00:08.00]A second line";
        var request = Request("Ensemble", "Alice/Bob/Carol/Dana/Eric/Frank");
        var result = LyricsTextParser.Parse(text, request: request);
        Assert.AreEqual(2, result.Lines.Count);
        Assert.AreEqual("A line of music", result.Lines[0].Text);
        Assert.AreEqual(3, LyricsTextParser.Parse(text, request: request, filterInfoLines: false).Lines.Count);
        Assert.AreEqual(1, LyricsTextParser.Parse(text.Split('\n')[0], request: request).Lines.Count);
    }

    private static LyricsRequest Request(string title = "Song", string artist = "Artist", double? duration = 20) =>
        new(title, artist, "Album", duration, NetEaseSongId: null);

    [TestMethod]
    public void Bug522_DecodesTextAndSecondaryLyricsOnceAfterParsing()
    {
        var document = LyricsTextParser.Parse(
            "[00:01.00]don&apos;t &amp; I &#x2764; R&B\n[00:06.00]&#91;00:09.00&#93; &amp;apos; &unknown;",
            "[00:01.00]你&#39;我 &quot;月&quot;", "[00:01.00]don&#x27;t", filterInfoLines: false);

        Assert.AreEqual(2, document.Lines.Count);
        Assert.AreEqual("don't & I ❤ R&B", document.Lines[0].Text);
        Assert.AreEqual("你'我 \"月\"", document.Lines[0].Translation);
        Assert.AreEqual("don't", document.Lines[0].Romanization);
        Assert.AreEqual("[00:09.00] &apos; &unknown;", document.Lines[1].Text);
        Assert.AreEqual(6d, document.Lines[1].Start);
    }

    [TestMethod]
    public void Bug522_SyllablesAndDisplayedLineAgreeWithoutChangingTiming()
    {
        var document = LyricsTextParser.Parse(
            "[1000,2000](1000,500,0)don(1500,500,0)&apos;t(2000,1000,0)!\n[5000,900](5000,900,0)end",
            filterInfoLines: false);
        var line = document.Lines[0];
        Assert.AreEqual("don't!", line.Text);
        Assert.AreEqual(line.Text, string.Concat(line.Words.Select(w => w.Text)));
        Assert.AreEqual(1.5d, line.Words[1].Start);
        Assert.AreEqual(2d, line.Words[1].End);
    }

    [TestMethod]
    public void EmptyOrUnrecognizedInputYieldsNoLines()
    {
        Assert.AreEqual(0, LyricsTextParser.Parse(null).Lines.Count);
        Assert.AreEqual(0, LyricsTextParser.Parse("   ").Lines.Count);
        Assert.AreEqual(0, LyricsTextParser.Parse("这不是歌词，只是一段说明文字。").Lines.Count);
        Assert.AreEqual(LyricsSyncType.Unknown, LyricsTextParser.Parse("这不是歌词，只是一段说明文字。").SyncType);
    }

    [TestMethod]
    public void PlainTextWithoutTimestampsProducesNoDisplayableLines()
    {
        // LRCLIB 的纯文本歌词走的就是这条路：它没有时间轴，按未命中处理，让兜底链继续。
        // Plain LRCLIB lyrics take this path: without a timeline they count as a miss so the fallback chain continues.
        var document = LyricsTextParser.Parse("这是第一行\n这是第二行", request: Request());

        Assert.AreEqual(0, document.Lines.Count);
    }

    [TestMethod]
    public void LinesWithoutTimestampsInsideTimedLyricsAreSkipped()
    {
        var document = LyricsTextParser.Parse(
            "[00:01.00]有时间的行\n没有时间的行\n[00:05.00]又有时间的行",
            request: Request(duration: 20));

        Assert.AreEqual(2, document.Lines.Count);
        Assert.AreEqual("有时间的行", document.Lines[0].Text);
        Assert.AreEqual("又有时间的行", document.Lines[1].Text);
    }

    [TestMethod]
    public void LrcLinesCarryStartEndAndOrder()
    {
        var document = LyricsTextParser.Parse(
            "[00:01.00]第一句歌词\n[00:05.50]第二句歌词\n[00:10.00]第三句歌词",
            request: Request(duration: 20));

        Assert.AreEqual("Lrc", document.SourceFormat);
        Assert.AreEqual(3, document.Lines.Count);
        Assert.AreEqual("第一句歌词", document.Lines[0].Text);
        Assert.AreEqual(1d, document.Lines[0].Start, 0.001);
        Assert.AreEqual(5.5d, document.Lines[0].End, 0.001);
        Assert.AreEqual(10d, document.Lines[1].End, 0.001);
        Assert.AreEqual(20d, document.Lines[2].End, 0.001);
        Assert.AreEqual(LyricsSyncType.LineSynced, document.SyncType);
    }

    [TestMethod]
    public void SeparateTranslationIsMatchedByTimestamp()
    {
        var document = LyricsTextParser.Parse(
            "[00:01.00]First line\n[00:05.00]Second line",
            "[00:01.02]第一句\n[00:05.00]第二句",
            request: Request(duration: 20));

        Assert.AreEqual("第一句", document.Lines[0].Translation);
        Assert.AreEqual("第二句", document.Lines[1].Translation);
    }

    [TestMethod]
    public void TranslationOutsideToleranceIsNotCarriedForward()
    {
        var document = LyricsTextParser.Parse(
            "[00:01.00]First line\n[00:05.00]Second line",
            "[00:01.00]第一句\n[00:07.00]第二句",
            request: Request(duration: 20));

        Assert.AreEqual("第一句", document.Lines[0].Translation);
        Assert.IsNull(document.Lines[1].Translation);
    }

    [TestMethod]
    public void YrcTextProducesWordTimeline()
    {
        // 网易云 YRC 的音节时间是绝对毫秒值（与库的格式说明一致）。
        // NetEase YRC syllable times are absolute milliseconds, matching the library's format notes.
        var document = LyricsTextParser.Parse(
            "[1000,2000](1000,500,0)你(1500,500,0)好(2000,1000,0)世界\n[5000,1500](5000,700,0)再(5700,800,0)见",
            request: Request());

        Assert.AreEqual("Yrc", document.SourceFormat);
        Assert.AreEqual(2, document.Lines.Count);
        Assert.AreEqual("你好世界", document.Lines[0].Text);
        Assert.AreEqual(3, document.Lines[0].Words.Count);
        Assert.AreEqual(1d, document.Lines[0].Start, 0.001);
        Assert.AreEqual(1.5d, document.Lines[0].Words[1].Start, 0.001);
        Assert.AreEqual(2d, document.Lines[0].Words[2].Start, 0.001);
        Assert.AreEqual(LyricsSyncType.SyllableSynced, document.SyncType);
    }

    [TestMethod]
    public void QrcTextPreservesWordTimelineAcrossBlankRow()
    {
        var document = LyricsTextParser.Parse(
            "[5000,1000]你(5000,400)好(5400,600)\n\n[8000,1000]再(8000,500)见(8500,500)",
            request: Request());

        Assert.AreEqual("Qrc", document.SourceFormat);
        Assert.AreEqual(2, document.Lines.Count);
        Assert.AreEqual(2, document.Lines[0].Words.Count);
        Assert.AreEqual(5d, document.Lines[0].Start, 0.001);
        Assert.AreEqual(5.4d, document.Lines[0].Words[1].Start, 0.001);
        Assert.AreEqual(8.5d, document.Lines[1].Words[1].Start, 0.001);
    }

    [TestMethod]
    public void KrcTextProducesWordTimeline()
    {
        var document = LyricsTextParser.Parse(
            "[1000,2000]<0,500,0>你<500,500,0>好<1000,1000,0>世界\n[5000,1500]<0,700,0>再<700,800,0>见",
            request: Request());

        Assert.AreEqual("Krc", document.SourceFormat);
        Assert.AreEqual(2, document.Lines.Count);
        Assert.AreEqual("你好世界", document.Lines[0].Text);
        Assert.AreEqual(3, document.Lines[0].Words.Count);
        Assert.AreEqual(1.5d, document.Lines[0].Words[1].Start, 0.001);
    }

    [TestMethod]
    public void InfoLinesAreDroppedButRealLyricsSurvive()
    {
        var document = LyricsTextParser.Parse(
            "[00:00.00]作词 : 张三\n[00:00.50]作曲 : 李四\n" +
            "[00:02.00]第一句歌词\n[00:05.00]第二句歌词\n[00:08.00]第三句歌词\n[00:11.00]第四句歌词",
            request: Request(duration: 20));

        Assert.AreEqual(4, document.Lines.Count);
        Assert.IsTrue(document.Lines.All(line => !line.Text.Contains("作词") && !line.Text.Contains("作曲")));
    }

    [TestMethod]
    public void MixedCreditJsonPayloadKeepsLyricsAndDropsCredits()
    {
        // 网易云新版端点的逐字载荷：署名 JSON 行 + 逐字行，解析后只应剩下真正的歌词行。
        // NetEase's new word-level payload mixes credit JSON lines with syllable lines; only lyric lines may survive parsing.
        var document = LyricsTextParser.Parse(
            "{\"t\":0,\"c\":[{\"tx\":\"作词: \"},{\"tx\":\"Taylor Swift\"}]}\n" +
            "{\"t\":30,\"c\":[{\"tx\":\"作曲: \"},{\"tx\":\"Taylor Swift\"}]}\n" +
            "[120,2910](120,120,0)I (240,420,0)promise (660,150,0)that\n" +
            "[3450,2520](3450,120,0)I (3570,210,0)know (3780,210,0)that",
            request: Request());

        Assert.AreEqual(2, document.Lines.Count);
        Assert.AreEqual("I promise that", document.Lines[0].Text);
        Assert.AreEqual(3, document.Lines[0].Words.Count);
        Assert.IsTrue(document.Lines.All(line => !line.Text.Contains("作词") && !line.Text.Contains("作曲")));
    }

    [TestMethod]
    public void EveryLineFlaggedAsInfoKeepsTheLyrics()
    {
        // 安全阀：整首都像信息行时不过滤，避免启发式误判把歌词清空。
        // Safety valve: a document that looks entirely like credits is kept, so a heuristic misfire cannot empty the display.
        var document = LyricsTextParser.Parse(
            "[00:01.00]作词 : 张三\n[00:05.00]作曲 : 李四",
            request: Request(duration: 20));

        Assert.AreEqual(2, document.Lines.Count);
    }

    [TestMethod]
    public void DurationFallsBackToTheRequestWhenNotPassed()
    {
        var document = LyricsTextParser.Parse("[00:01.00]唯一一句", request: Request(duration: 33));

        Assert.AreEqual(33d, document.Lines[0].End, 0.001);
    }
}
