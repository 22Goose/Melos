using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using AFMediaBar.Classes.Services.Updates;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 更新清单端点解析：主地址与一方 GitHub Pages 回退地址顺序，以及环境变量覆盖行为。
/// Update manifest endpoint resolution: primary and first-party GitHub Pages fallback ordering plus environment override.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class UpdateManifestClientTests
{
    /// <summary>Only first-party endpoints may provide the expected installer digest.</summary>
    [TestMethod]
    public void ResolveEndpoints_IncludesFirstPartyGitHubPagesFallback()
    {
        var previous = Environment.GetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, null);
            var endpoints = UpdateManifestClient.ResolveEndpoints();

            Assert.AreEqual(3, endpoints.Count);
            Assert.AreEqual("https://api.github.com/repos/Yourkaikai/Melos/contents/docs/latest.json?ref=main", endpoints[0]);
            Assert.AreEqual("https://raw.githubusercontent.com/Yourkaikai/Melos/main/docs/latest.json", endpoints[2]);
            Assert.AreEqual("https://yourkaikai.github.io/Melos/latest.json", endpoints[1]);
            foreach (var endpoint in endpoints)
            {
                Assert.IsTrue(Uri.TryCreate(endpoint, UriKind.Absolute, out var uri));
                Assert.AreEqual(Uri.UriSchemeHttps, uri.Scheme);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, previous);
        }
    }

    [TestMethod]
    public async Task RateLimitedRepositoryApiUsesTheNewerValidFallback()
    {
        using var client = new HttpClient(new FallbackResponses());
        var result = await new UpdateManifestClient(client).FetchAsync("Melos/1.1.1", default);

        Assert.AreEqual("1.1.3", result.Manifest?.Version);
        Assert.AreEqual("raw.githubusercontent.com", new Uri(result.Endpoint!).Host);
    }

    [TestMethod]
    [DataRow("api.github.com", "charset")]
    [DataRow("yourkaikai.github.io", "charset")]
    [DataRow("yourkaikai.github.io", "timeout")]
    [DataRow("api.github.com", "brokenText")]
    public async Task Bug613_BadResponseDoesNotHideAWorkingRelease(string brokenHost, string failure)
    {
        using var client = new HttpClient(new ManifestResponses(host =>
        {
            if (host == brokenHost)
            {
                if (failure == "timeout") throw new OperationCanceledException();
                if (failure == "brokenText")
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"product\":\"melos\",\"version\":\"3.1\",\"title\":\"\\uD83C\"}")
                    };
                var error = new StringContent("Connection unavailable");
                error.Headers.ContentType!.CharSet = "unknown-gateway-encoding";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = error };
            }
            return host == "raw.githubusercontent.com"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"product\":\"melos\",\"version\":\"3.1\"}") }
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }));
        var result = await new UpdateManifestClient(client).FetchAsync("Melos/2.0.13", default);
        Assert.AreEqual("3.1", result.Manifest?.Version);
        Assert.AreEqual("raw.githubusercontent.com", new Uri(result.Endpoint!).Host);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(() =>
            new UpdateManifestClient(client).FetchAsync("Melos/2.0.13", cancelled.Token));
    }

    [TestMethod]
    public async Task Bug613_CleartextRemoteOverrideCannotProvideARelease()
    {
        var previous = Environment.GetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, "http://updates.example/latest.json");
            var calls = 0;
            using var client = new HttpClient(new ManifestResponses(_ =>
            {
                calls++;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            var result = await new UpdateManifestClient(client).FetchAsync("Melos/2.0.13", default);
            Assert.IsFalse(result.Succeeded);
            Assert.AreEqual(0, calls);
        }
        finally { Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, previous); }
    }

    private sealed class ManifestResponses(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request.RequestUri!.Host));
    }

    [TestMethod]
    [DataRow("small")]
    [DataRow("redirect")]
    [DataRow("oversized")]
    public async Task Bug613_ProductionTransportReadsOnlyABoundedDirectManifest(string responseKind)
    {
        var previous = Environment.GetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/latest.json";
            Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, url);
            var check = new UpdateManifestClient().FetchAsync("Melos/2.0.13", stop.Token);
            using var socket = await listener.AcceptTcpClientAsync(stop.Token);
            using var stream = socket.GetStream();
            using var reader = new StreamReader(stream);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(stop.Token))) { }
            var body = "{\"product\":\"melos\",\"version\":\"3.1\"}";
            if (responseKind == "oversized") body = body.PadRight(256 * 1024 + 1);
            if (responseKind == "redirect") body = string.Empty;
            var response = responseKind == "redirect"
                ? "HTTP/1.1 302 Found\r\nLocation: /other\r\nContent-Length: 0\r\n"
                : "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n";
            // No declared size on the 200 response. The bound must apply as bytes arrive.
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response + "Connection: close\r\n\r\n" + body), stop.Token);
            socket.Client.Shutdown(SocketShutdown.Send);
            listener.Stop();
            var result = await check;
            Assert.AreEqual(responseKind == "small", result.Succeeded);
            if (responseKind == "redirect") StringAssert.Contains(result.FailureReason, "302");
        }
        finally { Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, previous); }
    }

    private sealed class FallbackResponses : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var host = request.RequestUri!.Host;
            if (host == "api.github.com")
            {
                Assert.AreEqual("application/vnd.github.raw+json", request.Headers.Accept.Single().MediaType);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            }

            var version = host == "yourkaikai.github.io" ? "1.1.2" : "1.1.3";
            var manifest = System.Text.Json.JsonSerializer.Serialize(new { product = "melos", version });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(manifest) });
        }
    }

    /// <summary>测试/验收覆盖变量仍完全替换默认端点列表，不会悄悄回退到线上地址。/ The override variable still replaces the entire endpoint list without falling back to live URLs.</summary>
    [TestMethod]
    public void ResolveEndpoints_EnvironmentOverrideReplacesAllDefaults()
    {
        var previous = Environment.GetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(
                UpdateManifestClient.ManifestUrlOverrideVariable,
                "  http://127.0.0.1:8080/latest.json  ");

            var endpoints = UpdateManifestClient.ResolveEndpoints();

            Assert.AreEqual(1, endpoints.Count);
            Assert.AreEqual("http://127.0.0.1:8080/latest.json", endpoints[0]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(UpdateManifestClient.ManifestUrlOverrideVariable, previous);
        }
    }
}
