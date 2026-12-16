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
    public async Task Bug489_EarlyBurstDoesNotMaskAStalledSecondMiB()
    {
        const long mib = 1024 * 1024;
        using var client = Client((_, _) => Task.FromResult(Reply(new MemoryStream(Package))));
        using var start = await UpdateDownloadStart.SelectAsync(client, [Direct, Mirror], TimeSpan.FromSeconds(2), default);
        Assert.IsNotNull(start);
        Assert.IsFalse(start.TryYieldToBackup(mib, 118 * mib, TimeSpan.FromSeconds(1)));
        Assert.IsFalse(start.TryYieldToBackup(2 * mib, 118 * mib, TimeSpan.FromSeconds(16)));
        Assert.IsFalse(start.TryYieldToBackup(2 * mib + 1024, 118 * mib, TimeSpan.FromSeconds(30)));
        Assert.IsTrue(start.TryYieldToBackup(2 * mib + 2048, 118 * mib, TimeSpan.FromSeconds(31)));
        Assert.IsFalse(start.TryYieldToBackup(8 * mib, 118 * mib, TimeSpan.FromMinutes(4)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Bug492_SlowPrefixAndReverseRangesUseOneOrderedDigest(bool corrupt)
    {
        var data = new byte[24 * 1024 * 1024];
        new Random(492).NextBytes(data);
        var asset = new UpdatePackageAsset(Direct.Url, data.Length, Convert.ToHexString(SHA256.HashData(data)));
        using var main = new MeasuredStream(data, 2100, 0);
        int count = 0;
        using var client = new HttpClient(new RangeHandler((request, _) =>
        {
            if (request.Headers.Range is null)
                return Task.FromResult(Reply(main));
            count++;
            var range = request.Headers.Range.Ranges.Single();
            int from = (int)range.From!.Value, to = (int)range.To!.Value;
            var bytes = data[from..(to + 1)];
            if (corrupt) bytes[17] ^= 1;
            var part = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes) };
            part.Content.Headers.ContentRange = new(from, to, data.Length);
            return Task.FromResult(part);
        }));
        var store = new UpdatePackageStore(_directory);
        var result = await new UpdatePackageDownloader(store, client, TimeSpan.FromSeconds(6))
            .DownloadAsync(Direct, asset, "2.0.8", null, default);
        Assert.IsTrue(count > 0);
        Assert.IsTrue(main.BytesRead < data.Length);
        Assert.AreEqual(!corrupt, result.Succeeded);
        Assert.AreEqual(!corrupt, store.ReadPendingRecord() is not null);
        if (!corrupt) CollectionAssert.AreEqual(data, File.ReadAllBytes(result.FilePath!));
        else Assert.IsFalse(Directory.EnumerateFiles(_directory).Any());
    }

    [TestMethod]
    public async Task Bug500_SparseSuffixOutsideHashedPrefixCannotBecomePending()
    {
        const int mib = 1024 * 1024;
        const int advertised = 24 * mib;
        // Size is an estimate, so even a matching digest on the short main
        // response must not authorize a file with unverified bytes at the end.
        var prefix = new byte[mib];
        var asset = new UpdatePackageAsset(Direct.Url, advertised, Convert.ToHexString(SHA256.HashData(prefix)));
        using var main = new MeasuredStream(prefix, 2100, 0);
        var wroteMiddle = false;
        using var client = new HttpClient(new RangeHandler((request, _) =>
        {
            if (request.Headers.Range is null)
            {
                var response = Reply(main);
                response.Content.Headers.ContentLength = advertised;
                return Task.FromResult(response);
            }
            var from = request.Headers.Range.Ranges.Single().From!.Value;
            if (from == advertised - 4 * mib)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
            var block = new HttpResponseMessage(HttpStatusCode.PartialContent)
                { Content = new ByteArrayContent(new byte[4 * mib]) };
            block.Content.Headers.ContentRange = new(from, from + 4 * mib - 1, advertised);
            wroteMiddle = true;
            return Task.FromResult(block);
        }));
        var store = new UpdatePackageStore(_directory);
        var outcome = await new UpdatePackageDownloader(store, client, TimeSpan.FromSeconds(6))
            .DownloadAsync(Direct, asset, "2.0.8", null, default);
        Assert.IsTrue(wroteMiddle);
        Assert.IsFalse(outcome.Succeeded);
        Assert.IsNull(store.ReadPendingRecord());
        Assert.IsFalse(Directory.EnumerateFiles(_directory).Any());
    }

    [TestMethod]
    [DataRow("sampled")]
    [DataRow("sequential")]
    [DataRow("bad-full-copy")]
    [DataRow("cancel")]
    public async Task Bug508_BadRangeCannotEliminateTheOnlyWorkingWholeFile(string mode)
    {
        var data = new byte[24 * 1024 * 1024];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        var asset = new UpdatePackageAsset(Direct.Url, data.Length, Convert.ToHexString(SHA256.HashData(data)));
        var store = new UpdatePackageStore(_directory);
        using var cancel = new CancellationTokenSource();
        var selected = new List<UpdateDownloadSource>();
        int full = 0, badRanges = 0;
        using var client = new HttpClient(new RangeHandler((request, _) =>
        {
            bool direct = request.RequestUri!.Host == Direct.HostName;
            if (request.Headers.Range is not { } ranges)
            {
                if (!direct) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                if (++full == 2 && mode == "bad-full-copy") data[1] ^= 1;
                var main = Reply(new MeasuredStream(data, 1350, mode == "sampled" ? UpdateDownloadStart.SampleLimit : 0));
                main.Headers.ETag = new("\"installer\"");
                return Task.FromResult(main);
            }

            Assert.AreEqual(1, full, "The last attempt must not start any helpers.");
            if (direct) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
            var range = ranges.Ranges.Single();
            int from = (int)range.From!.Value, to = (int)range.To!.Value;
            var bytes = data[from..(to + 1)];
            bytes[0] ^= 1;
            var part = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes) };
            part.Headers.ETag = new("\"installer\"");
            part.Content.Headers.ContentRange = new(from, to, data.Length);
            badRanges++;
            return Task.FromResult(part);
        }));

        bool skipSampling = mode != "sampled";
        var downloader = new UpdatePackageDownloader(store, client, TimeSpan.FromSeconds(6), () =>
        {
            if (!skipSampling) return false;
            skipSampling = false;
            return true;
        });
        var result = await downloader.DownloadFromPlanAsync([Direct, Mirror], asset, "2.0.8", source =>
        {
            if (selected.Count > 0) Assert.IsNull(store.ReadPendingRecord());
            selected.Add(source);
            if (mode == "cancel" && source == Mirror) cancel.Cancel();
        }, null, cancel.Token);
        Assert.IsTrue(badRanges > 0);
        Assert.AreEqual(mode == "cancel" ? 1 : 2, full);
        Assert.AreEqual(mode == "cancel", result.Canceled);
        bool success = mode is "sampled" or "sequential";
        Assert.AreEqual(success, result.Succeeded);
        Assert.AreEqual(success, store.ReadPendingRecord() is not null);
        Assert.IsFalse(Directory.EnumerateFiles(_directory, "*.part").Any());
        if (success) CollectionAssert.AreEqual(data, File.ReadAllBytes(result.FilePath!));
    }

    [TestMethod]
    public async Task Bug492_ResumeUsesRemainingBytesOnlyAndRequiresTheSameValidator()
    {
        const int mib = 1024 * 1024, total = 32 * mib, offset = 28 * mib;
        using var original = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
        original.Content.Headers.ContentLength = total;
        original.Headers.ETag = new("\"installer\"");
        var second = Source("changed", true);
        var hosts = new List<string>();
        using var client = new HttpClient(new RangeHandler((request, token) =>
        {
            var host = request.RequestUri!.Host;
            hosts.Add(host);
            var range = request.Headers.Range!.Ranges.Single();
            Assert.AreEqual(original.Headers.ETag, request.Headers.IfRange?.EntityTag);
            Assert.AreEqual((long)(host == Direct.HostName ? offset : offset + 2), range.From);
            Assert.AreEqual(total - 1L, range.To);
            var bytes = host == Direct.HostName ? new byte[] { 42, 43 } : new byte[4 * mib - 2];
            if (host != Direct.HostName) bytes[0] = host == second.HostName ? (byte)1 : (byte)44;
            var part = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes) };
            part.Headers.ETag = host == second.HostName ? new("\"other\"") : original.Headers.ETag;
            part.Content.Headers.ContentRange = new(range.From!.Value, total - 1, total);
            part.Content.Headers.ContentLength = total - range.From.Value;
            return Task.FromResult(part);
        }));
        Directory.CreateDirectory(_directory);
        await using var file = File.Create(Path.Combine(_directory, "partial"));
        await using var tail = new UpdateRangeDownload(client, Direct.Url, total, original,
            new DownloadPacing(null), TimeSpan.FromSeconds(5), default, [Direct, second, Mirror]);
        await tail.AdvanceAsync(file, 1024, TimeSpan.FromSeconds(1.2));
        await tail.AdvanceAsync(file, 2048, TimeSpan.FromSeconds(1.3));
        CollectionAssert.AreEqual(new[] { Direct.HostName, second.HostName, Mirror.HostName }, hosts);
        Assert.AreEqual(4L * mib, tail.CompletedBytes);
        file.Position = offset;
        var first = new byte[3];
        await file.ReadExactlyAsync(first);
        CollectionAssert.AreEqual(new byte[] { 42, 43, 44 }, first);
    }

    [TestMethod]
    public async Task Bug492_OutOfOrderBlocksCannotHideAHoleOrDoubleCountThePrefix()
    {
        const int mib = 1024 * 1024;
        const int size = 32 * mib;
        using var original = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
        original.Content.Headers.ContentLength = size;
        var last = new TaskCompletionSource<HttpResponseMessage>();
        int calls = 0;
        HttpResponseMessage Part(long offset)
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
                { Content = new ByteArrayContent(new byte[4 * mib]) };
            response.Content.Headers.ContentRange = new(offset, offset + 4 * mib - 1, size);
            return response;
        }
        using var client = new HttpClient(new RangeHandler((req, ct) =>
        {
            calls++;
            var offset = req.Headers.Range!.Ranges.Single().From!.Value;
            return offset == size - 4 * mib ? last.Task.WaitAsync(ct) : Task.FromResult(Part(offset));
        }));
        Directory.CreateDirectory(_directory);
        await using var file = File.Create(Path.Combine(_directory, "partial"));
        await using var tail = new UpdateRangeDownload(client, Direct.Url, size, original,
            new DownloadPacing(null), TimeSpan.FromSeconds(5), default);
        await tail.AdvanceAsync(file, mib, TimeSpan.FromSeconds(7));
        Assert.AreEqual(3, calls);
        await tail.AdvanceAsync(file, mib, TimeSpan.FromSeconds(7));
        Assert.AreEqual(0L, tail.CompletedBytes);
        Assert.AreEqual(long.MaxValue, tail.PrefixEnd);
        Assert.AreEqual(9L * mib, tail.ReceivedBytes(mib));
        Assert.AreEqual(28L * mib, tail.ReceivedBytes(22L * mib));
        last.SetResult(Part(size - 4 * mib));
        for (var i = 0; i < 100 && tail.CompletedBytes == 0; i++)
        {
            await Task.Delay(5);
            await tail.AdvanceAsync(file, mib, TimeSpan.FromSeconds(7));
        }
        Assert.AreEqual(12L * mib, tail.CompletedBytes);
        Assert.AreEqual(20L * mib, tail.PrefixEnd);
        Assert.AreEqual(13L * mib, tail.ReceivedBytes(mib));
        Assert.AreEqual(mib, file.Position);
    }

    [TestMethod]
    [DataRow("ignored")]
    [DataRow("offset")]
    [DataRow("changed")]
    [DataRow("truncated")]
    [DataRow("stall")]
    public async Task Bug492_MalformedOrLateRangesNeverChangeThePrefix(string mode)
    {
        const int total = 32 * 1024 * 1024;
        using var original = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
        original.Content.Headers.ContentLength = total;
        original.Headers.ETag = new("\"v1\"");
        int calls = 0;
        bool closed = false;
        using var client = new HttpClient(new RangeHandler(async (request, token) =>
        {
            calls++;
            Assert.AreEqual(original.Headers.ETag, request.Headers.IfRange?.EntityTag);
            var r = request.Headers.Range!.Ranges.Single();
            if (mode == "stall")
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { closed = true; }
            }
            var response = new HttpResponseMessage(mode == "ignored" ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
                { Content = new ByteArrayContent([1, 2]) };
            response.Content.Headers.ContentLength = r.To - r.From + 1;
            response.Content.Headers.ContentRange = new(r.From!.Value - (mode == "offset" ? 1 : 0), r.To!.Value, total);
            response.Headers.ETag = mode == "changed" ? new("\"v2\"") : original.Headers.ETag;
            return response;
        }));
        Directory.CreateDirectory(_directory);
        await using var file = File.Create(Path.Combine(_directory, "range.part"));
        await using (var tail = new UpdateRangeDownload(client, Direct.Url, total, original,
            new DownloadPacing(null), TimeSpan.FromSeconds(3), default))
        {
            await tail.AdvanceAsync(file, 96 * 1024, TimeSpan.FromSeconds(0.04));
            Assert.AreEqual(0, calls, "A fast stream should remain the only one.");
            await tail.AdvanceAsync(file, 128 * 1024, TimeSpan.FromSeconds(1.1));
            await tail.AdvanceAsync(file, 256 * 1024, TimeSpan.FromSeconds(1.2));
            Assert.AreEqual(mode == "truncated" ? 3 : 1, calls);
            Assert.AreEqual(0L, tail.CompletedBytes);
            Assert.AreEqual(long.MaxValue, tail.PrefixEnd);
            Assert.AreEqual(0L, file.Length);
        }
        if (mode == "stall") Assert.IsTrue(closed);
    }

    [TestMethod]
    [DataRow("stalled")]
    [DataRow("disconnected")]
    [DataRow("slow-last-mib")]
    [DataRow("unfillable")]
    [DataRow("cancel")]
    public async Task Bug518_SlowPrimaryCannotHoldAResumablePackageHostage(string mode)
    {
        // The last range at the front must meet an unaligned, already hashed prefix.
        const int prefix = 32789;
        var data = new byte[48 * 1024 * 1024 + 17];
        new Random(518).NextBytes(data);
        var asset = new UpdatePackageAsset(Direct.Url, data.Length, Convert.ToHexString(SHA256.HashData(data)));
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var disconnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var main = new InterruptedDownload(data, prefix, disconnect.Task);
        int attempts = 0, whole = 0;
        long firstByte = long.MaxValue;
        using var client = new HttpClient(new RangeHandler((request, _) =>
        {
            if (request.Headers.Range is null)
            {
                whole++;
                var response = Reply(main);
                response.Headers.ETag = new("\"same\"");
                return Task.FromResult(response);
            }
            Assert.AreEqual("\"same\"", request.Headers.IfRange?.EntityTag?.Tag);
            var interval = request.Headers.Range.Ranges.Single();
            int from = (int)interval.From!.Value, to = (int)interval.To!.Value;
            firstByte = Math.Min(firstByte, from);
            if (mode == "cancel") cancel.Cancel();
            if (mode is not ("stalled" or "slow-last-mib")) disconnect.TrySetResult();
            // A single failed block must not stop the rest. A permanent hole
            // must not be committed, even with a correct-sized sparse file.
            var part = new HttpResponseMessage(HttpStatusCode.PartialContent)
                { Content = new ByteArrayContent(data, from, to - from + 1) };
            if (to == data.Length - 1)
            {
                attempts++;
                if (mode == "slow-last-mib")
                {
                    const int mib = 1024 * 1024;
                    if (attempts == 1)
                        part.Content = new StreamContent(new InterruptedDownload(data[from..], 3 * mib, disconnect.Task));
                    else
                        Assert.AreEqual(data.Length - mib, from, "Re-request only the remaining bytes.");
                }
                else if (attempts == 1 || mode == "unfillable")
                    part.StatusCode = HttpStatusCode.RequestedRangeNotSatisfiable;
            }
            part.Headers.ETag = new("\"same\"");
            part.Content.Headers.ContentRange = new(from, to, data.Length);
            return Task.FromResult(part);
        }));

        var store = new UpdatePackageStore(_directory);
        var outcome = await new UpdatePackageDownloader(store, client, TimeSpan.FromSeconds(8))
            .DownloadAsync(Direct, asset, "2.0.9", null, cancel.Token);
        var success = mode is "stalled" or "disconnected" or "slow-last-mib";
        Assert.AreEqual(1, whole);
        Assert.AreEqual(mode == "cancel", outcome.Canceled);
        Assert.AreEqual(success, outcome.Succeeded);
        Assert.AreEqual(success, store.ReadPendingRecord() is not null);
        Assert.IsFalse(Directory.EnumerateFiles(_directory, "*.part").Any());
        if (mode != "cancel")
        {
            Assert.AreEqual(2, attempts);
            Assert.AreEqual((long)prefix, firstByte);
        }
        if (success)
        {
            using var file = File.OpenRead(outcome.FilePath!);
            Assert.AreEqual(asset.Sha256, Convert.ToHexString(SHA256.HashData(file)));
        }
    }

    private sealed class InterruptedDownload(byte[] data, int prefix, Task disconnect) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (Position < prefix)
                return await base.ReadAsync(buffer[..Math.Min(prefix - (int)Position, buffer.Length)], token);
            await disconnect.WaitAsync(token);
            throw new IOException("Interrupted primary connection");
        }
    }

    private sealed class RangeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            handler(request, token);
    }

    [TestMethod]
    public void Bug491_FullscreenBudgetLeavesTimeForConnectionAndVerificationWithinOneMinute()
    {
        // Official V2.0.8. Keep at least 15 s for setup and stalls, and keep
        // the single background transfer below 3 MiB/s on a fast link.
        const long releaseSize = 123775035;
        Assert.IsTrue((double)releaseSize / DownloadPacing.BytesPerSecond <= 45);
        Assert.IsTrue(DownloadPacing.BytesPerSecond <= 3 * 1024 * 1024);
        var paced = new DownloadPacing(() => true);
        Assert.IsTrue(paced.ReadSize(81920) <= 64 * 1024);
        var normal = new DownloadPacing(() => false);
        Assert.AreEqual(81920, normal.ReadSize(81920));
        Assert.IsTrue(normal.YieldAsync(81920, default).IsCompletedSuccessfully);
    }

    [TestMethod]
    public async Task Bug489_FullScreenUsesOneStreamAndExitsTheLimitWithoutRestarting()
    {
        var payload = new byte[2 * DownloadPacing.BytesPerSecond];
        Package.CopyTo(payload, 0);
        var large = new UpdatePackageAsset(Direct.Url, payload.Length, Convert.ToHexString(SHA256.HashData(payload)));
        int calls = 0, checks = 0;
        using var client = Client((_, _) =>
        {
            calls++;
            return Task.FromResult(Reply(new MemoryStream(payload)));
        });
        var downloader = new UpdatePackageDownloader(new UpdatePackageStore(_directory), client,
            TimeSpan.FromMilliseconds(100), () => ++checks <= 2);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var outcome = await downloader.DownloadFromPlanAsync([Direct, Mirror], large, "2.0.8", _ => { }, null, default);
        Assert.IsTrue(outcome.Succeeded, outcome.FailureReason);
        Assert.IsTrue(watch.Elapsed.TotalSeconds >= 1);
        Assert.IsTrue(checks >= 3);
        Assert.AreEqual(1, calls);
        CollectionAssert.AreEqual(payload, File.ReadAllBytes(outcome.FilePath!));
    }

    [TestMethod]
    public async Task Bug490_NormalModeFallsBackToDirectWhenRegionalMirrorsAreUnreachable()
    {
        var github = new UpdateDownloadSource("https://github.com/example/app/releases/download/v1/setup.exe", "github.com", false);
        var plan = UpdateSourcePlanPolicy.Prioritize([github, Mirror], true, null);
        var calls = new ConcurrentQueue<string>();
        using var client = Client(async (host, token) =>
        {
            calls.Enqueue(host);
            if (host == Mirror.HostName) await Task.Delay(Timeout.Infinite, token);
            return Reply(new MemoryStream(Package));
        });
        var outcome = await Download(client, plan.ToArray(), winner => Assert.AreEqual(github, winner));
        Assert.IsTrue(outcome.Succeeded);
        CollectionAssert.AreEqual(new[] { Mirror.HostName, github.HostName }, calls.ToArray());
    }

    [TestMethod]
    public async Task Bug489_CancelWhilePacedLeavesNoPartialPackage()
    {
        using var cts = new CancellationTokenSource();
        using var client = Client((_, _) => Task.FromResult(Reply(new MemoryStream(Package))));
        var downloader = new UpdatePackageDownloader(new UpdatePackageStore(_directory), client,
            TimeSpan.FromSeconds(2), () => true);
        var task = downloader.DownloadFromPlanAsync([Direct, Mirror], Asset, "2.0.8", _ => { }, null, cts.Token);
        cts.CancelAfter(50);
        Assert.IsTrue((await task.WaitAsync(TimeSpan.FromSeconds(2))).Canceled);
        Assert.IsFalse(Directory.EnumerateFiles(_directory).Any());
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
