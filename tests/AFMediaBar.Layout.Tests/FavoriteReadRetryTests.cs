using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Threading;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.QQMusic;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class FavoriteReadRetryTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly MediaSnapshot Track = MediaSnapshot.Disconnected with
    {
        IsConnected = true, Title = "Song", Artist = "Singer", SourceId = "Tencent.QQMusic", Duration = 200
    };

    private static void Set(object owner, string name, object value) =>
        owner.GetType().GetField(name, Instance)!.SetValue(owner, value);

    private sealed class Reply : HttpMessageHandler
    {
        internal List<string> Methods { get; } = [];
        internal TaskCompletionSource<bool> Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            using var request = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(token));
            var method = request.RootElement.GetProperty("req").GetProperty("method").GetString()!;
            Methods.Add(method);
            var recover = Methods.Count != 1 && await Resume.Task.WaitAsync(token);
            var json = method switch
            {
                "CgiGetDiss" when !recover => """{"code":0,"req":{"code":4001}}""",
                "CgiGetDiss" => """{"code":0,"req":{"code":0,"data":{"dirinfo":{"songnum":1},"songlist":[{"id":1,"mid":"fixture","title":"Song","singer":"Singer","interval":200}]}}}""",
                "IsSongFanByMid" => """{"code":0,"req":{"code":0,"data":{"m_fan":{"fixture":true}}}}""",
                _ => throw new InvalidOperationException(method)
            };
            return new HttpResponseMessage { Content = new StringContent(json) };
        }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Bug501_RetryReadsOnceAndCannotToggleOrRefillTheAutomaticBudget(bool recover)
    {
        var original = SettingsManager.Current;
        try
        {
            var cipher = QQMusicCookieVault.Save("uin=o11111111; qm_keyst=fixture");
            SettingsManager.Current = new AppSettings { QQMusicFavorite = new(true, cipher) };
            var media = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
            using var reply = new Reply();
            using var service = new QQMusicFavoriteService(media, Dispatcher.CurrentDispatcher, reply);
            var key = QQMusicFavoriteResolveKey.Build(Track);
            Set(service, "_noMatchDeferredKey", key);
            Set(service, "_noMatchDeferredCount", QQMusicFavoriteResolveRetryPolicy.DeferredRetryCount);
            void Select(MediaSnapshot track) =>
                typeof(MediaSessionService).GetProperty(nameof(media.CurrentSnapshot))!.SetValue(media, track);
            Select(Track);
            await (Task)typeof(QQMusicFavoriteService).GetMethod("EvaluateAsync", Instance)!.Invoke(service, null)!;
            var error = service.CurrentState;
            Assert.AreEqual(QQMusicFavoritePhase.Error, error.Phase);
            Assert.IsFalse(error.CanToggle);
            Select(Track with { QQRecordingVersion = 7 });
            await service.InvokeFavoriteAsync(error);
            Select(Track);
            await service.InvokeFavoriteAsync(error with { });
            Assert.AreEqual(1, reply.Methods.Count);

            var pending = service.InvokeFavoriteAsync(error);
            Assert.AreEqual(QQMusicFavoritePhase.Resolving, service.CurrentState.Phase);
            await service.InvokeFavoriteAsync(error);
            reply.Resume.SetResult(recover);
            await pending.WaitAsync(TimeSpan.FromSeconds(3));
            var result = service.CurrentState;
            Assert.AreEqual(recover ? QQMusicFavoritePhase.Ready : QQMusicFavoritePhase.Error, result.Phase);
            if (recover) Assert.AreEqual(true, result.Liked);
            else Assert.AreEqual(QQMusicFavoriteResolveRetryPolicy.DeferredRetryCount,
                typeof(QQMusicFavoriteService).GetField("_noMatchDeferredCount", Instance)!.GetValue(service));
            await service.InvokeFavoriteAsync(error);
            Assert.AreSame(result, service.CurrentState);
            CollectionAssert.AreEqual(recover
                ? new[] { "CgiGetDiss", "CgiGetDiss", "IsSongFanByMid" }
                : new[] { "CgiGetDiss", "CgiGetDiss" }, reply.Methods);
        }
        finally { SettingsManager.Current = original; }
    }

    [STATestMethod]
    [DataRow("changed-recording")]
    [DataRow("disabled")]
    [DataRow("disconnected")]
    public async Task Bug501_NetEaseErrorCannotRetryAfterTheSelectionChanged(string reason)
    {
        var original = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings { NetEaseFavorite = new(reason != "disabled", null) };
            var media = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
            using var resolution = new CancellationTokenSource();
            using var reply = new Reply();
            using var service = new QQMusicFavoriteService(media, Dispatcher.CurrentDispatcher, reply);
            var track = Track with { SourceId = "cloudmusic.exe", NetEaseRecordingId = "101" };
            var error = new QQMusicFavoriteState(QQMusicFavoritePhase.Error) { ClientName = "Cloud Music" };
            Set(service, "_state", error);
            Set(service, "_resolveCts", resolution);
            Set(service, "_resolvedTrackKey", QQMusicFavoriteService.NetEaseCloudKey(track));
            var next = reason switch
            {
                "changed-recording" => track with { NetEaseRecordingId = "202" },
                "disconnected" => MediaSnapshot.Disconnected,
                _ => track
            };
            typeof(MediaSessionService).GetProperty(nameof(media.CurrentSnapshot))!.SetValue(media, next);
            await service.InvokeFavoriteAsync(error);
            Assert.AreSame(error, service.CurrentState);
            Assert.IsFalse(resolution.IsCancellationRequested);
            Assert.AreEqual(0, reply.Methods.Count);
        }
        finally { SettingsManager.Current = original; }
    }

    [STATestMethod]
    [DataRow(typeof(TaskbarFullPanelWindow), "Tencent.QQMusic")]
    [DataRow(typeof(DesktopMusicCardWindow), "cloudmusic.exe")]
    public void Bug501_CardHeartsExposeRetryThenDisableWhileReading(Type type, string sourceId)
    {
        var card = RuntimeHelpers.GetUninitializedObject(type);
        Set(card, "_snapshot", Track with { SourceId = sourceId });
        Set(card, "_activeColorField", PanelColorFieldPolicy.BuildFromColor(
            System.Windows.Media.Colors.Navy, null, isLightCover: false, isChromatic: true));
        var buttons = new List<Wpf.Ui.Controls.Button>();
        foreach (var prefix in type == typeof(DesktopMusicCardWindow)
            ? new[] { "", "Wide", "Square", "Bar" } : new[] { "" })
        {
            var button = new Wpf.Ui.Controls.Button();
            Set(card, prefix + "FavoriteButton", button);
            Set(card, prefix + "FavoriteIcon", new HiFiTransportIcon());
            buttons.Add(button);
        }
        void Show(QQMusicFavoritePhase phase) => type.GetMethod("ApplyFavoriteState", Instance)!
            .Invoke(card, [new QQMusicFavoriteState(phase)]);
        Show(QQMusicFavoritePhase.Error);
        foreach (var button in buttons)
        {
            Assert.IsTrue(button.IsEnabled);
            Assert.AreEqual(Translations.Get("Panel.FullPanel.Favorite.Error"), AutomationProperties.GetName(button));
        }
        Show(QQMusicFavoritePhase.Resolving);
        Assert.IsTrue(buttons.All(button => !button.IsEnabled));
    }
}
