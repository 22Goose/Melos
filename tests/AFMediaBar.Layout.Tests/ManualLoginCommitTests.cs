using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.QQMusic;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ManualLoginCommitTests
{
    private sealed class Reply(string mode, Action beforeReply) : HttpMessageHandler
    {
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            Requests++;
            beforeReply();
            var data = mode switch
            {
                "single" => """{"code":0,"req":{"code":0,"data":{"dirinfo":{"songnum":1},"songlist":[{"mid":"demo"}]}}}""",
                "expired" => """{"code":0,"req":{"code":1000}}""",
                "missing" => """{"code":0,"req":{"code":0}}""",
                "invalid" => """{"code":0,"req":{"code":0,"data":{"dirinfo":{"songnum":10},"songlist":[]}}}""",
                "empty" => """{"code":"0","req":{"code":"0","data":{"dirinfo":{"songnum":"0"}}}}""",
                "malformed" => """{"code":0,"req":{"code":0,"data":{"songlist":[{}]}}}""",
                "timeout" => throw new TaskCanceledException("test only"),
                "corrupt" => "[",
                _ => """{"code":0,"req":{"code":0,"data":{"dirinfo":{"songnum":42},"songlist":[{"mid":"demo"}]}}}"""
            };
            return Task.FromResult(new HttpResponseMessage(mode == "offline" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
                { Content = new StringContent(data) });
        }
    }

    [STATestMethod]
    [DataRow("ok")]
    [DataRow("empty")]
    [DataRow("expired")]
    [DataRow("offline")]
    [DataRow("invalid")]
    [DataRow("malformed")]
    [DataRow("corrupt")]
    [DataRow("missing")]
    [DataRow("timeout")]
    [DataRow("signout")]
    [DataRow("other")]
    [DataRow("cancel")]
    [DataRow("no-input")]
    public async Task Bug211_OnlySaveVerifiedCurrentDraftsAndKeepExistingLoginOnFailure(string mode)
    {
        var original = SettingsManager.Current;
        try
        {
            var saved = QQMusicCookieVault.Save("uin=o11111111; qm_keyst=fixture-A");
            Assert.IsNotNull(saved);
            SettingsManager.Replace(new AppSettings { QQMusicFavorite = new(false, saved) });
            using var cancel = new CancellationTokenSource();
            string? expected = saved;
            using var stub = new Reply(mode, () =>
            {
                if (mode is "other" or "signout")
                {
                    expected = mode == "other" ? QQMusicCookieVault.Save("uin=o33333333; qm_keyst=fixture-C") : null;
                    SettingsManager.SetQQMusicFavoriteSettings(new(false, expected));
                }
                if (mode == "cancel") cancel.Cancel();
            });
            var session = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
            using var service = new QQMusicFavoriteService(session, Dispatcher.CurrentDispatcher, stub);
            try
            {
                var reply = await service.VerifyAndSaveAsync(
                    mode == "no-input" ? "" : "uin=o22222222; qm_keyst=fixture-B", cancel.Token);
                Assert.AreNotEqual("cancel", mode);
                if (mode is "ok" or "empty")
                {
                    Assert.AreEqual(QQMusicFavoriteOutcome.Success, reply.Outcome);
                    var cipher = SettingsManager.Current.QQMusicFavorite.CookieCipher;
                    Assert.IsTrue(cipher != saved && cipher is not null && !cipher.Contains("fixture"));
                    Assert.AreEqual("22222222", QQMusicCookieVault.Load(cipher)?.Uin);
                }
                else
                {
                    Assert.AreEqual(mode == "expired" ? QQMusicFavoriteOutcome.NotLoggedIn : QQMusicFavoriteOutcome.Failed,
                        reply.Outcome);
                }
            }
            catch (OperationCanceledException) when (mode == "cancel") { }
            Assert.AreEqual(mode == "no-input" ? 0 : 1, stub.Requests);
            if (mode is not ("ok" or "empty"))
                Assert.IsTrue(SettingsManager.Current.QQMusicFavorite.CookieCipher == expected);
            Assert.IsFalse(SettingsManager.Current.QQMusicFavorite.Enabled);
        }
        finally { SettingsManager.Replace(original); }
    }

    [STATestMethod]
    [DataRow("same")]
    [DataRow("signout")]
    [DataRow("switch")]
    public async Task Bug220_LateSavedLoginCheckCannotRepublishThePreviousAccount(string action)
    {
        var original = SettingsManager.Current;
        try
        {
            var first = QQMusicCookieVault.Save("uin=o11111111; qm_keyst=fixture-A");
            var next = action == "switch" ? QQMusicCookieVault.Save("uin=o33333333; qm_keyst=fixture-C") : null;
            Assert.IsNotNull(first);
            if (action == "switch") Assert.IsNotNull(next);
            SettingsManager.Replace(new AppSettings { QQMusicFavorite = new(true, first) });
            using var handler = new Reply("single", () =>
            {
                if (action != "same") SettingsManager.SetQQMusicFavoriteSettings(new(true, next));
            });
            var session = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
            using var service = new QQMusicFavoriteService(session, Dispatcher.CurrentDispatcher, handler);
            var result = await service.VerifyCredentialsAsync();
            Assert.AreEqual(1, handler.Requests);
            var cache = (HashSet<string>)typeof(QQMusicFavoriteService).GetField("_likedMids",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
            if (action == "same")
            {
                Assert.AreEqual(QQMusicFavoriteOutcome.Success, result.Outcome);
                Assert.IsTrue(cache.Contains("demo"));
            }
            else
            {
                Assert.AreEqual(0, cache.Count, "The previous account was signed out while the reply was in flight.");
                Assert.AreNotEqual(QQMusicFavoriteOutcome.Success, result.Outcome);
                Assert.IsTrue(string.IsNullOrEmpty(result.Uin));
                Assert.IsTrue(SettingsManager.Current.QQMusicFavorite.CookieCipher == next);
            }
        }
        finally { SettingsManager.Replace(original); }
    }
}
