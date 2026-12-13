using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.NetEaseMusic;
using AFMediaBar.Classes.Services.QQMusic;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
[DoNotParallelize]
public sealed class FavoriteSelectionBoundaryTests
{
    private static FieldInfo Field(string name) => typeof(QQMusicFavoriteService)
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static MediaSessionService Session() =>
        (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));

    private static MediaSnapshot First => MediaSnapshot.Disconnected with
    {
        IsConnected = true, Title = "Song", Artist = "Singer",
        SourceId = NetEaseMediaProvider.MemoryPlayerSourceId, Duration = 202
    };

    [STATestMethod]
    [DataRow(false, "title")]
    [DataRow(false, "artist")]
    [DataRow(false, "disconnect")]
    [DataRow(true, "other-player")]
    [DataRow(true, "title")]
    [DataRow(true, "disconnect")]
    public async Task Bug198_AQueuedPlayerChangeMustBlockOldFavoriteButtons(bool cloud, string change)
    {
        var original = SettingsManager.Current;
        try
        {
            // A disconnected fake, no saved login and a stubbed local command. No external effects.
            SettingsManager.Replace(new AppSettings());
            var session = Session();
            using var service = new QQMusicFavoriteService(session, Dispatcher.CurrentDispatcher);
            var shown = new QQMusicFavoriteState(QQMusicFavoritePhase.Ready, Liked: true);
            Field("_state").SetValue(service, shown);
            Field("_resolveCts").SetValue(service, new CancellationTokenSource());
            if (cloud)
            {
                Field("_resolvedNetEaseSongId").SetValue(service, 42L);
                Field("_resolvedTrackKey").SetValue(service,
                    QQMusicFavoriteResolveKey.Build("NetEaseCloud", First.Title, First.Artist, First.Duration));
            }
            else
            {
                Field("_clientTrack").SetValue(service, First);
                Field("_applyPlayerFavorite").SetValue(service,
                    new ApplyPlayerFavorite((_, _, _) => Task.FromResult<bool?>(false)));
                Field("_resolvedTrackKey").SetValue(service,
                    QQMusicFavoriteService.BuildClientFavoriteResolveKey(First, false, true));
            }

            var updated = change switch
            {
                "title" => First with { Title = "Next" },
                "artist" => First with { Artist = "Other" },
                "other-player" => First with { SourceId = "Spotify" },
                _ => MediaSnapshot.Disconnected
            };
            typeof(MediaSessionService).GetProperty(nameof(session.CurrentSnapshot))!.SetValue(session, updated);
            await service.ToggleLikeAsync(shown);
            Assert.AreSame(shown, service.CurrentState);
            Assert.AreEqual(0L, Field("_clientOperation").GetValue(service));
        }
        finally { SettingsManager.Replace(original); }
    }

    private sealed class Reply(Action duringRequest) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var json = ++Calls == 1
                ? """{"code":200,"account":{"id":123},"profile":{"nickname":"Synthetic"}}"""
                : """{"code":200,"ids":[101,202]}""";
            if (Calls == 2) duringRequest();
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
        }
    }

    [STATestMethod]
    [DataRow("signout")]
    [DataRow("switch")]
    [DataRow("same")]
    public async Task Bug199_PreviousAccountVerificationCannotReplaceTheAccountOrRefillItsCache(string action)
    {
        var original = SettingsManager.Current;
        try
        {
            var first = NetEaseCookieVault.Save(NetEaseCookiePolicy.BuildCookieString("mock-source"));
            var next = action == "switch" ? NetEaseCookieVault.Save(NetEaseCookiePolicy.BuildCookieString("mock-next", uid: "456")) : null;
            Assert.IsNotNull(first);
            if (action == "switch") Assert.IsNotNull(next);
            SettingsManager.Replace(new AppSettings { NetEaseFavorite = new(true, first) });
            using var handler = new Reply(() =>
            {
                if (action != "same")
                    SettingsManager.SetNetEaseFavoriteSettings(new(true, next));
            });
            using var service = new QQMusicFavoriteService(Session(), Dispatcher.CurrentDispatcher, handler);
            var status = await service.VerifyNetEaseCredentialsAsync();
            Assert.AreEqual(2, handler.Calls);
            var cache = (HashSet<long>)Field("_netEaseLikedIds").GetValue(service)!;
            if (action == "same")
            {
                Assert.AreEqual(QQMusicFavoriteOutcome.Success, status.Outcome);
                Assert.AreEqual("123", NetEaseCookieVault.Load(SettingsManager.Current.NetEaseFavorite.CookieCipher)?.Uid);
                Assert.IsTrue(cache.SetEquals([101, 202]));
            }
            else
            {
                Assert.IsTrue(SettingsManager.Current.NetEaseFavorite.CookieCipher == next, "A retired login was restored");
                Assert.AreEqual(0, cache.Count);
                Assert.AreEqual("", status.DisplayIdentity);
                Assert.AreNotEqual(QQMusicFavoriteOutcome.Success, status.Outcome);
            }
        }
        finally { SettingsManager.Replace(original); }
    }
}
