using System.Net;
using System.Net.Http;

namespace AFMediaBar.Classes.Services.Lyrics;

/// <summary>
/// 歌词子系统共享的受管 <see cref="HttpClient"/> 池，统一收敛连接复用、DNS 轮换、超时与安全策略。
/// Managed shared <see cref="HttpClient"/> instances for the lyrics subsystem, centralizing connection pooling,
/// DNS rotation, timeouts, and security boundaries.
/// </summary>
internal static class LyricsHttpClients
{
    private static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

    private const string CatalogUserAgent = "AFMediaBar/1.0";
    private const string SharePageUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    /// <summary>
    /// 用于官方目录接口（如 QQ 音乐桌面目录检索）的共享客户端：禁 Cookie、禁自动重定向、受控连接池。
    /// Shared client for catalog API lookups (such as QQ Music desktop catalog): cookies disabled, auto-redirect disabled, pooled connections bounded.
    /// </summary>
    internal static HttpClient Catalog { get; } = CreateClient(CatalogUserAgent);

    /// <summary>
    /// 用于用户显式粘贴的分享页/短链解析（汽水、酷我、酷狗）的共享客户端：强禁自动重定向与 Cookie，由调用方按白名单逐跳校验。
    /// Shared client for explicit user-supplied share links (Soda, Kuwo, Kugou): auto-redirect and cookies strictly disabled so callers validate every redirect hop against host allowlists.
    /// </summary>
    internal static HttpClient SharePage { get; } = CreateClient(SharePageUserAgent);

    // A transient share-page failure must reach the retry action, not the empty-match result.
    internal static bool IsSuccessfulShareResponse(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
            (int)response.StatusCode >= 500)
            response.EnsureSuccessStatusCode();
        return response.IsSuccessStatusCode;
    }

    private static HttpClient CreateClient(string userAgent)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = PooledConnectionLifetime,
            PooledConnectionIdleTimeout = PooledConnectionIdleTimeout,
            MaxConnectionsPerServer = 8,
            ConnectTimeout = ConnectTimeout
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = DefaultRequestTimeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }
}
