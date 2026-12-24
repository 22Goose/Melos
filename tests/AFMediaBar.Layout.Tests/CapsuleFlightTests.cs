using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Layout;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Classes.Utils;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Pixel = System.Drawing.Point;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class CapsuleFlightTests
{
    [TestMethod]
    public void Bug575_GripCatchesUpBeforeTheAlbumFinishesFolding()
    {
        Assert.AreEqual(0d, CapsuleFlight.Pickup(0));
        Assert.AreEqual(.875, CapsuleFlight.Pickup(36), .001);
        Assert.AreEqual(1d, CapsuleFlight.Pickup(72));
        Assert.IsTrue(CapsuleLift.Gather(72) < 1);
        Assert.IsTrue(CapsuleFlight.Dock(72) < 1);
    }

    [TestMethod]
    public void FloatingOpacityPersistsAndOldOrInvalidSettingsStayVisible()
    {
        var settings = TaskbarExperienceSettings.Default;
        Assert.AreEqual(100, settings.FloatingCapsuleOpacityPercent);
        Assert.AreEqual(100, (settings with { FloatingCapsuleOpacityPercent = 0 }).Normalize().FloatingCapsuleOpacityPercent);
        Assert.AreEqual(40, (settings with { FloatingCapsuleOpacityPercent = 1 }).Normalize().FloatingCapsuleOpacityPercent);
        Assert.AreEqual(100, (settings with { FloatingCapsuleOpacityPercent = 120 }).Normalize().FloatingCapsuleOpacityPercent);
        var json = System.Text.Json.JsonSerializer.Serialize(settings with { FloatingCapsuleOpacityPercent = 72 });
        Assert.AreEqual(72, System.Text.Json.JsonSerializer.Deserialize<TaskbarExperienceSettings>(json)
            .Normalize().FloatingCapsuleOpacityPercent);
    }

    [TestMethod]
    public void DoubleClickDocksOnlyOnTheDetachedCapsuleBody()
    {
        Assert.IsTrue(GameCapsuleGesture.ShouldDock(2, 0, false));
        Assert.IsFalse(GameCapsuleGesture.ShouldDock(1, 0, false));
        Assert.IsFalse(GameCapsuleGesture.ShouldDock(2, 0, true));
        Assert.IsFalse(GameCapsuleGesture.ShouldDock(2, -1, false));
        Assert.IsFalse(GameCapsuleGesture.ShouldDock(2, 1, false));
    }

    [TestMethod]
    public void Bug557_DetachedSizeSurvivesSettingsAndFitsEvenOnASmallSecondaryScreen()
    {
        var defaults = TaskbarExperienceSettings.Default;
        var old = (defaults with { FloatingCapsuleWidth = 0, FixedLengthDip = 162 }).Normalize();
        Assert.AreEqual(384, old.FloatingCapsuleWidth);
        Assert.AreEqual(280, (defaults with { FloatingCapsuleWidth = 80 }).Normalize().FloatingCapsuleWidth);
        Assert.AreEqual(640, (defaults with { FloatingCapsuleWidth = 1000 }).Normalize().FloatingCapsuleWidth);
        var saved = defaults with { FloatingCapsuleWidth = 480 };
        var restored = System.Text.Json.JsonSerializer.Deserialize<TaskbarExperienceSettings>(
            System.Text.Json.JsonSerializer.Serialize(saved)).Normalize();
        Assert.AreEqual(480, restored.FloatingCapsuleWidth);
        Assert.AreEqual(236, GameCapsuleGesture.FitWidth(restored.FloatingCapsuleWidth, new(-512,0,512,720), 2));
        Assert.AreEqual(480, GameCapsuleGesture.FitWidth(restored.FloatingCapsuleWidth, new(0,0,1920,1080), 1.75));
    }

    [TestMethod]
    [TestCategory("BUG-662")]
    public void Bug662_MaximumWidthFitsTheSyntheticDestinationBeforeNativeLimits()
    {
        var target = new Rect(0, 0, 1920, 1080);
        const double dpi = 1.75;
        var width = (int)Math.Ceiling(GameCapsuleGesture.FitWidth(640, target, dpi) * dpi);
        Assert.AreEqual(1120, width);
        var origin = GameCapsuleGesture.Constrain(new Pixel(1830 - 455, 465), target, width, 70, dpi);
        Assert.AreEqual((782, 1902), (origin.X, origin.X + width));
    }

    [STATestMethod, DoNotParallelize]
    [TestCategory("BUG-662")]
    public void Bug629_CrossScreenDropFitsTheRestoredWidthAndKeepsTheGrip()
    {
        // Translate both synthetic displays offscreen. The window stays passive and transparent.
        const int x = -20000, y = -20000;
        var narrow = new MonitorUtil.MonitorInfo { workArea = new Rect(x - 1080, y, 1080, 1920), dpiX = 192, dpiY = 192 };
        var wide = new MonitorUtil.MonitorInfo { workArea = new Rect(x, y, 1920, 1080), dpiX = 96, dpiY = 96 };
        var before = SettingsManager.Current;
        GameCapsuleWindow? window = null;
        try
        {
            SettingsManager.Current = new AppSettings
            {
                TaskbarExperience = TaskbarExperienceSettings.Default with { FloatingCapsuleWidth = 640 }
            };
            window = new GameCapsuleWindow(0, narrow,
                (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService)))
                { Left = x, Top = y, Topmost = false, Opacity = 0 };
            window.Present(MediaSnapshot.Disconnected with
            {
                IsConnected = true, SourceId = "test", Title = "海边的月亮", Artist = "Melos"
            }, 640);
            var hwnd = new WindowInteropHelper(window).Handle;
            Assert.AreEqual(520, window.ActualWidth, 1);

            void Drop(MonitorUtil.MonitorInfo target, int cursor, int grip, int left, int right)
            {
                window.ApplyDesktopDrop((new Pixel(x + cursor, y + 500), grip, 20), target);
                Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var first));
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Assert.IsTrue(NativeMethods.GetWindowRect(hwnd, out var settled));
                Assert.AreEqual((left, right), (settled.Left - x, settled.Right - x));
                Assert.AreEqual(500 - 20 * (int)target.dpiY / 96, settled.Top - y);
                Assert.AreEqual((first.Left, first.Top), (settled.Left, settled.Top));
            }

            Drop(wide, 1830, 260, 1270, 1910);
            Drop(narrow, -540, 320, -1060, -20);
            Drop(wide, 900, 260, 640, 1280);
            Drop(narrow, -540, 320, -1060, -20);
            wide.dpiX = wide.dpiY = 168;
            // The real HWND is still subject to the host desktop's tracking limit even
            // when WM_DPICHANGED is sent for our synthetic 1920 px destination.
            const int smCxVirtualScreen = 78;
            if (NativeMethods.GetSystemMetrics(smCxVirtualScreen) >= 1120)
            {
                Drop(wide, 1830, 260, 782, 1902);
                Drop(narrow, -540, 320, -1060, -20);
            }

            // Reproduce the 1044 px host limit independently of the real screen.
            window.MaxWidth = 1044 / 1.75;
            Drop(wide, 1830, 260, 858, 1902);
        }
        finally
        {
            window?.Close();
            SettingsManager.Current = before;
        }
    }

    [TestMethod]
    public void Bug557_EachResizeKeepsTheOppositeEndAndCenterlineUnlessAtTheWorkAreaEdge()
    {
        var bounds = new Rect(-1920, -160, 1920, 1040);
        var start = new Pixel(-1400, 100);
        Pixel Resize(int edge, double w) => GameCapsuleGesture.ResizeOrigin(start,
            new(384, 68), new(w, 84), edge, bounds, 1.5);
        Assert.AreEqual(new Pixel(-1544, 88), Resize(-1, 480));
        Assert.AreEqual(new Pixel(-1400, 88), Resize(1, 480));
        Assert.AreEqual(new Pixel(-1244, 88), Resize(-1, 280));
        Assert.AreEqual(new Pixel(-975, 88), GameCapsuleGesture.ResizeOrigin(new(-800,100),
            new(384,68), new(640,84), 1, bounds, 1.5));
    }

    [TestMethod]
    public void FirstBeatMovesOneRoundAlbumToTheGripBeforeOpening()
    {
        foreach (double width in new[] { 48d, 160, 320, 560 })
        foreach (double grip in new[] { 0d, width / 2, width })
        {
            var source = new Rect(.7, 12, width, 40);
            var album = new Point(21, 32);
            double previous = source.Width;
            for (int i = 0; i <= CapsuleLift.HoldUntilMs; i++)
            {
                var frame = CapsuleLift.Frame(source, album, 16, grip, CapsuleLift.Gather(i));
                Assert.IsTrue(frame.Shell.Width <= previous + .0001);
                Assert.IsTrue(frame.Shell.Top >= 0 && frame.Shell.Bottom <= 64);
                Assert.IsTrue(frame.Album.X - frame.Radius >= frame.Shell.Left - .01);
                Assert.IsTrue(frame.Album.X + frame.Radius <= frame.Shell.Right + .01);
                if (frame.Shell.Width < source.Width - .01) Assert.AreEqual(0d, frame.Content);
                previous = frame.Shell.Width;
            }
            var card = CapsuleLift.Frame(source, album, 16, grip, 1);
            Assert.AreEqual(card.Shell.Left + card.Shell.Width / 2, card.Album.X, .001);
            Assert.AreEqual(card.Shell.Top + card.Shell.Height / 2, card.Album.Y, .001);
            Assert.IsTrue(card.Shell.Width <= card.Shell.Height * 1.11);
            var first = CapsuleFlight.Frame(card.Shell, new Rect(0, 0, 1920, 1080), 0, card.Corner);
            Assert.AreEqual(card.Corner, first.CornerRadius);
        }
        Assert.AreEqual(0d, CapsuleLift.AdvanceOpen(0, 36, false, 200));
        Assert.IsTrue(CapsuleLift.AdvanceOpen(0, 36, true, 16) > 0);
        double opening = CapsuleLift.AdvanceOpen(0, 90, false, 16);
        Assert.IsTrue(opening is > 0 and < 1);
        for (int i = 0; i < 16; i++) opening = CapsuleLift.AdvanceOpen(opening, 52, false, 16);
        Assert.AreEqual(1d, opening);
    }

    [TestMethod]
    public void PressCatchesUpAndReturnComesToRestWithoutOvershoot()
    {
        Assert.AreEqual(0d,CapsuleFlight.Pickup(-10));
        Assert.AreEqual(0d,CapsuleFlight.Dock(0));
        Assert.AreEqual(1d,CapsuleFlight.Pickup(132));
        Assert.AreEqual(1d,CapsuleFlight.Dock(218));
        Assert.IsTrue(CapsuleFlight.Pickup(66) > .85);
        for (int t=1;t<=240;t++)
        {
            Assert.IsTrue(CapsuleFlight.Pickup(t)>=CapsuleFlight.Pickup(t-1));
            Assert.IsTrue(CapsuleFlight.Dock(t)>=CapsuleFlight.Dock(t-1));
        }
    }

    [TestMethod]
    public void TopOpensFromTheActualGripAndStaysPlantedOnAPortraitMonitor()
    {
        Rect start = new(-648,-115,560,64);
        Rect display = new(-1440,-132,1440,2560);
        Assert.IsTrue(CapsuleFlight.FromTop(start,display));
        var first = CapsuleFlight.Frame(start,display,0);
        Assert.AreEqual(start,new Rect(first.Left,first.Top,first.Width,first.Height));
        var early = CapsuleFlight.Frame(start,display,.15);
        Assert.AreEqual(start.Height,early.Height);
        Assert.IsTrue(early.Width>start.Width && early.Top<start.Top);
        var last = first;
        for(int i=1;i<=144;i++)
        {
            var p = CapsuleFlight.Frame(start,display,i/144d);
            Assert.IsTrue(p.Width>=last.Width && p.Height>=last.Height);
            Assert.IsTrue(p.Top<=last.Top && p.Top>=display.Top && p.Left>=display.Left);
            Assert.IsTrue(p.Left+p.Width<=display.Right+.001 && p.Top+p.Height<=display.Bottom+.001);
            Assert.AreEqual(0d,p.TiltDegrees);
            Assert.AreEqual(1,p.CardImageOpacity+p.AmbientFieldOpacity,.0001);
            last = p;
        }
        Assert.AreEqual(display,new Rect(last.Left,last.Top,last.Width,last.Height));
        Assert.AreEqual(0d,last.CornerRadius);
        Assert.AreEqual(0d,last.CardImageOpacity);
    }

    [TestMethod]
    public void SideThrowsBankInOppositeDirectionsBeforeUnfolding()
    {
        Rect start = new(-280,530,560,64);
        Rect left = new(-4480,-108,2560,1440), right = new(1920,-108,2560,1440);
        for(int i=0;i<=120;i++)
        {
            double t = i/120d;
            var a=CapsuleFlight.Frame(start,left,t);
            var b=CapsuleFlight.Frame(start,right,t);
            Assert.AreEqual(a.Left+a.Width,-b.Left,.001);
            Assert.AreEqual(a.Top,b.Top,.001);
            Assert.AreEqual(a.TiltDegrees,-b.TiltDegrees,.001);
            Assert.IsTrue(a.CornerRadius>=0 && a.CornerRadius<=Math.Min(a.Width,a.Height)*.5);
            if(t<.34)
            {
                Assert.AreEqual(start.Width,a.Width);
                Assert.AreEqual(start.Height,a.Height);
                Assert.AreEqual(1d,a.CardImageOpacity);
            }
        }
        var mid = CapsuleFlight.Frame(start,right,.28);
        Assert.IsTrue(mid.TiltDegrees < -1 && mid.Left>start.Right);
        var end = CapsuleFlight.Frame(start,left,1);
        Assert.AreEqual(left,new Rect(end.Left,end.Top,end.Width,end.Height));
        Assert.AreEqual(0d,end.TiltDegrees);
    }

    [TestMethod]
    public void CaptionIsNeverTypesetTwiceOnTheSameFrame()
    {
        Assert.AreEqual((1d,0d),CapsuleFlight.TypeHandoff(0));
        Assert.AreEqual((0d,1d),CapsuleFlight.TypeHandoff(1));
        for(int i=0;i<=240;i++)
        {
            var (snapshot,line)=CapsuleFlight.TypeHandoff(i/240d);
            Assert.IsTrue(snapshot==0 || line==0);
        }
    }

    [TestMethod]
    public void APhysicalSeamDoesNotTeleportTheGripButGapsStillConstrainIt()
    {
        Rect left=new(-2560,-200,2560,1440), right=new(0,0,3840,2160);
        MonitorUtil.MonitorInfo[] screens=[new(){monitorArea=left},new(){monitorArea=right}];
        Pixel Held(int x,Rect display) => GameCapsuleGesture.Constrain(new(x-180,610),
            GameCapsuleGesture.DragBounds(display,screens,610,64),560,64,1.75);
        Assert.AreEqual(1,Held(0,right).X-Held(-1,left).X);
        Assert.AreEqual(right,GameCapsuleGesture.DragBounds(right,screens,1200,64));
        screens[0].monitorArea=new(-2600,-200,2560,1440);
        Assert.AreEqual(right,GameCapsuleGesture.DragBounds(right,screens,600,64));
    }
}
