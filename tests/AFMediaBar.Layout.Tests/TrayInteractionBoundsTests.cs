using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Windows;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

// Exercise the actual Dispatcher paths without constructing a Shell icon or installing WH_MOUSE_LL.
[TestClass, DoNotParallelize]
public sealed class TrayInteractionBoundsTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Detached<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    [TestMethod]
    public void Bug506_HoverDoesNotReplacePendingAudioReadsAtPointerPollRate()
    {
        Assert.IsFalse(AudioControlViewModel.ShouldRefreshTrayValue(false, false, true, true));
        Assert.IsFalse(AudioControlViewModel.ShouldRefreshTrayValue(false, false, false, false));
        Assert.IsFalse(AudioControlViewModel.ShouldRefreshTrayValue(false, true, false, true));
        Assert.IsTrue(AudioControlViewModel.ShouldRefreshTrayValue(false, false, false, true));
        Assert.IsTrue(AudioControlViewModel.ShouldRefreshTrayValue(true, true, true, false));
    }

    [STATestMethod]
    public void Bug512_TrackPreviewReservesTheVolumeReadoutAndClearsItOnGestureChange()
    {
        var before = Translations.ActiveLanguage;
        try
        {
            foreach (var lang in Enum.GetValues<LocalizationLanguage>())
            {
                Translations.SetActiveLanguage(lang);
                VerifyVolumePreview();
            }
        }
        finally { Translations.SetActiveLanguage(before); }
    }

    private static void VerifyVolumePreview()
    {
        var shell = Detached<ShellTrayIconService>();
        var card = new TrayPreviewContent();
        var song = MediaSnapshot.Disconnected with { IsConnected = true, IsPlaying = true, Title = "洗澡时唱的歌", Artist = "莫文蔚" };
        var tip = "普通滚轮：调节当前媒体音量（当前：播放列表 30% - " + new string('X', 80) + " 100%）";
        foreach (var modifier in new InteractionModifier?[] { null, InteractionModifier.Shift,
                     InteractionModifier.LeftMouseButton, InteractionModifier.RightMouseButton })
        {
            shell.UpdateTooltip(tip, new PreviewVolume(100, Modifier: modifier));
            card.Update(song, shell.AudioHint, shell.AudioLevel);
            card.Measure(new System.Windows.Size(card.Width, card.Height));
            card.Arrange(new System.Windows.Rect(0, 0, card.Width, card.Height));
            card.UpdateLayout();
            Assert.AreEqual("100%", card.Level.Text);
            Assert.AreEqual(1d, card.FillScale.ScaleX);
            Assert.AreEqual(System.Windows.Visibility.Collapsed, card.Hint.Visibility);
            Assert.IsTrue(card.Meter.ActualWidth > 18);
            Assert.IsTrue(card.Level.TranslatePoint(new System.Windows.Point(card.Level.ActualWidth, card.Level.ActualHeight), card).X < card.Width);
            card.UpdateHint(tip, new PreviewVolume(0));
            Assert.AreEqual("0%", card.Level.Text);
            Assert.AreEqual(0d, card.FillScale.ScaleX);
            card.UpdateHint(tip, new PreviewVolume(72, Muted: true));
            Assert.AreNotEqual("72%", card.Level.Text);
            Assert.AreEqual(0d, card.FillScale.ScaleX);
            card.UpdateHint(tip, new PreviewVolume(null));
            Assert.AreEqual(System.Windows.Visibility.Collapsed, card.Meter.Visibility);
            Assert.AreEqual(System.Windows.Visibility.Collapsed, card.Level.Visibility);
        }
        shell.UpdateTooltip("输出设备");
        Assert.IsNull(shell.AudioLevel);
        card.Update(song with { IsPlaying = false }, shell.AudioHint, shell.AudioLevel);
        Assert.AreEqual(System.Windows.Visibility.Collapsed, card.VolumeRow.Visibility);
        Assert.AreEqual(System.Windows.Visibility.Visible, card.Paused.Visibility);
        card.UpdateHint(null);
        Assert.AreEqual(System.Windows.Visibility.Collapsed, card.Footer.Visibility);
    }

    [STATestMethod]
    public void Bug505_PreviewKeepsItsOwnSizeAndNeverActivates()
    {
        var content = new TrayPreviewContent();
        var window = TrayTrackPreview.CreateWindow(content);
        try
        {
            Assert.IsTrue(window.ReadLocalValue(System.Windows.FrameworkElement.StyleProperty) is null);
            Assert.AreEqual(content.Width, window.Width);
            Assert.AreEqual(content.Height, window.Height);
            Assert.IsTrue(window.MinWidth <= content.Width && window.MinHeight <= content.Height);
            Assert.IsFalse(window.ShowActivated || window.Focusable || window.IsHitTestVisible || window.ShowInTaskbar);
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void TrayPreviewFollowsPlaybackAndReplacesOnlyTheConnectedShellTip()
    {
        var shell = Detached<ShellTrayIconService>();
        var media = Detached<MediaSessionService>();
        var song = MediaSnapshot.Disconnected with { IsConnected = true, Title = "冬の花", Artist = "宮本浩次" };
        shell.UpdateTrack(song);
        Assert.IsFalse(shell.HasTrackPreview);
        using (var host = new TrayTrackPreview(shell, media))
        {
            Assert.IsTrue(shell.HasTrackPreview);
            var content = new TrayPreviewContent();
            content.Update(song, "音量 58%");
            Assert.AreEqual("冬の花", content.Track.Text);
            Assert.AreEqual("宮本浩次", content.Artist.Text);
            Assert.AreEqual("音量 58%", content.Hint.Text);
            var artwork = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96,
                System.Windows.Media.PixelFormats.Bgra32, null, new[] { -1 }, 4);
            content.Update(song with { Title = "Катюша", Artwork = artwork }, null);
            Assert.AreEqual("Катюша", content.Track.Text);
            Assert.AreEqual(System.Windows.Visibility.Collapsed, content.Hint.Visibility);
            Assert.AreEqual(System.Windows.Visibility.Collapsed, content.Fallback.Visibility);
            content.Update(song, null);
            Assert.IsNull(content.Cover.ImageSource);
            Assert.AreEqual(System.Windows.Visibility.Visible, content.Fallback.Visibility);
            shell.UpdateTrack(MediaSnapshot.Disconnected);
            Assert.IsFalse(shell.HasTrackPreview);
            shell.UpdateTrack(song);
        }
        Assert.IsFalse(shell.HasTrackPreview);
    }

    [TestMethod]
    public void TooltipFollowsSamePlayerWhileKeepingWheelFeedbackIndependent()
    {
        var shell = Detached<ShellTrayIconService>();
        var view = Detached<AudioControlViewModel>();
        Set(view, "_trayIconService", shell);
        Set(view, "_tooltipSourceId", "player");
        Set(view, "_tooltipSourceName", "Player");
        var update = typeof(AudioControlViewModel).GetMethod("OnMediaSnapshotChanged", Private)!;
        string Text() => (string)typeof(ShellTrayIconService).GetField("_tooltipText", Private)!.GetValue(shell)!;
        var song = MediaSnapshot.Disconnected with
            { IsConnected = true, SourceId = "player", SourceName = "Player", Title = "冬の花（冬之花）", Artist = "宮本浩次" };
        update.Invoke(view, [null, song]);
        Assert.AreEqual("冬の花（冬之花） - 宮本浩次", Text());
        shell.UpdateTooltip("音量 70%");
        update.Invoke(view, [null, song with { Title = "Группа крови", Artist = "Кино" }]);
        Assert.AreEqual("Группа крови - Кино\n音量 70%", Text());
        var before = Text();
        update.Invoke(view, [null, song with { Title = "Группа крови", Artist = "Кино", Position = 4 }]);
        Assert.AreSame(before, Text());
        shell.UpdateTooltip(null);
        Assert.AreEqual("Группа крови - Кино", Text());
        update.Invoke(view, [null, song with { IsConnected = false }]);
        Assert.AreEqual("Melos", Text());
    }

    [TestMethod]
    public void TooltipReservesArtistAndHintWithoutSplittingTextElements()
    {
        var text = ShellTrayIconService.FormatTooltip(string.Concat(Enumerable.Repeat("👩‍🎤", 80)),
            "  歌手\0A ", new string('x', 200));
        Assert.IsTrue(text.Length <= 127);
        StringAssert.Contains(text, "👩‍🎤… - 歌手 A\n");
        Assert.AreEqual("曲名", ShellTrayIconService.FormatTooltip("曲名", "", null));
        Assert.AreEqual("音箱", ShellTrayIconService.FormatTooltip(null, "旧歌手", "音箱"));
        Assert.AreEqual("夜 空 - 音乐人", ShellTrayIconService.FormatTooltip("夜\n空", "音乐人", "Melos"));
    }
    private static void Set(object obj, string field, object value) =>
        obj.GetType().GetField(field, Private)!.SetValue(obj, value);

    private static void PumpUntil(Func<bool> finished)
    {
        var frame = new DispatcherFrame();
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(5), DispatcherPriority.Normal,
            (_, _) => frame.Continue = !finished() && clock.ElapsedMilliseconds < 4_000, Dispatcher.CurrentDispatcher);
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.IsTrue(finished(), "The tray request did not complete.");
    }

    private sealed class Host : IDisposable
    {
        private readonly AppSettings _before = SettingsManager.Current;
        internal readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMinutes(10) };
        internal readonly AudioControlViewModel View = Detached<AudioControlViewModel>();
        internal readonly NativeMouseInputMonitor Mouse = Detached<NativeMouseInputMonitor>();
        internal readonly TrayIconBoundsCache Cache;
        internal readonly List<(TrayClickAction Action, TrayIconBounds? Area, long Press)> Opened = [];

        internal Host(TrayClickAction action, Func<TrayIconBounds?> read)
        {
            SettingsManager.Replace(new AppSettings { Interaction = GlobalInteractionSettings.Default with { TrayClickAction = action } });
            var shell = Detached<ShellTrayIconService>();
            Cache = new(read);
            Set(shell, "_isAdded", true);
            Set(shell, "_messageWindowHandle", (nint)1);
            Set(shell, "_bounds", Cache);
            Set(Mouse, "_trayIcon", shell);
            Set(View, "_mouseInputMonitor", Mouse);
            Set(View, "_trayIconService", shell);
            Set(View, "_trayTooltipTimer", Timer);
            View.FlyoutToggleRequested += (b, p) => Opened.Add((TrayClickAction.OpenAudioControl, b, p));
            View.OutputDeviceMenuRequested += (b, p) => Opened.Add((TrayClickAction.OpenOutputDeviceMenu, b, p));
            View.CurrentAppVolumeMenuRequested += (b, p) => Opened.Add((TrayClickAction.OpenCurrentAppVolumeMenu, b, p));
            Timer.Start();
        }

        internal Task Invoke(bool tooltip, long press = 0)
        {
            var method = tooltip ? "AdvanceTrayTooltipPoll" : "DispatchTrayLeftClick";
            object?[] args = tooltip ? [] : [press, new TrayMenuRequest(press == 0, null, 0)];
            return typeof(AudioControlViewModel).GetMethod(method, Private)!.Invoke(View, args) as Task ?? Task.CompletedTask;
        }

        public void Dispose()
        {
            Timer.Stop();
            SettingsManager.Replace(_before);
        }
    }

    [STATestMethod]
    [DataRow(TrayClickAction.OpenAudioControl, true)]
    [DataRow(TrayClickAction.OpenAudioControl, false)]
    [DataRow(TrayClickAction.OpenOutputDeviceMenu, false)]
    [DataRow(TrayClickAction.OpenCurrentAppVolumeMenu, false)]
    public void Bug396_BlockedBoundsNeverHoldTheTooltipOrAudioDispatcher(TrayClickAction action, bool tooltip)
    {
        var ui = Dispatcher.CurrentDispatcher;
        using var release = new ManualResetEventSlim();
        using var returned = new ManualResetEventSlim();
        bool onUi = false, responsive = false;
        int calls = 0;
        using var host = new Host(action, () =>
        {
            Interlocked.Increment(ref calls);
            onUi = ui.CheckAccess();
            release.Wait(TimeSpan.FromSeconds(onUi ? .35 : 5));
            returned.Set();
            return null;
        });
        try
        {
            Task? request = null;
            ui.InvokeAsync(() =>
            {
                ui.InvokeAsync(() => responsive = !returned.IsSet, DispatcherPriority.Send);
                request = host.Invoke(tooltip);
            });
            PumpUntil(() => request?.IsCompleted == true);
            request!.GetAwaiter().GetResult();
            Assert.AreEqual(1, calls);
            Assert.IsTrue(responsive && !onUi, "The Dispatcher waited on the Shell query.");
            Assert.IsFalse(returned.IsSet);
            Assert.AreEqual(!tooltip, host.Timer.IsEnabled);
            Assert.AreEqual(tooltip ? 0 : 1, host.Opened.Count);
            if (!tooltip) Assert.AreEqual((action, (TrayIconBounds?)null, 0L), host.Opened.Single());
        }
        finally { release.Set(); returned.Wait(TimeSpan.FromSeconds(2)); }
    }

    [STATestMethod]
    [DataRow(TrayClickAction.OpenAudioControl)]
    [DataRow(TrayClickAction.OpenOutputDeviceMenu)]
    [DataRow(TrayClickAction.OpenCurrentAppVolumeMenu)]
    public void Bug396_ColdAndWarmClicksKeepTheSameBoundsAndPress(TrayClickAction action)
    {
        var area = new TrayIconBounds(-80, 10, -40, 50);
        var count = 0;
        using var host = new Host(action, () => { Interlocked.Increment(ref count); return area; });
        Set(host.Mouse, "_leftButtonState", 6L);
        for (var i = 0; i < 2; i++)
        {
            var dispatch = Dispatcher.CurrentDispatcher.InvokeAsync(() => host.Invoke(false, 3));
            var pending = dispatch.Task.Unwrap();
            PumpUntil(() => pending.IsCompleted);
            pending.GetAwaiter().GetResult();
        }
        Assert.AreEqual(1, count);
        Assert.AreEqual(2, host.Opened.Count);
        foreach (var entry in host.Opened) Assert.AreEqual((action, (TrayIconBounds?)area, 3L), entry);
    }

    [STATestMethod]
    [DataRow("new-left")]
    [DataRow("new-right")]
    [DataRow("wheel")]
    [DataRow("restart")]
    [DataRow("disposed")]
    [DataRow("reconfigured")]
    public void Bug396_AStaleLookupNeverOpensAnOldFlyout(string change)
    {
        using var release = new ManualResetEventSlim();
        using var host = new Host(TrayClickAction.OpenAudioControl, () =>
        {
            release.Wait(TimeSpan.FromSeconds(2));
            return new(10, 10, 50, 50);
        });
        Set(host.Mouse, "_leftButtonState", 6L);
        var dispatch = Dispatcher.CurrentDispatcher.InvokeAsync(() =>
        {
            var pending = host.Invoke(false, 3);
            switch (change)
            {
                case "new-left": Set(host.Mouse, "_leftButtonState", 8L); break;
                case "new-right": Set(host.Mouse, "_rightButtonState", 2L); break;
                case "wheel": Set(host.View, "_trayLeftWheelPress", 3L); break;
                case "restart": host.Cache.Invalidate(); break;
                case "disposed": Set(host.View, "_disposed", true); break;
                case "reconfigured":
                    SettingsManager.Replace(new AppSettings { Interaction = GlobalInteractionSettings.Default with
                        { TrayClickAction = TrayClickAction.OpenOutputDeviceMenu } });
                    break;
            }
            release.Set();
            return pending;
        }).Task.Unwrap();
        PumpUntil(() => dispatch.IsCompleted);
        dispatch.GetAwaiter().GetResult();
        Assert.AreEqual(0, host.Opened.Count);
    }
}
