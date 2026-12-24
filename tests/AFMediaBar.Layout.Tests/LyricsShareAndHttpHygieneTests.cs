using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Services.Localization.Strings;
using AFMediaBar.Classes.Services.Lyrics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class LyricsShareAndHttpHygieneTests
{
    [TestMethod]
    public void ShareLookupCancellationScopeCancelsPreviousRequestAndCleansUpOnUnload()
    {
        using var scope = new ShareLookupCancellationScope();

        var (firstToken, firstSeq) = scope.BeginNext();
        Assert.IsFalse(firstToken.IsCancellationRequested);
        Assert.IsTrue(scope.IsCurrent(firstSeq));

        var (secondToken, secondSeq) = scope.BeginNext();
        Assert.IsTrue(firstToken.IsCancellationRequested, "A second click must cancel the previous in-flight lookup.");
        Assert.IsFalse(scope.IsCurrent(firstSeq));
        Assert.IsFalse(secondToken.IsCancellationRequested);
        Assert.IsTrue(scope.IsCurrent(secondSeq));

        // Completing a superseded request must not dispose or clear the active one.
        scope.Complete(firstSeq);
        Assert.IsFalse(secondToken.IsCancellationRequested);
        Assert.IsTrue(scope.IsCurrent(secondSeq));

        // Page unload cancels and releases the active token.
        scope.CancelAll();
        Assert.IsTrue(secondToken.IsCancellationRequested);
        Assert.IsFalse(scope.IsCurrent(secondSeq));

        // Dispose is idempotent.
        scope.Dispose();
    }

    [TestMethod]
    public async Task ShareLookupCancellationScopeConcurrentBeginAndCancelNeverThrowsObjectDisposed()
    {
        using var scope = new ShareLookupCancellationScope();
        var tasks = Enumerable.Range(0, 6).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                if ((worker + i) % 3 == 0)
                {
                    scope.CancelAll();
                }
                else
                {
                    var (token, seq) = scope.BeginNext();
                    _ = token.IsCancellationRequested;
                    if (i % 2 == 0)
                        scope.Complete(seq);
                }
            }
        })).ToArray();

        await Task.WhenAll(tasks);
    }

    [TestMethod]
    public void LyricsHttpClientsProvideBoundedManagedSharedClients()
    {
        Assert.IsNotNull(LyricsHttpClients.Catalog);
        Assert.IsNotNull(LyricsHttpClients.SharePage);
        Assert.IsTrue(LyricsHttpClients.Catalog.Timeout > TimeSpan.Zero && LyricsHttpClients.Catalog.Timeout <= TimeSpan.FromSeconds(15));
        Assert.IsTrue(LyricsHttpClients.SharePage.Timeout > TimeSpan.Zero && LyricsHttpClients.SharePage.Timeout <= TimeSpan.FromSeconds(15));
        Assert.IsTrue(LyricsHttpClients.Catalog.DefaultRequestHeaders.UserAgent.Count > 0);
        Assert.IsTrue(LyricsHttpClients.SharePage.DefaultRequestHeaders.UserAgent.Count > 0);
    }

    [TestMethod]
    public void LyricsPageAndShareServicesMaintainHttpClientAndCancellationHygiene()
    {
        var repoRoot = LocateRepoRoot();
        var lyricsPageCode = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Pages", "LyricsPage.xaml.cs"));

        Assert.IsFalse(lyricsPageCode.Contains("new KugouLyricsProvider", StringComparison.Ordinal),
            "LyricsPage must reuse the managed KugouLyricsProvider instead of allocating per click.");
        Assert.IsFalse(lyricsPageCode.Contains("CancellationToken.None", StringComparison.Ordinal),
            "LyricsPage share lookups must pass the page-scoped cancellation token instead of CancellationToken.None.");
        Assert.IsTrue(lyricsPageCode.Contains("_shareLookupScope.CancelAll()", StringComparison.Ordinal),
            "LyricsPage must cancel and dispose active share lookups on page unload.");

        foreach (var file in new[] { "SodaShareLyrics.cs", "KuwoShareLyrics.cs", "KugouShareLyrics.cs", "QQMusicDesktopCatalog.cs" })
        {
            var source = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Classes", "Services", "Lyrics", file));
            Assert.IsFalse(source.Contains("private static readonly HttpClient", StringComparison.Ordinal),
                $"{file} must share LyricsHttpClients instead of maintaining an isolated static HttpClient.");
            Assert.IsTrue(source.Contains("LyricsHttpClients.", StringComparison.Ordinal),
                $"{file} must route default HTTP requests through LyricsHttpClients.");
        }

        var kugouProviderCode = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Classes", "Services", "Lyrics", "KugouLyricsProvider.cs"));
        _ = new KugouLyricsProvider();
        Assert.IsTrue(Lyricify.Lyrics.Decrypter.Krc.Helper.Client.Timeout <= LyricifyHttpTimeoutConfig.DefaultHttpTimeout,
            "KugouLyricsProvider must cap the actual KRC search and download client timeout (BUG-046/648).");
        Assert.IsTrue(kugouProviderCode.Contains("LyricifyHttpTimeoutConfig.EnsureConfigured(_searcher)", StringComparison.Ordinal));
        Assert.IsTrue(kugouProviderCode.Contains("AwaitObservingFaultAsync", StringComparison.Ordinal),
            "KugouLyricsProvider must observe late faults on abandoned SDK tasks when canceled.");
        Assert.IsFalse(kugouProviderCode.Contains(".WaitAsync(", StringComparison.Ordinal),
            "KugouLyricsProvider must not call raw .WaitAsync(...) on SDK tasks without ObserveFault.");
    }

    [TestMethod]
    public void ShareLinkLocalizedCopyCoversAllThreeLocalesWithoutShortLinkContradiction()
    {
        var requiredKeys = new[]
        {
            "Lyrics.SodaShare.Title",
            "Lyrics.SodaShare.Badge",
            "Lyrics.SodaShare.Description",
            "Lyrics.SodaShare.Placeholder",
            "Lyrics.SodaShare.Action",
            "Lyrics.SodaShare.NeedPlayer",
            "Lyrics.SodaShare.BadLink",
            "Lyrics.SodaShare.Loading",
            "Lyrics.SodaShare.NoLyrics",
            "Lyrics.SodaShare.Applied",
            "Lyrics.SodaShare.Mismatch"
        };

        var zhHans = BuildTable(StringsZhHans.Register);
        var zhHant = BuildTable(StringsZhHant.Register);
        var en = BuildTable(StringsEn.Register);

        foreach (var (locale, table) in new[] { ("zh-Hans", zhHans), ("zh-Hant", zhHant), ("en-US", en) })
        {
            foreach (var key in requiredKeys)
            {
                Assert.IsTrue(table.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                    $"Locale {locale} is missing non-empty translation key {key}.");
            }

            var badLink = table["Lyrics.SodaShare.BadLink"];
            Assert.IsFalse(badLink.Contains("不支持短链", StringComparison.Ordinal), "zh-Hans BadLink must not contradict Kugou short-link support.");
            Assert.IsFalse(badLink.Contains("不支援短連結", StringComparison.Ordinal), "zh-Hant BadLink must not contradict Kugou short-link support.");
            Assert.IsFalse(badLink.Contains("not a short link", StringComparison.OrdinalIgnoreCase), "en-US BadLink must not contradict Kugou short-link support.");
        }
    }

    private static IReadOnlyDictionary<string, string> BuildTable(Action<LanguageTable> register)
    {
        var table = new LanguageTable();
        register(table);
        return table.Build();
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "AFMediaBar", "AFMediaBar.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root from test base directory.");
    }
}
