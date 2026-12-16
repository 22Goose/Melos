using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using AFMediaBar.Classes.Models.Updates;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>
/// 保留实测较快的安装包响应，后续在原连接上继续读取。只在用户下载时使用。
/// Keeps the winning installer stream open for the actual download. Never used for manifest checks.
/// </summary>
internal sealed class UpdateDownloadStart(
    UpdateDownloadSource source, HttpResponseMessage response, Stream stream,
    ReadOnlyMemory<byte> prefix, double bytesPerSecond) : IDisposable
{
    private const int BlockSize = 256 * 1024;
    internal const int SampleLimit = 2 * BlockSize;
    private const int MaxCandidates = 4;
    private const int MinSample = 16 * 1024;
    internal UpdateDownloadSource Source { get; } = source;
    internal HttpResponseMessage Response => response;
    internal UpdateDownloadSource? FastBackup { get; private set; }
    internal Stream Stream { get; } = stream;
    internal ReadOnlyMemory<byte> Prefix { get; } = prefix;
    private double BytesPerSecond { get; } = bytesPerSecond;

    public void Dispose() => response.Dispose();

    internal bool YieldedToBackup { get; private set; }
    private long _windowBytes;
    private TimeSpan _windowStart;

    // Protect progress on large downloads. Check only the first selected response, never its retries.
    internal bool TryYieldToBackup(long received, long? size, TimeSpan networkTime)
    {
        if (FastBackup is null || size is null || size - received < 8 * 1024 * 1024 ||
            received > Math.Clamp(size.Value / 20, 2 * 1024 * 1024, 6 * 1024 * 1024))
            return false;

        // A fast first MiB can hide a subsequent trickle for minutes. Measure the
        // next interval independently; never discard a large partial installer.
        if (received <= 2 * 1024 * 1024 && networkTime.TotalSeconds >= 15 &&
            (received - Prefix.Length) / networkTime.TotalSeconds < 64 * 1024)
            return YieldedToBackup = true;
        if (_windowBytes == 0)
        {
            // Extend the check beyond 2 MiB only after a measured fast start.
            var body = received - Prefix.Length;
            if (body < 512 * 1024 || body < 256 * 1024 * networkTime.TotalSeconds) return false;
        }
        else
        {
            var elapsed = (networkTime - _windowStart).TotalSeconds;
            if (elapsed < 15) return false;
            if (received - _windowBytes < 64 * 1024 * elapsed)
                return YieldedToBackup = true;
        }
        _windowBytes = received;
        _windowStart = networkTime;
        return false;
    }

    internal static async Task<UpdateDownloadStart?> SelectAsync(
        HttpClient client, IReadOnlyList<UpdateDownloadSource> plan, TimeSpan timeout, CancellationToken token)
    {
        if (plan.Count < 2 || token.IsCancellationRequested) return null;

        // The deadline applies only to sampling. A working route need not wait for unreachable hosts.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        using var race = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        // Give a preferred accelerator a short head start. A slow or unreachable
        // mirror still competes with the origin before the sampling deadline.
        var attempts = plan.Take(MaxCandidates).Select(s => SampleAsync(client, s, race.Token,
            plan[0].IsAccelerated && !s.IsAccelerated && GitHubAcceleratorPolicy.CanAccelerate(s.Url)
                ? TimeSpan.FromMilliseconds(Math.Min(500, timeout.TotalMilliseconds / 4)) : TimeSpan.Zero)).ToArray();
        var pending = attempts.ToList();
        UpdateDownloadStart? winner = null;
        try
        {
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(done);
                if (await done.ConfigureAwait(false) is { } measured)
                {
                    // Wait for slower handshakes at most as long as the first route would
                    // need for another MiB. Fast connections need only a short comparison.
                    race.CancelAfter(ComparisonWindow(measured.BytesPerSecond));
                    break;
                }
            }

            var samples = await Task.WhenAll(attempts).ConfigureAwait(false);
            if (token.IsCancellationRequested) return null;
            // Stable sort keeps the original order on ties. Keep only the backup URL, never its connection.
            var ranked = samples.OfType<UpdateDownloadStart>().OrderByDescending(s => s.BytesPerSecond).ToArray();
            winner = ranked.FirstOrDefault();
            if (winner is not null && ranked.Length > 1 && ranked[1].BytesPerSecond >= 256 * 1024)
                winner.FastBackup = ranked[1].Source;
            return winner;
        }
        finally
        {
            foreach (var task in attempts)
                if (task.IsCompletedSuccessfully && task.Result != winner)
                    task.Result?.Dispose();
        }
    }

    internal static TimeSpan ComparisonWindow(double bytesPerSecond) =>
        TimeSpan.FromSeconds(Math.Clamp(1024 * 1024 / bytesPerSecond, 0.1, 1.0));

    private static async Task<(int Bytes, double Rate)> ReadBlockAsync(
        Stream stream, Memory<byte> buffer, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        int count = 0;
        while (count < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[count..], token).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
            if (count >= MinSample && Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 650)
                break;
        }
        return (count, count / Math.Max(0.020, Stopwatch.GetElapsedTime(start).TotalSeconds));
    }

    private static async Task<UpdateDownloadStart?> SampleAsync(
        HttpClient client, UpdateDownloadSource source, CancellationToken token, TimeSpan delay)
    {
        HttpResponseMessage? response = null;
        try
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token).ConfigureAwait(false);
            // Stream a regular GET so that the winner needs neither a second handshake nor Range support.
            response = await client.GetAsync(source.Url, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var buffer = new byte[SampleLimit];
            // Ignore time to first byte for throughput. A fast HTML error page must not win.
            await stream.ReadExactlyAsync(buffer.AsMemory(0, 2), token).ConfigureAwait(false);
            if (buffer[0] != 'M' || buffer[1] != 'Z') return null;

            var first = await ReadBlockAsync(stream, buffer.AsMemory(2, BlockSize - 2), token).ConfigureAwait(false);
            int count = 2 + first.Bytes;
            if (count < MinSample) return null;
            double rate = first.Rate;
            // A buffered burst can look like a fast link. Test a second block only for fast starts.
            if (count == BlockSize && rate >= 1024 * 1024)
            {
                var next = await ReadBlockAsync(stream, buffer.AsMemory(BlockSize), token).ConfigureAwait(false);
                count += next.Bytes;
                rate = Math.Min(rate, next.Rate);
            }
            if (token.IsCancellationRequested || rate == 0) return null;
            var sample = new UpdateDownloadStart(source, response, stream, buffer.AsMemory(0, count), rate);
            response = null; // The selected response now owns the stream until verification finishes.
            return sample;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            response?.Dispose();
        }
    }
}
