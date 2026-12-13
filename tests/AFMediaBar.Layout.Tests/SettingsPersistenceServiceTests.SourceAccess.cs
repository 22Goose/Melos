using System.Reflection;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Pages;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [DataTestMethod]
    [DataRow("AIMP", "AIMP.exe")]
    [DataRow("foobar2000", "foobar2000.exe")]
    [DataRow("lx-music-desktop", "lx-music-desktop.exe")]
    [DataRow("cloudmusic", "cloudmusic.exe")]
    public void Bug213_StandaloneTitleDoesNotHideAnAllowListBlock(string process, string source)
    {
        var filter = new SmtcSourceFilterSettings(true, ["Spotify.exe"]);
        var diagnostics = RunningPlayerDiagnosticPolicy.Evaluate([process], [process], [source], [source], filter);
        var state = ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, diagnostics, [], false);
        Assert.AreEqual(ConnectionPanelState.FilteredByAllowList, state.State);
        Assert.AreEqual(source, state.Diagnostic!.SourceId);
        Assert.IsTrue(new RunningPlayerDiagnosticItem(state.Diagnostic).IsFilteredByAllowList);

        var allowed = filter with { AllowedSourceIds = [process] };
        Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(source, allowed));
        Assert.AreEqual(0, RunningPlayerDiagnosticPolicy.Evaluate([process], [], [source], [source], allowed).Count);
        Assert.AreEqual(0, RunningPlayerDiagnosticPolicy.Evaluate([process], [], [source], [source], filter with { Enabled = false }).Count);
    }

    [STATestMethod]
    public void Bug214_ExistingAllowedAliasesUseTheDetectedRowAndKeepUnrelatedEntries()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _) =>
        {
            foreach (var (oldId, liveId) in new[] { ("cloudmusic", "cloudmusic.exe"), ("kugou", "kgmusic.exe"), ("foobar2000", "foobar2000.exe") })
            {
                SetDetectedSources(vm, liveId);
                SettingsManager.SetSmtcSourceFilterSettings(new(true, [oldId, "Chrome", "msedge"], true));
                var row = vm.Sources.Single(x => x.Descriptor.SourceId == liveId);
                Assert.IsTrue(row.IsAllowed);
                Assert.AreEqual(3, vm.Sources.Count);
                CollectionAssert.AreEquivalent(new[] { oldId, "Chrome", "msedge" }, Allowed());
                row.IsAllowed = false;
                Assert.AreSame(row, vm.Sources.Single(x => x.Descriptor.SourceId == liveId));
                Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed(liveId, SettingsManager.Current.SmtcSourceFilter));
                CollectionAssert.AreEquivalent(new[] { "Chrome", "msedge" }, Allowed());
                row.IsAllowed = true;
                Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed(oldId, SettingsManager.Current.SmtcSourceFilter));
                Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("firefox", SettingsManager.Current.SmtcSourceFilter));
            }
        });
    }

    [STATestMethod]
    public void Bug214_TwoDetectedLaunchersShareOnePermissionWithoutErasingOtherSources()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _) =>
        {
            SetDetectedSources(vm, "KuGou.exe", "kgmusic.exe", "Spotify.exe");
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["kugou", "kgmusic.exe", "Spotify.exe"]));
            Assert.AreEqual(3, vm.Sources.Count);
            var kugou = vm.Sources.Single(x => x.Descriptor.SourceId == "KuGou.exe");
            var kg = vm.Sources.Single(x => x.Descriptor.SourceId == "kgmusic.exe");
            Assert.IsTrue(kugou.IsAllowed && kg.IsAllowed);
            Assert.AreNotEqual(kugou.Descriptor.LaunchTarget, kg.Descriptor.LaunchTarget);
            kugou.IsAllowed = false;
            Assert.IsFalse(kg.IsAllowed);
            CollectionAssert.AreEqual(new[] { "Spotify.exe" }, Allowed());
            kg.IsAllowed = true;
            Assert.IsTrue(kugou.IsAllowed);
            CollectionAssert.AreEquivalent(new[] { "kgmusic.exe", "Spotify.exe" }, Allowed());
            vm.SmtcFilterEnabled = false;
            CollectionAssert.AreEquivalent(new[] { "kgmusic.exe", "Spotify.exe" }, Allowed());
        });
    }

    [STATestMethod]
    public void Bug214_DormantBrowserPermissionIsExplainedAndSurvivesOtherEdits()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _) =>
        {
            SetDetectedSources(vm, "Spotify.exe");
            int notified = 0;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.HasSuspendedSourceEntries)) notified++;
            };
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["Chrome.exe"]));
            Assert.IsTrue(vm.HasSuspendedSourceEntries);
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("Chrome.exe", SettingsManager.Current.SmtcSourceFilter));
            vm.Sources.Single(x => x.Descriptor.SourceId == "Spotify.exe").IsAllowed = true;
            CollectionAssert.AreEquivalent(new[] { "Chrome.exe", "Spotify.exe" }, Allowed());
            vm.AllowOtherMediaSources = true;
            Assert.IsFalse(vm.HasSuspendedSourceEntries);
            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed("Chrome.exe", SettingsManager.Current.SmtcSourceFilter));
            Assert.IsTrue(MediaSourceKindPolicy.IsExcludedFromAutomaticSelection("Chrome.exe", null, true));
            vm.AllowOtherMediaSources = false;
            Assert.IsTrue(vm.HasSuspendedSourceEntries);
            Assert.IsTrue(notified >= 3);
            CollectionAssert.AreEquivalent(new[] { "Chrome.exe", "Spotify.exe" }, Allowed());
        });
    }

    private static void SetDetectedSources(ExtraFeaturesViewModel vm, params string[] ids)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var sessions = typeof(ExtraFeaturesViewModel).GetField("_mediaSessions", flags)!.GetValue(vm);
        var sources = ids.Select(id => new MediaSourceDescriptor(id, id, QuickLaunchTargetKind.Executable, id)).ToArray();
        typeof(MediaSessionService).GetField("_lastDiscoveredSources", flags)!.SetValue(sessions, sources);
    }

    private static string[] Allowed() => SettingsManager.Current.SmtcSourceFilter.AllowedSourceIds!.ToArray();
}
