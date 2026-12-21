using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Utils;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PixelRect = System.Drawing.Rectangle;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleCardGestureTests
{
    [STATestMethod, DoNotParallelize]
    public void Bug636_DetachedButtonsHaveTheirOwnHitTargetsBeforeDragOrResize()
    {
        var saved = SettingsManager.Current;
        var monitor = new MonitorUtil.MonitorInfo { monitorArea = new Rect(0, 0, 1920, 1080), dpiX = 96, dpiY = 96 };
        GameCapsuleWindow? window = null;
        try
        {
            SettingsManager.Current = new AppSettings
            {
                TaskbarExperience = TaskbarExperienceSettings.Default with
                {
                    MediaControlsVisible = true, SpectrumVisible = false,
                    RestProgressVisible = true, CapsuleProgressSeekEnabled = true
                }
            };
            window = new GameCapsuleWindow(0, monitor,
                (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
                { Left = -20000, Top = -20000, Opacity = 0, Width = 384, Height = 64, SizeToContent = SizeToContent.Manual };
            var bar = window.Controls;
            var song = MediaSnapshot.Disconnected with
            {
                IsConnected = true, SourceId = "test", Title = "First", CanPlayPause = true,
                CanSkipNext = true, CanSkipPrevious = true, IsPlaying = true, CanSeek = true, Duration = 180
            };
            bar.ApplyFloatingLayout(null);
            bar.ApplyPrimaryLength(384);
            window.Update(song);
            window.Show();
            window.UpdateLayout();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, bool value) => typeof(GameCapsuleWindow).GetField(name, flags)!.SetValue(window, value);
            Point Center(FrameworkElement b) => b.TranslatePoint(new Point(b.ActualWidth/2, b.ActualHeight/2), window);
            bool Hand(FrameworkElement b) => (window.InputHitTest(Center(b)) as FrameworkElement)?.Cursor == System.Windows.Input.Cursors.Hand;
            Set("_landed", true);
            Set("_unlocked", true);
            var buttons = new[] { bar.TaskbarRestPreviousButton, bar.TaskbarRestPlayPauseButton, bar.TaskbarRestNextButton };
            foreach (var button in buttons)
                Assert.IsTrue(button.IsVisible && Hand(button), button.Name);
            var commands = new List<string>();
            bar.SkipPreviousRequested += (_, _) => commands.Add("previous");
            bar.SkipNextRequested += (_, _) => commands.Add("next");
            bar.RequestPlaybackAsync = (_, play) =>
            {
                commands.Add(play ? "play" : "pause");
                return Task.FromResult(true);
            };
            foreach (var button in buttons)
            {
                var point = Center(button);
                Assert.IsTrue(window.BeginTransportPress(point));
                Assert.IsFalse(window.IsMouseCaptured);
                Assert.IsTrue(window.ReleaseTransportPress(point, false));
                Assert.IsFalse(window.ReleaseTransportPress(point, false));
            }
            CollectionAssert.AreEqual(new[] { "previous", "pause", "next" }, commands);
            Assert.IsTrue(window.BeginTransportPress(Center(buttons[0])));
            window.ReleaseTransportPress(Center(buttons[2]), false);
            Assert.IsTrue(window.BeginTransportPress(Center(buttons[2])));
            window.Update(song with { Title = "Second" });
            window.Update(song);
            window.ReleaseTransportPress(Center(buttons[2]), false);
            Assert.IsTrue(window.BeginTransportPress(Center(buttons[2])));
            window.Update(song with { CanSkipNext = false });
            window.Update(song);
            window.ReleaseTransportPress(Center(buttons[2]), false);
            var recording = song with { SourceId = "cloudmusic.exe", NetEaseRecordingId = "1" };
            window.Update(recording);
            Assert.IsTrue(window.BeginTransportPress(Center(buttons[2])));
            window.Update(recording with { NetEaseRecordingId = "2" });
            window.ReleaseTransportPress(Center(buttons[2]), false);
            window.Update(song);
            Assert.IsTrue(window.BeginTransportPress(Center(buttons[1])));
            window.ReleaseTransportPress(Center(buttons[1]), true);
            Assert.AreEqual(3, commands.Count);
            Assert.IsFalse(Hand(bar.SongInfoStackPanel));
            foreach (var name in new[] { "_inFlight", "_returning" })
            {
                Set(name, true);
                Assert.IsFalse(buttons.Any(Hand));
                Set(name, false);
            }
            Set("_unlocked", false);
            Assert.IsFalse(buttons.Any(Hand));
            Set("_playbackOnly", true);
            Assert.IsTrue(buttons.All(Hand));
            window.Update(song with { CanSkipPrevious = false });
            Assert.IsFalse(Hand(buttons[0]));
            Assert.IsTrue(Hand(buttons[1]));
            Assert.IsTrue(window.BeginTransportPress(Center(buttons[0])));
            Assert.IsFalse(window.ReleaseTransportPress(Center(buttons[0]), false));
            Assert.AreEqual(3, commands.Count);
        }
        finally
        {
            window?.Close();
            SettingsManager.Current = saved;
        }
    }

    [STATestMethod]
    public void Bug637_FullscreenMoveClampsToOneScreenAndRestoresOnCancellation()
    {
        var area = new Rect(-21000, -21000, 1920, 1080);
        var monitor = new MonitorUtil.MonitorInfo { monitorArea = area, workArea = area, dpiX = 168, dpiY = 168 };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(GameCapsuleWindow);
        foreach (nint foreground in new nint[] { 0, 1 })
        {
            var window = new GameCapsuleWindow(foreground, monitor,
                (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
                { Left = -20000, Top = -20000, Width = 380, Height = 62, Opacity = 0, SizeToContent = SizeToContent.Manual };
            try
            {
                window.Show();
                var hwnd = new WindowInteropHelper(window).Handle;
                void Set(string key, object value) => type.GetField(key, flags)!.SetValue(window, value);
                var start = new System.Drawing.Point(-20500, -20600);
                Set("_handle", hwnd);
                Set("_position", start);
                Set("_origin", start);
                Set("_start", start);
                Set("_playbackOnly", true);
                Set("_fullscreenDragOwner", (nint)1);
                var move = type.GetMethod("MoveFullscreen", flags)!;
                var end = type.GetMethod("EndFullscreenMove", flags)!;
                System.Drawing.Point Position() => (System.Drawing.Point)type.GetField("_position", flags)!.GetValue(window)!;
                void Offset(int x, int y) => move.Invoke(window, [new System.Drawing.Point(start.X + x, start.Y + y)]);
                Offset(6, 6);
                Assert.AreEqual(start, Position());
                Offset(14, 21);
                Assert.AreEqual(new System.Drawing.Point(start.X + 14, start.Y + 21), Position());
                Offset(-2000, -2000);
                Assert.AreEqual(new System.Drawing.Point(-20982, -20982), Position());
                end.Invoke(window, [false]);
                Assert.AreEqual(start, Position());
                Set("_fullscreenDragOwner", (nint)1);
                Offset(19, 33);
                end.Invoke(window, [true]);
                Assert.AreEqual(new System.Drawing.Point(start.X + 19, start.Y + 33), Position());
                Assert.IsFalse(window.IsMouseCaptured);
                Assert.IsNull(type.GetField("_route", flags)!.GetValue(window));
                Assert.IsNull(type.GetField("_fullscreenDragOwner", flags)!.GetValue(window));
                if (foreground == 0)
                {
                    var clock = (System.Windows.Threading.DispatcherTimer)type.GetField("_watch", flags)!.GetValue(window)!;
                    var poll = type.GetMethod("Poll", flags)!;
                    var expected = Position();
                    clock.Start();
                    void StaleFrame() => Assert.IsTrue(NativeMethods.SetWindowPos(hwnd, 0, start.X, start.Y, 0, 0,
                        NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER));
                    var paint = type.GetMethod("CheckDroppedPosition", flags)!;
                    StaleFrame();
                    paint.Invoke(window, [null, EventArgs.Empty]);
                    Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var frame));
                    Assert.AreEqual(expected.X, frame.Left);
                    Assert.AreEqual(expected.Y, frame.Top);
                    // A second old surface can arrive when composition is suspended.
                    StaleFrame();
                    poll.Invoke(window, [null, EventArgs.Empty]);
                    Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var restored));
                    Assert.AreEqual(expected.X, restored.Left);
                    Assert.AreEqual(expected.Y, restored.Top);
                    for (int i = 1; i < 14; i++) poll.Invoke(window, [null, EventArgs.Empty]);
                    Assert.IsFalse(clock.IsEnabled);
                    StaleFrame();
                    paint.Invoke(window, [null, EventArgs.Empty]);
                    Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var idle));
                    Assert.AreEqual(start.X, idle.Left);
                    Assert.AreEqual(start.Y, idle.Top);
                }
            }
            finally { window.Close(); }
        }
    }

    [TestMethod]
    public void Bug578_PreparationUsesOnlyTimeAlreadySpentHolding()
    {
        Assert.AreEqual(350, CapsuleCardGesture.HoldMs);
        Assert.AreEqual(CapsuleCardGesture.HoldMs, CapsuleCardGesture.RemainingHold(0));
        Assert.AreEqual(192, CapsuleCardGesture.RemainingHold(CapsuleCardGesture.PressMs));
        Assert.AreEqual(92, CapsuleCardGesture.RemainingHold(CapsuleCardGesture.PressMs + 100));
        Assert.AreEqual(0, CapsuleCardGesture.RemainingHold(350));
        Assert.AreEqual(0, CapsuleCardGesture.RemainingHold(860));
        var code = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Windows/TaskbarWindow.CardPull.cs"));
        StringAssert.Contains(code, "ScheduleCardPhase(CardPhase.Pressed, CapsuleCardGesture.PressMs)");
        StringAssert.Contains(code, "if (_cardPhase == CardPhase.Held) RequestPullFrames()");
        StringAssert.Contains(code, "press != _cardPressedAt");
    }

    [STATestMethod, DoNotParallelize]
    public void Bug579_OnlyALandedInteractiveCapsuleRoutesTheRealRailAndKeepsTheLyric()
    {
        var before = SettingsManager.Current;
        var monitor = new MonitorUtil.MonitorInfo { workArea = new Rect(0, 0, 1920, 1080), dpiX = 96, dpiY = 96 };
        GameCapsuleWindow? window = null;
        try
        {
            SettingsManager.Current = new AppSettings
            {
                TaskbarExperience = TaskbarExperienceSettings.Default with
                {
                    MediaControlsVisible = false, SpectrumVisible = false,
                    RestProgressVisible = true, CapsuleProgressSeekEnabled = true
                }
            };
            window = new GameCapsuleWindow(0, monitor,
                (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
                { Left = -20000, Top = -20000, Opacity = 0, Width = 380, Height = 64, SizeToContent = SizeToContent.Manual };
            var bar = window.Controls;
            var track = MediaSnapshot.Disconnected with
            {
                Title = "Moonlight", Artist = "Melos", SourceId = "test", IsConnected = true,
                CanSeek = true, Duration = 240, Position = 40, TimelineUpdatedAt = DateTimeOffset.UtcNow
            };
            bar.ApplyFloatingLayout(null);
            bar.ApplyPrimaryLength(380);
            bar.UpdateSongInfo(track);
            window.Show();
            window.UpdateLayout();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(GameCapsuleWindow);
            void Set(string name, bool value) => type.GetField(name, flags)!.SetValue(window, value);
            var rail = bar.TaskbarRestProgressHitRail;
            var grip = rail.TranslatePoint(new Point(rail.ActualWidth / 2, rail.ActualHeight / 2), window);
            var text = bar.SongInfoStackPanel;
            var title = text.TranslatePoint(new Point(text.ActualWidth / 2, text.ActualHeight * .3), window);
            bool Seek(Point point) => (window.InputHitTest(point) as FrameworkElement)?.Cursor == System.Windows.Input.Cursors.Hand;
            Assert.IsTrue(rail.IsVisible && rail.ActualWidth > 0);
            Assert.IsFalse(Seek(grip));
            Set("_landed", true);
            Set("_unlocked", true);
            Assert.IsTrue(Seek(grip));
            Assert.IsFalse(Seek(title));
            foreach (var field in new[] { "_playbackOnly", "_inFlight", "_returning" })
            {
                Set(field, true);
                Assert.IsFalse(Seek(grip), field);
                Set(field, false);
            }
            type.GetMethod("Cue", flags)!.Invoke(window, ["Turntable.Left"]);
            Assert.IsTrue(text.IsVisible);
            Assert.AreEqual(1d, text.GetAnimationBaseValue(UIElement.OpacityProperty));
            bar.UpdateSongInfo(track with { CanSeek = false });
            window.UpdateLayout();
            Assert.IsFalse(Seek(grip));
        }
        finally
        {
            window?.Close();
            SettingsManager.Current = before;
        }
    }

    [STATestMethod]
    public void Bug576_OpeningOrParkingTheRecordPreservesTheChosenOpacity()
    {
        var monitor = new MonitorUtil.MonitorInfo { workArea = new Rect(0, 0, 1920, 1080), dpiX = 96, dpiY = 96 };
        var window = new GameCapsuleWindow(0, monitor,
            (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
            { Left = -20000, Top = -20000, Opacity = 0, Width = 380, Height = 64, SizeToContent = SizeToContent.Manual };
        try
        {
            window.Show();
            window.UpdateLayout();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(GameCapsuleWindow);
            var face = (Border)type.GetField("_back", flags)!.GetValue(window)!;
            var layer = (Canvas?)type.GetField("_carryLayer", flags)!.GetValue(window);
            foreach (double opacity in new[] { .68, .4, 1 })
            {
                face.Opacity = opacity;
                type.GetMethod("BeginCarry", flags)!.Invoke(window, [.5, 320d]);
                type.GetMethod("PaintCarry", flags)!.Invoke(window, [1d]);
                if (layer != null)
                {
                    Assert.AreEqual(opacity, layer.Opacity, .001);
                    Assert.AreEqual(0d, face.Opacity, .001);
                    // BUG-636: the native window can still be showing this folded
                    // frame after the handoff. Its hit area must include the buttons.
                    var footprint = (Border)layer.Children[0];
                    Assert.IsFalse(footprint.IsHitTestVisible);
                    Assert.AreEqual(face.ActualWidth, footprint.Width, .001);
                    Assert.AreEqual(face.ActualHeight, footprint.Height, .001);
                    Assert.AreEqual(face.Margin.Top, Canvas.GetTop(footprint), .001);
                    Assert.AreEqual(face.ActualHeight / 2, footprint.CornerRadius.TopLeft, .001);
                    var fill = (System.Windows.Media.SolidColorBrush)footprint.Background;
                    Assert.IsTrue(fill.IsFrozen && fill.Color.A * layer.Opacity >= 1 && fill.Color.A <= 3);
                }
                type.GetMethod("EndCarry", flags)!.Invoke(window, null);
                Assert.AreEqual(opacity, face.Opacity, .001);
                Assert.AreEqual(0, layer?.Children.Count ?? 0);
            }
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void Bug575_MovingTheTransparentCapsuleReportsItsPositionWithoutRequestingALayout()
    {
        var monitor = new MonitorUtil.MonitorInfo { workArea = new Rect(0, 0, 1920, 1080), dpiX = 96, dpiY = 96 };
        var window = new GameCapsuleWindow(0, monitor,
            (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
            { Left = -20000, Top = -20000, Opacity = 0, Width = 380, Height = 64, SizeToContent = SizeToContent.Manual };
        try
        {
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            var source = HwndSource.FromHwnd(hwnd)!;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GameCapsuleWindow).GetField("_handle", flags)!.SetValue(window, hwnd);
            var move = typeof(GameCapsuleWindow).GetMethod("MoveTo", flags)!;
            Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var start));
            int changing = 0, changed = 0;
            nint Observe(nint h, int msg, nint w, nint l, ref bool handled)
            {
                if (msg == NativeMethods.WM_WINDOWPOSCHANGING) changing++;
                if (msg == 0x0047) changed++; // WM_WINDOWPOSCHANGED
                return 0;
            }
            source.AddHook(Observe);
            try
            {
                var target = new System.Drawing.Point(start.Left + 51, start.Top + 24);
                move.Invoke(window, [target]);
                Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var end));
                Assert.AreEqual(target.X, end.Left);
                Assert.AreEqual(target.Y, end.Top);
                Assert.AreEqual(start.Right - start.Left, end.Right - end.Left);
                Assert.AreEqual(start.Bottom - start.Top, end.Bottom - end.Top);
                Assert.AreEqual(0, changing);
                Assert.IsTrue(changed > 0);

                // Reproduce a late native move while the cached position still matches the grip.
                Assert.IsTrue(NativeMethods.SetWindowPos(hwnd, 0, start.Left, start.Top, 0, 0,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER));
                typeof(GameCapsuleWindow).GetField("_goal", flags)!.SetValue(window, target);
                typeof(GameCapsuleWindow).GetField("_animating", flags)!.SetValue(window, true);
                typeof(GameCapsuleWindow).GetMethod("MotionFrame", flags)!.Invoke(window, [null, EventArgs.Empty]);
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var settled));
                Assert.AreEqual(target.X, settled.Left);
                Assert.AreEqual(target.Y, settled.Top);
            }
            finally { source.RemoveHook(Observe); }
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void Bug587_DeferBothSynchronousAndQueuedDpiChangesOnlyDuringManualCarry()
    {
        var monitor = new MonitorUtil.MonitorInfo { workArea = new Rect(0, 0, 1920, 1080), dpiX = 168, dpiY = 168 };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(GameCapsuleWindow);
        foreach (nint foreground in new nint[] { 0, 1 })
        {
            var window = new GameCapsuleWindow(foreground, monitor,
                (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)));
            try
            {
                var proc = type.GetMethod("CapsuleWindowProc", flags)!.CreateDelegate<HwndSourceHook>(window);
                var grip = type.GetField("_dragGrip", flags)!;
                var moving = type.GetField("_positioning", flags)!;
                var hwnd = new WindowInteropHelper(window).EnsureHandle();
                type.GetField("_handle", flags)!.SetValue(window, hwnd);
                bool Intercept(nint target, int message = NativeMethods.WM_DPICHANGED)
                {
                    bool handled = false;
                    proc(target, message, (nint)0x00600060, 0, ref handled);
                    return handled;
                }
                Assert.IsFalse(Intercept(hwnd));
                grip.SetValue(window, (new System.Drawing.Point(-8, 1040), 200d, 30d));
                moving.SetValue(window, true);
                Assert.AreEqual(foreground == 0, Intercept(hwnd));
                moving.SetValue(window, false); // GetMessage can deliver another resize between samples.
                Assert.AreEqual(foreground == 0, Intercept(hwnd));
                Assert.IsFalse(Intercept(0));
                Assert.IsFalse(Intercept(hwnd, 0x0047));
                grip.SetValue(window, null);
                Assert.IsFalse(Intercept(hwnd));
                foreach (var phase in new[] { "_animating", "_returning", "_inFlight" })
                {
                    type.GetField(phase, flags)!.SetValue(window, true);
                    Assert.AreEqual(foreground == 0, Intercept(hwnd));
                    type.GetField(phase, flags)!.SetValue(window, false);
                }
            }
            finally { window.Close(); }
        }
    }

    [STATestMethod]
    public void Bug582_NativeMoveDoesNotReenterAndOnlyTheNewestGripIsApplied()
    {
        var monitor = new MonitorUtil.MonitorInfo { workArea = new Rect(0, 0, 1920, 1080), dpiX = 96, dpiY = 96 };
        var window = new GameCapsuleWindow(0, monitor,
            (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
            { Left = -20000, Top = -20000, Opacity = 0, Width = 380, Height = 64, SizeToContent = SizeToContent.Manual };
        try
        {
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            var source = HwndSource.FromHwnd(hwnd)!;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(GameCapsuleWindow);
            type.GetField("_handle", flags)!.SetValue(window, hwnd);
            var goal = type.GetField("_goal", flags)!;
            var move = type.GetMethod("MoveTo", flags)!;
            Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var start));
            var latest = new System.Drawing.Point(start.Left + 80, start.Top + 30);
            int depth = 0, maxDepth = 0, reports = 0;
            nint Observe(nint h, int msg, nint w, nint l, ref bool handled)
            {
                if (msg != 0x0047) return 0; // WM_WINDOWPOSCHANGED
                maxDepth = Math.Max(maxDepth, ++depth);
                if (++reports == 1)
                {
                    move.Invoke(window, [new System.Drawing.Point(start.Left + 40, start.Top)]);
                    goal.SetValue(window, latest);
                    move.Invoke(window, [latest]);
                }
                depth--;
                return 0;
            }
            source.AddHook(Observe);
            try
            {
                move.Invoke(window, [new System.Drawing.Point(start.Left + 20, start.Top)]);
                window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
                Assert.AreEqual(1, maxDepth);
                Assert.AreEqual(2, reports);
                Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var end));
                Assert.AreEqual(latest.X, end.Left);
                Assert.AreEqual(latest.Y, end.Top);
            }
            finally { source.RemoveHook(Observe); }
        }
        finally { window.Close(); }
    }

    [TestMethod]
    public void Bug544_FoldStaysInsideThePressedCapsuleAndStartsAtTheArtwork()
    {
        foreach (double width in new[] { 78, 158.5, 320, 680 })
        {
            double scale = CapsuleCardGesture.PressScale(width);
            Assert.IsTrue(scale >= .96 && scale < 1 && width * (1 - scale) <= 10.001);
            var box = new Rect(18.7, 5, width * scale, 36 * scale);
            foreach (double hand in new[] { box.Left - 1, box.Left + 15, box.Left + width * .65, box.Right + 2 })
            {
                var target = CapsuleCardGesture.FoldTarget(box, 29.5, hand);
                Assert.IsTrue(target.Left >= box.Left && target.Left + target.Width <= box.Right + .001);
                Assert.AreEqual(43.5, target.Width, .001);
            }
        }
        double lead = CapsuleCardGesture.PressMs;
        Assert.AreEqual(360.0 / CapsuleCardGesture.SpinPeriodMs, 2 * CapsuleCardGesture.PressDegrees(0) / lead, .00001);
        string file = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "AFMediaBar",
            "Views", "Windows", "TaskbarWindow.CardPull.cs");
        string code = File.ReadAllText(file);
        StringAssert.Contains(code, "MediaControl.RenderTransform = press;");
        StringAssert.Contains(code, "_pullAnchor = Math.Clamp(press.X/");
        StringAssert.Contains(code, "_pulling.Follow(point,_pullAnchor");
        StringAssert.Contains(code, "MediaControl.ClearValue(OpacityProperty)");
        Assert.IsFalse(code.Contains("cover.Opacity = 0;"));
        Assert.IsFalse(code.Contains("DesktopMusicCardWindow"));
    }

    [TestMethod]
    public void Bug548_FoldAnticipatesCaptureWithoutReachingRestEarly()
    {
        Assert.IsTrue(CapsuleCardGesture.PressMs > 100 && CapsuleCardGesture.PressMs < CapsuleCardGesture.HoldMs);
        var atCapture = (double)(CapsuleCardGesture.HoldMs - CapsuleCardGesture.PressMs) / CapsuleCardGesture.FoldMs;
        Assert.IsTrue(CapsuleCardGesture.DiscTravel(atCapture) is > .85 and < 1);
        Assert.AreEqual(0d, CapsuleCardGesture.DiscTravel(0));
        Assert.AreEqual(1d, CapsuleCardGesture.DiscTravel(1));
        // A short click and the end of a drag both reach the return path.
        var file = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src",
            "AFMediaBar", "Views", "Windows", "TaskbarWindow.CardPull.cs");
        string code = File.ReadAllText(file);
        StringAssert.Contains(code, "if (_cardPhase == CardPhase.Pressed) ReleasePressure();");
    }

    [TestMethod]
    public void Bug548_SpinJoinsBothClocksAtTheirLiveSpeed()
    {
        const int duration = 206;
        const double dt = .00001;
        foreach (double speed in new[] { 0d, 45d, 120d, 200d, 230d })
        {
            double held = speed + 2000 * CapsuleCardGesture.PressDegrees(speed) / CapsuleCardGesture.PressMs;
            double Coast(double t) => CapsuleCardGesture.CoastDegrees(speed, duration, t);
            Assert.AreEqual(CapsuleCardGesture.HeldSpeed, held, .0001);
            Assert.AreEqual(held, Coast(dt) * 1000 / (duration * dt), .002);
            Assert.AreEqual(speed, (Coast(1) - Coast(1 - dt)) * 1000 / (duration * dt), .002);
        }
    }

    [TestMethod]
    public void Bug507_NormalClickAndPositionDragKeepTheirOwnThresholds()
    {
        Assert.AreEqual(350, CapsuleCardGesture.HoldMs);
        Assert.IsTrue(CapsuleCardGesture.HoverMs < CapsuleCardGesture.HoldMs);
        Assert.IsTrue(CapsuleCardGesture.WithinSlop(new(-500, 200), new(-494, 204), 1.75));
        Assert.IsFalse(CapsuleCardGesture.WithinSlop(new(-500, 200), new(-493, 204), 1.75));
        Assert.IsFalse(CapsuleCardGesture.WithinSlop(new(12, 34), new(12, 30), 1));
        Assert.IsFalse(CapsuleCardGesture.CanDrop(0, false, true));
        Assert.IsFalse(CapsuleCardGesture.CanDrop(15, false, false));
        Assert.IsTrue(CapsuleCardGesture.CanDrop(16, false, false));
        Assert.IsFalse(CapsuleCardGesture.CanDrop(50, true, true));
        Assert.IsTrue(CapsuleCardGesture.CanDrop(-200, true, false));
    }

    [TestMethod]
    [DataRow(TaskbarEdge.Bottom, 40, 72)]
    [DataRow(TaskbarEdge.Top, 40, 188)]
    [DataRow(TaskbarEdge.Left, 228, 120)]
    [DataRow(TaskbarEdge.Right, -28, 120)]
    public void PullFromEveryTaskbarEdgeUsesPhysicalPixels(TaskbarEdge edge, int x, int y)
    {
        var distance = CapsuleCardGesture.InwardDistance(new PixelRect(0, 100, 200, 60), edge, new(x,y), 1.75);
        Assert.AreEqual(16, distance, .001);
    }

    [TestMethod]
    public void RevealGrowsMonotonicallyWithoutOvershoot()
    {
        double last = 0;
        for (var i = -30; i <= 300; i++)
        {
            var scale = CapsuleCardGesture.Reveal(i);
            Assert.IsTrue(scale >= last && scale is >= .63 and <= .961);
            if (i > -30) Assert.IsTrue(scale - last < .01);
            last = scale;
        }
        Assert.AreEqual(.96, last, .00001);
    }

    [TestMethod]
    public void DropAndRestoreUseDestinationDpiAndWorkAreaEvenOnNegativeDisplays()
    {
        var left = new DesktopCardWorkArea(new PixelRect(-2560,-640,2560,1356),168,168);
        var main = new DesktopCardWorkArea(new PixelRect(0,0,1920,1040),96,96);
        var size = new Size(572,208);
        var result = CapsuleCardGesture.Place(new(-1,714), left,size);
        Assert.AreEqual(-1001, result.X);
        Assert.AreEqual(352,result.Y);
        var saved = DesktopCardPlacementPolicy.Capture(result,120);
        Assert.AreEqual(result, DesktopCardPlacementPolicy.Restore(saved.Left,saved.Top,120,[main,left]));
        Assert.AreEqual(main.Bounds.Location, CapsuleCardGesture.Place(new(1,1),main,size));
        Assert.AreEqual(left.Bounds.Location, CapsuleCardGesture.Place(new(-2550,-638),left,size));
    }
}
