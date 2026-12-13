using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    [STATestMethod]
    public void SourceGuidance_FollowsDiscoverySelectionAndSavedOnlySources()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _, sessions) =>
        {
            var text = new TextBlock();
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(vm.SourceFilterDescription)) { Source = vm });
            void Expect(string suffix) =>
                Assert.AreEqual(Translations.Get("Media.SourceFilter." + suffix), text.Text);

            void Discover(params string[] ids)
            {
                SetDetectedSources(vm, ids);
                var publish = (Action<IReadOnlyList<MediaSourceDescriptor>>)typeof(MediaSessionService)
                    .GetField(nameof(MediaSessionService.DiscoveredSourcesChanged), BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(sessions)!;
                publish(sessions.CurrentDiscoveredSources);
            }

            Discover();
            Expect("Description");
            vm.SmtcFilterEnabled = true;
            Expect("NoSources");
            Discover("cloudmusic.exe");
            Expect("EmptyWarning");
            vm.Sources.Single().IsAllowed = true;
            Expect("Description");
            Discover();
            Assert.IsFalse(vm.Sources.Single().IsDetected);
            Expect("Description");
            vm.Sources.Single().IsAllowed = false;
            Expect("NoSources");

            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["Chrome.exe"], false));
            Expect("AllSuspendedNoPlayer");
            Discover("VLC.exe");
            Expect("AllSuspendedNoPlayer");
            Discover("Spotify.exe");
            Expect("AllSuspended");
            Discover();
            Expect("AllSuspendedNoPlayer");
            vm.SmtcFilterEnabled = false;
            Expect("Description");
            BindingOperations.ClearAllBindings(text);
        });
    }

    [STATestMethod]
    public void SourceGuidance_OnlySuspendedSelectionsDistinguishSavedChoicesFromEffectiveAccess()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _) =>
        {
            SetDetectedSources(vm, "Spotify.exe");
            var text = new TextBlock();
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(vm.SourceFilterDescription)) { Source = vm });
            bool AllowedNow(string id) => MediaSourceFilterPolicy.IsAllowed(id, SettingsManager.Current.SmtcSourceFilter);
            string Hint(string key) => Translations.Get("Media.SourceFilter." + key);
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["Chrome.exe", "VLC.exe"], false));
            Assert.IsFalse(vm.IsAllowListEmptyWarningVisible);
            Assert.IsFalse(AllowedNow("Chrome.exe") || AllowedNow("VLC.exe") || AllowedNow("Spotify.exe"));
            Assert.AreEqual(Hint("AllSuspended"), text.Text);

            vm.SmtcFilterEnabled = false;
            Assert.AreEqual(Hint("Description"), text.Text);
            Assert.IsTrue(AllowedNow("Spotify.exe"));
            Assert.IsFalse(AllowedNow("Chrome.exe"));
            vm.SmtcFilterEnabled = true;
            Assert.AreEqual(Hint("AllSuspended"), text.Text);
            vm.AllowOtherMediaSources = true;
            Assert.AreEqual(Hint("Description"), text.Text);
            Assert.IsTrue(AllowedNow("Chrome.exe") && AllowedNow("VLC.exe"));
            Assert.IsFalse(AllowedNow("Spotify.exe"));
            CollectionAssert.AreEquivalent(new[] { "Chrome.exe", "VLC.exe" }, Allowed());

            vm.AllowOtherMediaSources = false;
            vm.Sources.Single(s => s.Descriptor.SourceId == "Spotify.exe").IsAllowed = true;
            Assert.IsTrue(vm.HasSuspendedSourceEntries && AllowedNow("Spotify.exe"));
            Assert.AreEqual(Hint("Description"), text.Text);
            BindingOperations.ClearAllBindings(text);
        });
    }

    [TestMethod]
    public void SourceGuidance_ExistingShortcutQueriesAndRecoveryActionsStayDistinct()
    {
        const string target = "Media.QuickLaunch.FromNote.Title";
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            string Label(string key) => Translations.Get("Media." + key, language);
            var entries = SettingsSearchIndex.Build(language);
            foreach (var query in new[] { "添加播放器", "新增播放器", "Add a player", Translations.Get(target, language) })
                Assert.AreEqual(target, SettingsSearchPolicy.Search(query, entries).First().TargetKey, query);

            StringAssert.Contains(Label("SourceFilter.EmptyWarning"), Label("SourceList.Title"));
            Assert.IsFalse(Label("SourceFilter.NoSources").Contains(Label("SourceList.Title")));
            Assert.IsFalse(Label("Diagnostic.Status.RunningWithoutSmtc")
                .Contains(Label("Diagnostic.Refresh"), StringComparison.OrdinalIgnoreCase));
        }
    }

    [STATestMethod]
    public void Bug381_SavedBrowserCanBeSelectedOnlyAfterOptInAndNeverTakesOver()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _) =>
        {
            SetDetectedSources(vm);
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["Chrome.exe"]));
            var summary = new TextBlock();
            summary.SetBinding(TextBlock.TextProperty, new Binding(nameof(vm.SourceListSummary)) { Source = vm });
            var row = vm.Sources.Single();
            Assert.IsFalse(row.IsDetected);
            Assert.IsTrue(row.IsAllowed && vm.HasSuspendedSourceEntries);
            Assert.IsFalse(vm.ShowSuspendedSourceHint);
            StringAssert.Contains(summary.Text, "Google Chrome");
            var paused = summary.Text;
            vm.SmtcFilterEnabled = false;
            Assert.IsTrue(vm.ShowSuspendedSourceHint);
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("Chrome.exe", SettingsManager.Current.SmtcSourceFilter));
            vm.SmtcFilterEnabled = true;
            vm.AllowOtherMediaSources = true;
            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed("Chrome.exe", SettingsManager.Current.SmtcSourceFilter));
            Assert.IsTrue(MediaSourceKindPolicy.IsExcludedFromAutomaticSelection("Chrome.exe", null, true));
            Assert.AreSame(row, vm.Sources.Single());
            Assert.IsFalse(row.IsDetected);
            StringAssert.Contains(summary.Text, "Google Chrome");
            Assert.AreEqual(Translations.Format("Media.SourceList.ManualName", "Google Chrome"), summary.Text);
            Assert.AreNotEqual(paused, summary.Text);
            vm.AllowOtherMediaSources = false;
            Assert.AreEqual(paused, summary.Text);
            CollectionAssert.AreEqual(new[] { "Chrome.exe" }, Allowed());
            BindingOperations.ClearAllBindings(summary);
        });
    }

    [STATestMethod]
    public void Bug381_BlockedIdsDisappearBeforeGuidanceAndStaleDiscoveryCannotRestoreThem()
    {
        SettingsManager.Replace(new AppSettings());
        WithMediaSettings((vm, _) =>
        {
            SetDetectedSources(vm, "Chrome.exe");
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["QuarkCloudDrive.exe", " "]));
            Assert.AreEqual(0, Allowed().Length);
            Assert.IsTrue(vm.IsAllowListEmptyWarningVisible);
            Assert.IsFalse(vm.HasSuspendedSourceEntries);
            Assert.AreEqual(Translations.Get("Media.SourceFilter.NoSources"), vm.SourceFilterDescription);
            vm.AllowOtherMediaSources = true;
            Assert.IsFalse(MediaSourceFilterPolicy.IsAllowed("QuarkCloudDrive.exe", SettingsManager.Current.SmtcSourceFilter));
            Assert.AreEqual(Translations.Get("Media.SourceFilter.EmptyWarning"), vm.SourceFilterDescription);
            SetDetectedSources(vm);
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["QuarkCloudDrive.exe", "Chrome.exe", "VLC.exe"]));
            CollectionAssert.AreEquivalent(new[] { "Chrome.exe", "VLC.exe" }, Allowed());
            Assert.AreEqual(Translations.Get("Media.SourceFilter.AllSuspendedNoPlayer"), vm.SourceFilterDescription);
            Assert.AreNotEqual(Translations.Format("Media.SourceList.SavedOnly", 2), vm.SourceListSummary);
            SettingsManager.SetSmtcSourceFilterSettings(new(true, ["Chrome.exe", "open.spotify"]));
            Assert.AreEqual(Translations.Get("Media.SourceFilter.Description"), vm.SourceFilterDescription);
            Assert.IsTrue(vm.HasSuspendedSourceEntries && vm.ShowSuspendedSourceHint);
            Assert.IsTrue(MediaSourceFilterPolicy.IsAllowed("open.spotify", SettingsManager.Current.SmtcSourceFilter));
        });
    }

    [TestMethod]
    public void Bug381_AllPausedGuidanceNamesTheOptInAndKeepsTheMusicOnlyAlternative()
    {
        foreach (var language in Enum.GetValues<LocalizationLanguage>())
        {
            string Label(string key) => Translations.Get("Media." + key, language);
            foreach (string key in new[] { "SourceFilter.AllSuspended", "SourceFilter.AllSuspendedNoPlayer" })
                StringAssert.Contains(Label(key), Label("AllowOtherSources.Title"), language.ToString());
            StringAssert.Contains(Label("SourceFilter.AllSuspended"), Label("SourceList.Title"));
            StringAssert.Contains(Label("SourceFilter.AllSuspendedNoPlayer"), Label("Diagnostic.Refresh"));
            StringAssert.Contains(Label("SourceFilter.AllSuspendedNoPlayer"), Label("SourceList.Title"));
            StringAssert.Contains(Label("SourceFilter.Description"), Label("SourceList.Title"));
            StringAssert.Contains(Label("AllowOtherSources.Description"), Translations.Get("Common.SwitchMediaSource", language));
        }
    }

    [STATestMethod]
    public void SourceGuidance_AllowAndGuideFitTheDiagnosticRowAtLargeTextSizes()
    {
        var page = XDocument.Load(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Pages/ExtraFeaturesPage.xaml"));
        var actions = page.Descendants().Single(e =>
            ((string?)e.Attribute("Command"))?.Contains("AllowDiagnosticSourceCommand") == true).Parent!;

        // Keep the real container and margins. The widths are measured for NetEase Cloud Music in English.
        foreach (var button in actions.Elements().ToArray())
            button.ReplaceWith(new XElement(actions.Name.Namespace + "Border", button.Attribute("Margin")));
        foreach (var (width, first, second, height, wraps) in new[]
                 { (458, 276, 191, 40, true), (458, 384, 262, 53, true), (540, 276, 191, 40, false) })
        {
            var panel = (Panel)XamlReader.Parse(actions.ToString());
            var allow = (Border)panel.Children[0];
            var guide = (Border)panel.Children[1];
            allow.Width = first;
            guide.Width = second;
            allow.Height = guide.Height = height;
            panel.Measure(new Size(width, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
            var start = VisualTreeHelper.GetOffset(allow);
            var end = VisualTreeHelper.GetOffset(guide);
            Assert.IsTrue(end.X + second <= width);
            Assert.AreEqual(wraps, end.Y >= start.Y + height, $"Row {width}, allow {start}, guide {end}.");
        }
    }
}
