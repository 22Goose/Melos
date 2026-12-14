using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// BUG-453：下载前实测、接续原连接和失败回退。 / Download sampling, stream reuse and failover.
/// </summary>
[TestClass]
public sealed class UpdateDownloadRoutingTests
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "MelosRoutingTests", Guid.NewGuid().ToString("N"));
    private static readonly UpdateDownloadSource Direct = Source("direct", false);
    private static readonly UpdateDownloadSource Mirror = Source("mirror", true);
    private static readonly byte[] Package = MakeInstaller();
    private static readonly UpdatePackageAsset Asset = new(Direct.Url, Package.Length, Convert.ToHexString(SHA256.HashData(Package)));

    private static UpdateDownloadSource Source(string name, bool accelerated) =>
        new($"https://{name}.example/setup.exe", $"{name}.example", accelerated);

    private static byte[] MakeInstaller()
    {
        var bytes = new byte[UpdateDownloadStart.SampleLimit + 512];
        new Random(453).NextBytes(bytes);
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        return bytes;
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    public void Bug453_PackageProbesAndDownloadsDoNotUseTheApplicationProxy()
    {
        using var handler = UpdatePackageDownloader.CreateDownloadHandler();
        Assert.IsFalse(handler.UseProxy);
        Assert.AreEqual(0, handler.MaxResponseDrainSize);
    }

    [TestMethod]
    public async Task Bug453_FasterBodyBeatsEarlierHeadersAndContinuesTheSameResponse()
    {
        var slow = new MeasuredStream(Package, 120);
        var fast = new MeasuredStream(Package, 0);
        var calls = new ConcurrentBag<string>();
        using var client = Client(async (host, token) =>
        {
            calls.Add(host);
            if (host == Mirror.HostName) await Task.Delay(25, token);
            return Reply(host == Direct.HostName ? slow : fast);
        });
        var sources = new List<UpdateDownloadSource>();
        var result = await Download(client, [Direct, Mirror], source =>
        {
            Assert.AreEqual(UpdateDownloadStart.SampleLimit, fast.BytesRead);
            Assert.IsTrue(slow.Closed);
            sources.Add(source);
        });

        Assert.IsTrue(result.Succeeded);
        CollectionAssert.AreEqual(new[] { Mirror }, sources);
        Assert.AreEqual(2, calls.Count);
        Assert.AreEqual(Package.Length, fast.BytesRead);
        Assert.IsTrue(fast.Closed);
        CollectionAssert.AreEqual(Package, File.ReadAllBytes(result.FilePath!));
        Assert.AreEqual(result.Record, new UpdatePackageStore(_directory).ReadPendingRecord());
    }

    [TestMethod]
    public void Bug453_FasterFirstRouteShortensTheBoundedComparisonWindow()
    {
        const double mib = 1024 * 1024;
        Assert.AreEqual(TimeSpan.FromMilliseconds(100), UpdateDownloadStart.ComparisonWindow(20 * mib));
        Assert.AreEqual(TimeSpan.FromMilliseconds(500), UpdateDownloadStart.ComparisonWindow(2 * mib));
        Assert.AreEqual(TimeSpan.FromSeconds(1), UpdateDownloadStart.ComparisonWindow(0.2 * mib));
    }

    [TestMethod]
    public async Task Bug453_AnInitialBufferedBlockCannotHideAStalledConnection()
    {
        var burst = new MeasuredStream(Package, Timeout.Infinite, UpdateDownloadStart.SampleLimit / 2);
        using var client = Client((host, _) => Task.FromResult(Reply(host == Direct.HostName
            ? burst : new MeasuredStream(Package, 25))));
        var outcome = await Download(client, [Direct, Mirror], source => Assert.AreEqual(Mirror, source));
        Assert.IsTrue(outcome.Succeeded);
        Assert.IsTrue(burst.Closed);
        CollectionAssert.AreEqual(Package, File.ReadAllBytes(outcome.FilePath!));
    }

    [TestMethod]
    public async Task Bug453_OnlyAnEarlySustainedSlowdownCanYieldToAMeasuredBackup()
    {
        const long mib = 1024 * 1024;
        using var client = Client((_, _) => Task.FromResult(Reply(new MemoryStream(Package))));
        using var start = await UpdateDownloadStart.SelectAsync(client, [Direct, Mirror], TimeSpan.FromSeconds(2), default);
        Assert.IsNotNull(start);
        Assert.AreEqual(Mirror, start.FastBackup);
        var duration = TimeSpan.FromSeconds(16);
        Assert.IsFalse(start.TryYieldToBackup(mib, 100 * mib, TimeSpan.FromSeconds(14)));
        Assert.IsFalse(start.TryYieldToBackup(mib, null, duration));
        Assert.IsFalse(start.TryYieldToBackup(mib, 3 * mib, duration));
        Assert.IsFalse(start.TryYieldToBackup(3 * mib, 100 * mib, TimeSpan.FromMinutes(2)));
        Assert.IsFalse(start.TryYieldToBackup(2 * mib, 100 * mib, duration));
        Assert.IsTrue(start.TryYieldToBackup(mib, 100 * mib, duration));
    }

    [TestMethod]
    public async Task Bug453_NoWorkingBackupKeepsASlowStreamEligible()
    {
        using var client = Client((host, _) => Task.FromResult(host == Direct.HostName
            ? Reply(new MemoryStream(Package)) : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var start = await UpdateDownloadStart.SelectAsync(client, [Direct, Mirror], TimeSpan.FromSeconds(2), default);
        Assert.IsNotNull(start);
        Assert.IsNull(start.FastBackup);
        Assert.IsFalse(start.TryYieldToBackup(1024 * 1024, 100 * 1024 * 1024, TimeSpan.FromMinutes(1)));
    }

    [TestMethod]
    public async Task Bug453_BadDigestOnWinnerRetriesAnIndependentCompleteCopy()
    {
        var corrupt = Package.ToArray();
        corrupt[9] ^= 0xff;
        int directCalls = 0;
        using var client = Client((host, _) =>
        {
            if (host == Mirror.HostName) return Task.FromResult(Reply(new MemoryStream(corrupt)));
            var delay = Interlocked.Increment(ref directCalls) == 1 ? 100 : 0;
            return Task.FromResult(Reply(new MeasuredStream(Package, delay)));
        });
        var selected = new List<UpdateDownloadSource>();
        var outcome = await Download(client, [Direct, Mirror], selected.Add);
        CollectionAssert.AreEqual(new[] { Mirror, Direct }, selected);
        Assert.IsTrue(outcome.Succeeded);
        CollectionAssert.AreEqual(Package, File.ReadAllBytes(outcome.FilePath!));
        Assert.AreEqual(0, Directory.GetFiles(_directory, "*.part").Length);
        Assert.AreEqual(1, Directory.GetFiles(_directory, "*.exe").Length);
    }

    [TestMethod]
    public async Task Bug453_FastHtmlAndNetworkFailureCannotOutrankAnInstaller()
    {
        var html = new MeasuredStream("<html>error</html>"u8.ToArray(), 0);
        var third = Source("third", true);
        using var client = Client((host, _) => host == Direct.HostName ? Task.FromResult(Reply(html))
            : host == Mirror.HostName ? Task.FromException<HttpResponseMessage>(new HttpRequestException())
            : Task.FromResult(Reply(new MeasuredStream(Package, 25))));
        var outcome = await Download(client, [Direct, Mirror, third], selected => Assert.AreEqual(third, selected));
        Assert.IsTrue(outcome.Succeeded);
        Assert.AreEqual(2, html.BytesRead);
        Assert.IsTrue(html.Closed);
    }

    [TestMethod]
    public async Task Bug453_StalledBodyIsCanceledAndNoExtraHostsAreProbed()
    {
        var stall = new MeasuredStream(Package, Timeout.Infinite);
        int calls = 0;
        using var client = Client((host, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(host == Direct.HostName ? Reply(stall)
                : host == Mirror.HostName ? Reply(new MemoryStream(Package))
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        UpdateDownloadSource[] plan = [Direct, Mirror, Source("third", true), Source("fourth", true), Source("fifth", true)];
        var outcome = await Download(client, plan, selected => Assert.AreEqual(Mirror, selected));
        Assert.IsTrue(outcome.Succeeded);
        Assert.IsTrue(stall.Closed);
        Assert.AreEqual(4, calls);
    }

    [TestMethod]
    public async Task Bug453_CancelWhileSamplingReleasesBothStreamsWithoutWriting()
    {
        using var cancel = new CancellationTokenSource();
        var streams = new[] { new MeasuredStream(Package, Timeout.Infinite), new MeasuredStream(Package, Timeout.Infinite) };
        int calls = 0;
        using var client = Client((_, _) => Task.FromResult(Reply(streams[Interlocked.Increment(ref calls) - 1])));
        var download = Download(client, [Direct, Mirror], _ => Assert.Fail(), cancel.Token);
        Assert.AreEqual(2, calls);
        cancel.Cancel();
        var outcome = await download.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsTrue(outcome.Canceled);
        Assert.IsTrue(streams.All(s => s.Closed));
        Assert.IsFalse(Directory.Exists(_directory));
    }

    [TestMethod]
    public async Task Bug453_AllSamplesFailKeepsOriginalFallbackOrder()
    {
        var counts = new ConcurrentDictionary<string, int>();
        using var client = Client((host, _) =>
        {
            int count = counts.AddOrUpdate(host, 1, (_, n) => n + 1);
            return Task.FromResult(count == 2 && host == Mirror.HostName ? Reply(new MemoryStream(Package))
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        var selected = new List<UpdateDownloadSource>();
        var outcome = await Download(client, [Direct, Mirror], selected.Add);
        Assert.IsTrue(outcome.Succeeded);
        CollectionAssert.AreEqual(new[] { Direct, Mirror }, selected);
    }

    [TestMethod]
    public async Task Bug453_OnlyOneSourceIsNeverProbed()
    {
        int calls = 0;
        using var client = Client((_, _) =>
        {
            calls++;
            return Task.FromResult(Reply(new MemoryStream(Package)));
        });
        var outcome = await Download(client, [Direct], _ => { });
        Assert.IsTrue(outcome.Succeeded);
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public void Bug453_ChoosingSourceIsCancelableAndEndsWhenTheChannelIsKnown()
    {
        var state = UpdateState.Initial("1.0.0") with
        {
            Phase = UpdatePhase.Downloading,
            Manifest = new UpdateManifest("2.0.1", null, null, [], null, null, null, false, [Asset], null, null)
        };
        var text = Translations.Get("Update.Status.ChoosingSource");
        Assert.IsFalse(string.IsNullOrWhiteSpace(text));
        Assert.AreEqual(text, UpdatePresentationPolicy.ResolveStatusText(state, null, DateTimeOffset.UtcNow));
        Assert.AreEqual(text, UpdatePresentationPolicy.ResolveTrayHeader(state));
        Assert.AreEqual(text, UpdatePresentationPolicy.ResolveNavigationNoticeText(state));
        Assert.IsTrue(state.IsBusy);
        Assert.IsFalse((state with { ActiveSource = Direct }).IsChoosingSource);
        var capsule = new CapsuleUpdateBannerState(true, state.Phase, "V2.0.1", 0, false, false, null, null, Asset.Size)
            { IsChoosingSource = state.IsChoosingSource };
        Assert.AreEqual(string.Empty, CapsuleUpdateVisualPolicy.ResolveTrailingReadout(capsule));
        Assert.AreEqual(text, CapsuleUpdateVisualPolicy.ResolveTooltip(capsule));
        Assert.AreEqual(text, CapsuleUpdateVisualPolicy.ResolvePrimaryLabel(capsule, 300, false));
        Assert.AreEqual("0%", CapsuleUpdateVisualPolicy.ResolveTrailingReadout(capsule with { IsChoosingSource = false }));
    }

    private Task<UpdateDownloadOutcome> Download(HttpClient client, UpdateDownloadSource[] plan,
        Action<UpdateDownloadSource> onSource, CancellationToken token = default) =>
        new UpdatePackageDownloader(new UpdatePackageStore(_directory), client, TimeSpan.FromSeconds(3))
            .DownloadFromPlanAsync(plan, Asset, "2.0.1", onSource, null, token);

    private static HttpResponseMessage Reply(Stream stream) => new() { Content = new StreamContent(stream) };

    private static HttpClient Client(Func<string, CancellationToken, Task<HttpResponseMessage>> handler) =>
        new(new Handler(handler));

    private sealed class Handler(Func<string, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            handler(request.RequestUri!.Host, token);
    }

    private sealed class MeasuredStream(byte[] bytes, int delay, int delayAt = 2) : MemoryStream(bytes)
    {
        internal int BytesRead { get; private set; }
        internal bool Closed { get; private set; }
        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (BytesRead == delayAt && delay != 0) await Task.Delay(delay, token);
            var n = await base.ReadAsync(buffer, token);
            BytesRead += n;
            return n;
        }
    }
}
