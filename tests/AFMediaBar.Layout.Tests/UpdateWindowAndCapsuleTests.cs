using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 更新窗口背景修复、最小化至任务栏胶囊动画及交互策略的回归测试（BUG-099）。
/// Regression tests for the redesigned update window, minimize-to-capsule policy, and invariants (BUG-099).
/// </summary>
[TestClass]
public sealed class UpdateWindowAndCapsuleTests
{
    private static UpdateState MakeState(
        UpdatePhase phase,
        string version = "1.4.3",
        double progress = 0,
        bool mandatory = false,
        string? blockedReason = null,
        string? failureReason = null,
        long? packageSize = 72L * 1024 * 1024)
    {
        var manifest = new UpdateManifest(
            Version: version,
            ReleaseDate: new DateOnly(2026, 12, 12),
            Title: $"Melos V{version}",
            Changelog: ["A", "B", "C", "D", "E", "F"],
            ReleaseNotesUrl: "https://github.com/Yourkaikai/Melos/releases/tag/V1.4.3",
            ReleasePageUrl: "https://github.com/Yourkaikai/Melos/releases/latest",
            MinimumSupportedVersion: null,
            Mandatory: mandatory,
            Packages: [new UpdatePackageAsset("https://example.com/Melos.exe", packageSize, new string('a', 64))],
            Accelerators: null,
            PortableDownloadUrl: null);
        return new UpdateState(phase, "1.4.2", manifest, progress, failureReason, null, mandatory, false, blockedReason);
    }

    [TestMethod]
    public void CloseButtonAndEscapeDuringActiveProgressMinimizeToCapsuleInsteadOfCanceling()
    {
        Assert.AreEqual(
            UpdateWindowDismissAction.MinimizeToCapsule,
            UpdateCardWindowPolicy.ResolveCloseButtonAction(UpdatePhase.Downloading, isPreviewMode: false, isPreviewActiveProgress: false));
        Assert.AreEqual(
            UpdateWindowDismissAction.MinimizeToCapsule,
            UpdateCardWindowPolicy.ResolveCloseButtonAction(UpdatePhase.Verifying, isPreviewMode: false, isPreviewActiveProgress: false));
        Assert.AreEqual(
            UpdateWindowDismissAction.MinimizeToCapsule,
            UpdateCardWindowPolicy.ResolveCloseButtonAction(UpdatePhase.Available, isPreviewMode: true, isPreviewActiveProgress: true));
        Assert.AreEqual(
            UpdateWindowDismissAction.Close,
            UpdateCardWindowPolicy.ResolveCloseButtonAction(UpdatePhase.Available, isPreviewMode: false, isPreviewActiveProgress: false));
        Assert.AreEqual(
            UpdateWindowDismissAction.Close,
            UpdateCardWindowPolicy.ResolveCloseButtonAction(UpdatePhase.Ready, isPreviewMode: false, isPreviewActiveProgress: false));

        Assert.AreEqual(
            UpdateWindowDismissAction.MinimizeToCapsule,
            UpdateCardWindowPolicy.ResolveEscapeKeyAction(UpdatePhase.Downloading, isMandatory: false, isPreviewMode: false, isPreviewActiveProgress: false));
        Assert.AreEqual(
            UpdateWindowDismissAction.MinimizeToCapsule,
            UpdateCardWindowPolicy.ResolveEscapeKeyAction(UpdatePhase.Verifying, isMandatory: false, isPreviewMode: false, isPreviewActiveProgress: false));
        Assert.AreEqual(
            UpdateWindowDismissAction.Close,
            UpdateCardWindowPolicy.ResolveEscapeKeyAction(UpdatePhase.Available, isMandatory: false, isPreviewMode: false, isPreviewActiveProgress: false),
            "Esc and Close share the same non-snoozing dismiss semantics; only the explicit snooze button writes a 24h snooze.");
    }

    [TestMethod]
    public void ReadyStateNeverAutoInstallsAndPassiveAutoPopupNeverStealsFocus()
    {
        Assert.IsFalse(UpdateCardWindowPolicy.ShouldAutoInstallOnReady(isPreviewMode: false));
        Assert.IsFalse(UpdateCardWindowPolicy.ShouldAutoInstallOnReady(isPreviewMode: true));
        Assert.IsFalse(UpdateCardWindowPolicy.ShouldActivateOnPresent(userInitiated: false));
        Assert.IsTrue(UpdateCardWindowPolicy.ShouldActivateOnPresent(userInitiated: true));
    }

    [TestMethod]
    public void FailureHeadlinesAndChangelogTruncationCountAreSpecific()
    {
        var portableBlocked = MakeState(UpdatePhase.Ready, blockedReason: UpdateInstallPlanPolicy.PortableBlockedReason);
        var instanceBlocked = MakeState(UpdatePhase.Ready, blockedReason: UpdateInstallPlanPolicy.OtherInstancesBlockedReason);
        var downloadFailed = MakeState(UpdatePhase.Failed, failureReason: "下载失败");

        Assert.AreNotEqual("软件更新", UpdateCardWindowPolicy.ResolveFailureHeadline(portableBlocked));
        Assert.AreNotEqual("软件更新", UpdateCardWindowPolicy.ResolveFailureHeadline(instanceBlocked));
        Assert.AreNotEqual("软件更新", UpdateCardWindowPolicy.ResolveFailureHeadline(downloadFailed));
        Assert.AreNotEqual(
            UpdateCardWindowPolicy.ResolveFailureHeadline(portableBlocked),
            UpdateCardWindowPolicy.ResolveFailureHeadline(downloadFailed));

        Assert.AreEqual(0, UpdateCardWindowPolicy.ResolveChangelogMoreCount(4, 4));
        Assert.AreEqual(2, UpdateCardWindowPolicy.ResolveChangelogMoreCount(6, 4));
        Assert.AreEqual(0, UpdateCardWindowPolicy.ResolveChangelogMoreCount(0, 4));
    }

    [TestMethod]
    public void CapsuleUpdateVisualPolicy_AdaptsWidthAndDisablesIdleAnimation()
    {
        var downloading = new CapsuleUpdateBannerState(
            IsActive: true,
            Phase: UpdatePhase.Downloading,
            VersionText: "V1.4.3",
            ProgressPercent: 79.4,
            IsPreview: false,
            IsInstallBlocked: false,
            FailureReason: null,
            ChannelText: "GitHub 直连",
            TotalBytes: 72L * 1024 * 1024);

        var ready = downloading with { Phase = UpdatePhase.Ready, ProgressPercent = 100 };
        var available = downloading with { Phase = UpdatePhase.Available, ProgressPercent = 0 };
        var failed = downloading with { Phase = UpdatePhase.Failed, ProgressPercent = 0, FailureReason = "网络超时" };

        Assert.IsTrue(CapsuleUpdateVisualPolicy.ShouldAnimateSheen(downloading, reducedMotion: false, hostSuspended: false));
        Assert.IsFalse(CapsuleUpdateVisualPolicy.ShouldAnimateSheen(downloading, reducedMotion: true, hostSuspended: false));
        Assert.IsFalse(CapsuleUpdateVisualPolicy.ShouldAnimateSheen(downloading, reducedMotion: false, hostSuspended: true));
        Assert.IsFalse(CapsuleUpdateVisualPolicy.ShouldAnimateSheen(ready, reducedMotion: false, hostSuspended: false),
            "Ready state must settle to 0 Hz static after its one-shot completion pulse.");
        Assert.IsFalse(CapsuleUpdateVisualPolicy.ShouldAnimateSheen(available, reducedMotion: false, hostSuspended: false));
        Assert.IsFalse(CapsuleUpdateVisualPolicy.ShouldAnimateSheen(failed, reducedMotion: false, hostSuspended: false));

        Assert.AreEqual("79%", CapsuleUpdateVisualPolicy.ResolveTrailingReadout(downloading));
        Assert.AreEqual(string.Empty, CapsuleUpdateVisualPolicy.ResolveTrailingReadout(ready));

        var wideReady = CapsuleUpdateVisualPolicy.ResolvePrimaryLabel(ready, availableWidthDip: 260, isVertical: false);
        var narrowReady = CapsuleUpdateVisualPolicy.ResolvePrimaryLabel(ready, availableWidthDip: 175, isVertical: false);
        Assert.IsTrue(wideReady.Length > narrowReady.Length, "Narrow capsules must use a compact label to avoid awkward truncation.");

        var telemetryWithSize = CapsuleUpdateVisualPolicy.FormatTransferTelemetry(50.0, 100L * 1024 * 1024);
        StringAssert.Contains(telemetryWithSize, "50.0 MB");
        StringAssert.Contains(telemetryWithSize, "100.0 MB");
        Assert.AreEqual(1.0, CapsuleUpdateVisualPolicy.ResolveProgressFraction(ready), 0.0001);
        Assert.AreEqual(0.794, CapsuleUpdateVisualPolicy.ResolveProgressFraction(downloading), 0.0001);
    }

    [TestMethod]
    public void TrayHeaderRemainsClickableDuringDownloadAndVerifying()
    {
        var downloading = MakeState(UpdatePhase.Downloading, progress: 42);
        var verifying = MakeState(UpdatePhase.Verifying, progress: 95);
        var checking = MakeState(UpdatePhase.Checking);

        Assert.IsTrue(UpdatePresentationPolicy.IsTrayHeaderEnabled(downloading));
        Assert.IsTrue(UpdatePresentationPolicy.IsTrayHeaderEnabled(verifying));
        Assert.IsFalse(UpdatePresentationPolicy.IsTrayHeaderEnabled(checking));
        Assert.AreEqual(UpdateTrayAction.ShowUpdateWindow, UpdatePresentationPolicy.ResolveTrayAction(downloading));
        Assert.AreEqual(UpdateTrayAction.ShowUpdateWindow, UpdatePresentationPolicy.ResolveTrayAction(verifying));
    }

    [TestMethod]
    public void TonearmFollowsGroovesWithoutCrossingTheLabel()
    {
        double previous = 0;
        for (int i = 0; i <= 100; i++)
        {
            double fraction = i / 100d;
            double angle = UpdateTurntable.TrackingAngle(fraction) * Math.PI / 180;
            Assert.IsTrue(angle > previous);
            double x = 175 - 134 * Math.Sin(angle) - 66;
            double y = 36 + 134 * Math.Cos(angle) - 114;
            Assert.AreEqual(97 - 54 * fraction, Math.Sqrt(x * x + y * y), .001);
            previous = angle;
        }
    }

    [STATestMethod]
    public void UpdateSleeveParksTheArmAndReopensForReplayWithoutMotion()
    {
        var deck = new UpdateTurntable();
        var side = (System.Windows.Controls.TextBlock)deck.FindName("SideLetter");
        var jacket = (FrameworkElement)deck.FindName("Jacket");
        var arm = (RotateTransform)deck.FindName("ArmRotation");

        Assert.AreEqual("A", side.Text);
        Assert.AreEqual(Visibility.Visible, jacket.Visibility);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            deck.SetSleeve(open: true, back: false, animate: false);
            Assert.AreEqual(Visibility.Hidden, jacket.Visibility);
            deck.SetProgress(.6, waiting: true, stopped: false, reducedMotion: true);
            Assert.AreEqual(0d, arm.Angle);
            deck.SetProgress(.6, waiting: false, stopped: false, reducedMotion: true);
            Assert.AreEqual(UpdateTurntable.TrackingAngle(.6), arm.Angle, .001);

            deck.SetProgress(1, waiting: false, stopped: true, reducedMotion: true);
            deck.SetSleeve(open: false, back: true, animate: false, waitForArm: true);
            Assert.AreEqual(0d, arm.Angle);
            Assert.AreEqual(Visibility.Visible, jacket.Visibility);
            Assert.AreEqual("B", side.Text);
        }

        deck.SetSleeve(open: false, back: false, animate: false);
        Assert.AreEqual("A", side.Text);
    }

    [STATestMethod]
    public void UpdateWaveformShowsNeedleOnlyAfterAChannelIsSelected()
    {
        var waveform = new UpdateWaveform { Width = 268, Height = 40 };
        int NeedleColumn(double fraction, bool waiting)
        {
            waveform.SetPosition(fraction, waiting);
            waveform.Measure(new Size(268, 40));
            waveform.Arrange(new Rect(0, 0, 268, 40));
            waveform.UpdateLayout();
            var image = new RenderTargetBitmap(536, 80, 192, 192, PixelFormats.Pbgra32);
            image.Render(waveform);
            var pixels = new byte[536 * 4];
            image.CopyPixels(new Int32Rect(0, 5, 536, 1), pixels, pixels.Length, 0);
            return Enumerable.Range(0, 536).FirstOrDefault(i => pixels[i * 4 + 2] > 160, -1);
        }

        Assert.AreEqual(-1, NeedleColumn(0, true));
        foreach (var progress in new[] { 0, .25, .5, .91, 1 })
            Assert.AreEqual(528 * progress, (double)NeedleColumn(progress, false), 2);
    }

    [STATestMethod]
    public void CapsuleUpdateOverlay_AdvancesProgressAndSettlesToZeroHzOnReady()
    {
        var overlay = new CapsuleUpdateOverlay { Width = 320, Height = 40 };
        overlay.Measure(new Size(320, 40));
        overlay.Arrange(new Rect(0, 0, 320, 40));

        var downloading = new CapsuleUpdateBannerState(
            IsActive: true,
            Phase: UpdatePhase.Downloading,
            VersionText: "V1.4.3",
            ProgressPercent: 72,
            IsPreview: false,
            IsInstallBlocked: false,
            FailureReason: null,
            ChannelText: "GitHub 直连",
            TotalBytes: 72L * 1024 * 1024);

        overlay.ApplyState(downloading, reducedMotion: false, hostSuspended: false);
        overlay.StepForPreview(0.35);

        Assert.IsTrue(overlay.IsUpdateActive);
        Assert.IsTrue(overlay.Reveal > 0.95);
        Assert.IsTrue(overlay.DisplayedProgress > 0.40);
        Assert.IsTrue(overlay.IsAnimating, "Active download should keep sheen animation alive.");

        // Render offscreen at 192 DPI across wide, narrow, and vertical bounds without throwing.
        foreach (var size in new[] { new Size(320, 40), new Size(168, 40), new Size(44, 156) })
        {
            overlay.Width = size.Width;
            overlay.Height = size.Height;
            overlay.Measure(size);
            overlay.Arrange(new Rect(0, 0, size.Width, size.Height));
            overlay.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)(size.Width * 2), (int)(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
            rtb.Render(overlay);
        }

        // Transition to Ready: one-shot pulse completes, then drops strictly to 0 Hz static.
        var ready = downloading with { Phase = UpdatePhase.Ready, ProgressPercent = 100 };
        overlay.ApplyState(ready, reducedMotion: false, hostSuspended: false);
        overlay.StepForPreview(1.2);

        Assert.IsTrue(overlay.IsUpdateActive);
        Assert.AreEqual(1.0, overlay.DisplayedProgress, 0.01);
        Assert.IsFalse(overlay.IsAnimating, "Ready state must stop animating after its one-shot pulse.");

        // Suspended host immediately halts animation even during Downloading.
        overlay.ApplyState(downloading, reducedMotion: false, hostSuspended: true);
        overlay.StepForPreview(0.25);
        Assert.IsFalse(overlay.IsAnimating, "Suspended/fullscreen host must keep capsule overlay at 0 Hz.");

        overlay.Dismiss(immediate: true);
        Assert.IsFalse(overlay.IsUpdateActive);
        Assert.AreEqual(0d, overlay.Reveal, 0.001);
    }

    [TestMethod]
    public void Bug454_UpdateButtonPairsFollowTheirContentColumn()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "AFMediaBar", "Views", "Windows", "UpdateCeremonyCardWindow.xaml");
        var card = System.Xml.Linq.XDocument.Load(path);
        var name = System.Xml.Linq.XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        foreach (var (button, anchor) in new[] { ("UpdateNowButton", "NotesScroll"), ("CeremonyPrimaryActionButton", "PhaseCopy") })
        {
            var row = card.Descendants().Single(node => node.Attribute(name)?.Value == button).Parent!;
            var ns = row.Name.Namespace;
            Assert.AreEqual("Grid", row.Name.LocalName);
            var columns = row.Element(ns + "Grid.ColumnDefinitions")!.Elements().ToArray();
            Assert.AreEqual("*", columns[0].Attribute("Width")?.Value);
            Assert.IsTrue(row.Descendants(ns + "Setter").Any(setter =>
                setter.Attribute("Property")?.Value == "MinWidth" &&
                setter.Attribute("Value")?.Value == $"{{Binding ActualWidth, ElementName={anchor}}}"));
        }
    }

    [TestMethod]
    public void UpdateCeremonyCardWindow_SourceInvariants_EliminateBackdropLeakAndEnforceMinimizeAndRestraint()
    {
        var repoRoot = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "UpdateCeremonyCardWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "UpdateCeremonyCardWindow.xaml.cs"));
        var mainCode = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "MainWindow.xaml.cs"));

        // F1: Layered per-pixel surface hygiene (no opaque FluentWindow rectangular backdrop, no Win10 ClientAreaBorder frame).
        StringAssert.Contains(xaml, "WindowBackdropType=\"None\"");
        StringAssert.Contains(xaml, "BorderBrush=\"Transparent\"");
        StringAssert.Contains(xaml, "BorderThickness=\"0\"");
        StringAssert.Contains(xaml, "<windows:LayeredGlassWindow.Template>");
        Assert.IsFalse(xaml.Contains("ClientAreaBorder", StringComparison.Ordinal),
            "Custom ControlTemplate must bypass WPF-UI ClientAreaBorder.");
        StringAssert.Contains(code, "AttachCustomRoundedSurface(this)");
        StringAssert.Contains(code, "DesktopCardWindowFramePolicy.Resolve");

        // F2 & F6: Minimize-to-capsule buttons & non-topmost respectful behavior.
        StringAssert.Contains(xaml, "Topmost=\"False\"");
        Assert.IsFalse(xaml.Contains("Topmost=\"True\"", StringComparison.Ordinal));
        StringAssert.Contains(xaml, "x:Name=\"MinimizeButton\"");
        StringAssert.Contains(xaml, "x:Name=\"CeremonyMinimizeButton\"");
        StringAssert.Contains(code, "IsMinimizedToCapsule");
        StringAssert.Contains(code, "CapsuleBannerStateChanged");
        StringAssert.Contains(code, "RestoreFromCapsuleOrShow");

        // F3 & F8: Clean refined dark vessel — no muddy orbiting blobs, no glossy dome, no flashing rotating rim.
        Assert.IsFalse(xaml.Contains("AuroraOrb", StringComparison.Ordinal), "Orbiting radial blobs must be removed.");
        Assert.IsFalse(xaml.Contains("CardAuroraHalo", StringComparison.Ordinal), "Outer rotating blur halo must be removed.");
        Assert.IsFalse(xaml.Contains("CrystalRimBorder", StringComparison.Ordinal), "Flashing rotating white rim must be removed.");

        // F4 & F7: No 0.65s auto-exit on Ready; accessible LiveSetting & default Enter CTA.
        Assert.IsFalse(code.Contains("LiveConvergenceHoldSeconds", StringComparison.Ordinal),
            "Ready state must wait for explicit user click rather than auto-exiting after 0.65s.");
        StringAssert.Contains(xaml, "AutomationProperties.LiveSetting=\"Polite\"");
        StringAssert.Contains(xaml, "IsDefault=\"True\"");

        // Host wiring in MainWindow: capsule banner broadcast & tray restore.
        StringAssert.Contains(mainCode, "CapsuleBannerStateChanged");
        StringAssert.Contains(mainCode, "UpdateOverlayRestoreRequested");
        StringAssert.Contains(mainCode, "UpdateTrayAction.ShowUpdateWindow");
    }

    [STATestMethod]
    public void ReviewFix_Critical1_AnimatedDismissNeverStallsInDeadZone()
    {
        var overlay = new CapsuleUpdateOverlay { Width = 280, Height = 40 };
        overlay.Measure(new Size(280, 40));
        overlay.Arrange(new Rect(0, 0, 280, 40));

        var active = new CapsuleUpdateBannerState(true, UpdatePhase.Downloading, "V1.4.3", 50, false, false, null, null, null);
        overlay.ApplyState(active, reducedMotion: false, hostSuspended: false);
        overlay.StepForPreview(0.30);
        Assert.AreEqual(1.0, overlay.Reveal, 0.001);

        // Animated dismiss with step sequence that specifically probes the (0.001, 0.002] boundary (1.0 - 0.1797 / 0.18 = 0.00167).
        overlay.Dismiss(immediate: false);
        overlay.StepForPreview(0.1797);

        if (!overlay.IsAnimating)
        {
            Assert.IsFalse(overlay.IsUpdateActive, "Once animation stops, IsUpdateActive must never remain stuck true.");
            Assert.AreEqual(0.0, overlay.Reveal, 0.0001);
            Assert.AreEqual(Visibility.Collapsed, overlay.Visibility);
        }
        else
        {
            overlay.StepForPreview(0.05);
            Assert.IsFalse(overlay.IsAnimating);
            Assert.IsFalse(overlay.IsUpdateActive);
            Assert.AreEqual(0.0, overlay.Reveal, 0.0001);
            Assert.AreEqual(Visibility.Collapsed, overlay.Visibility);
        }
    }

    [STATestMethod]
    public void ReviewFix_Critical2_IdleAndSquareCapsulesUseIconOnlyWithoutTextOverlap()
    {
        Assert.AreEqual(CapsuleUpdateLayoutMode.IconOnly, CapsuleUpdateVisualPolicy.ResolveLayoutMode(44, 40));
        Assert.AreEqual(CapsuleUpdateLayoutMode.IconOnly, CapsuleUpdateVisualPolicy.ResolveLayoutMode(48, 48));
        Assert.AreEqual(CapsuleUpdateLayoutMode.CompactNoLabel, CapsuleUpdateVisualPolicy.ResolveLayoutMode(96, 40));
        Assert.AreEqual(CapsuleUpdateLayoutMode.StandardHorizontal, CapsuleUpdateVisualPolicy.ResolveLayoutMode(240, 40));
        Assert.AreEqual(CapsuleUpdateLayoutMode.Vertical, CapsuleUpdateVisualPolicy.ResolveLayoutMode(44, 156));

        var overlay = new CapsuleUpdateOverlay();
        var dl = new CapsuleUpdateBannerState(true, UpdatePhase.Downloading, "V1.4.3", 79, false, false, null, null, null);
        overlay.ApplyState(dl, reducedMotion: false, hostSuspended: false);
        overlay.StepForPreview(0.4);

        foreach (var size in new[] { new Size(44, 40), new Size(48, 48), new Size(96, 40) })
        {
            overlay.Width = size.Width;
            overlay.Height = size.Height;
            overlay.Measure(size);
            overlay.Arrange(new Rect(0, 0, size.Width, size.Height));
            overlay.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)(size.Width * 2), (int)(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
            rtb.Render(overlay);
        }
    }

    [TestMethod]
    public void ReviewFix_Important7_8_9_ManualOnlyInlineChangelogAndBlockedTooltipPolicies()
    {
        // Important #8: ManualOnly / missing package opens manual download page rather than trapping on 0%.
        var manualOnly = new UpdateState(UpdatePhase.ManualOnly, "1.4.2",
            new UpdateManifest("1.4.3", new DateOnly(2026, 12, 12), "Melos V1.4.3", ["A"], null, "https://example.com", null, false, [], null, null),
            0, null, null, false, false, null);
        Assert.AreEqual(UpdateInvitationPrimaryBehavior.OpenDownloadPage, UpdateCardWindowPolicy.ResolveInvitationPrimaryBehavior(manualOnly));
        Assert.AreEqual(UpdateInvitationPrimaryBehavior.InstallNow, UpdateCardWindowPolicy.ResolveInvitationPrimaryBehavior(MakeState(UpdatePhase.Ready)));
        Assert.AreEqual(UpdateInvitationPrimaryBehavior.StartDownload, UpdateCardWindowPolicy.ResolveInvitationPrimaryBehavior(MakeState(UpdatePhase.Available)));

        // Important #7: Inline changelog count matches rendered items so "+N more" is never contradictory.
        Assert.AreEqual(4, UpdateCardWindowPolicy.ResolveInlineChangelogCount(6, 4, hasReleaseNotesUrl: true));
        Assert.AreEqual(6, UpdateCardWindowPolicy.ResolveInlineChangelogCount(6, 4, hasReleaseNotesUrl: false));
        Assert.AreEqual(3, UpdateCardWindowPolicy.ResolveInlineChangelogCount(3, 4, hasReleaseNotesUrl: true));

        // Important #9: Blocked or failed Ready state uses failed/blocked tooltip, not "available".
        var readyBlocked = new CapsuleUpdateBannerState(true, UpdatePhase.Ready, "V1.4.3", 100, false, IsInstallBlocked: true, FailureReason: null, null, null);
        var readyFailed = new CapsuleUpdateBannerState(true, UpdatePhase.Ready, "V1.4.3", 100, false, IsInstallBlocked: false, FailureReason: "安装包被占用", null, null);
        var failed = new CapsuleUpdateBannerState(true, UpdatePhase.Failed, "V1.4.3", 0, false, IsInstallBlocked: false, FailureReason: "超时", null, null);
        Assert.AreEqual(CapsuleUpdateVisualPolicy.ResolveTooltip(failed), CapsuleUpdateVisualPolicy.ResolveTooltip(readyBlocked));
        Assert.AreEqual(CapsuleUpdateVisualPolicy.ResolveTooltip(failed), CapsuleUpdateVisualPolicy.ResolveTooltip(readyFailed));
    }

    [TestMethod]
    public void ReviewFix_Important3_4_5_6_RepositionMultiMonitorVolumeOverlayAndLaunchFailureInvariants()
    {
        var repoRoot = FindRepoRoot();
        var cardCode = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Views", "Windows", "UpdateCeremonyCardWindow.xaml.cs"));
        var overlayCode = File.ReadAllText(Path.Combine(repoRoot, "src", "AFMediaBar", "Components", "TaskBarMediaControl.UpdateOverlay.cs"));

        // Important #3: Every stage change that changes card height repositions / clamps inside work area.
        StringAssert.Contains(cardCode, "RepositionAfterSizeChange()");

        // Important #4: Multi-monitor work area via MonitorUtil.GetMonitor instead of primary-only SystemParameters.WorkArea.
        StringAssert.Contains(cardCode, "MonitorUtil.GetMonitor");

        // Important #5: Volume water overlay fades CapsuleUpdateLayer and suppresses its tooltip while water is visible.
        StringAssert.Contains(overlayCode, "CapsuleUpdateLayer.Opacity");
        StringAssert.Contains(overlayCode, "IsVolumeWaterActive");

        // Important #6: TriggerInstallAndExit keeps window open showing LaunchingInstaller so UAC cancel / lock errors surface.
        StringAssert.Contains(cardCode, "Update.Card.Detail.LaunchingInstaller");
        Assert.IsFalse(cardCode.Contains("BeginExitAndClose(() => service.RequestInstallAndExit())", StringComparison.Ordinal),
            "Closing before RequestInstallAndExit() completes silently drops UAC cancellation and file-lock failures.");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "AFMediaBar.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        Assert.Fail("Could not locate Melos-Release repository root.");
        return string.Empty;
    }
}
