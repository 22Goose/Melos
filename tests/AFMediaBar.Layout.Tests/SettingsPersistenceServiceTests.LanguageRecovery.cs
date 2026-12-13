using System.Collections.Specialized;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    private sealed class UiCultureCheckpoint : IDisposable
    {
        private readonly CultureInfo? _default = CultureInfo.DefaultThreadCurrentUICulture;
        private readonly CultureInfo _thread = CultureInfo.CurrentUICulture;
        private readonly LocalizationLanguage _translations = Translations.ActiveLanguage;

        public void Dispose()
        {
            CultureInfo.DefaultThreadCurrentUICulture = _default;
            CultureInfo.CurrentUICulture = _thread;
            Translations.SetActiveLanguage(_translations);
        }
    }

    [TestMethod]
    [DataRow("zh-CN", InterfaceLanguage.English, LocalizationLanguage.SimplifiedChinese)]
    [DataRow("zh-TW", InterfaceLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese)]
    [DataRow("en-US", InterfaceLanguage.TraditionalChinese, LocalizationLanguage.English)]
    [DataRow("ja-JP", InterfaceLanguage.SimplifiedChinese, LocalizationLanguage.English)]
    public void Bug243_FollowSystemAndResetUseTheSessionLanguageAfterAnExplicitChoice(
        string system, InterfaceLanguage choice, LocalizationLanguage expected)
    {
        using var culture = new UiCultureCheckpoint();
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(system);
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize();
        SettingsManager.Current.InterfaceLanguage = choice;
        using var localization = new LocalizationService();
        localization.Start();
        var vm = new ApplicationViewModel(store, null!, localization);
        Assert.AreNotEqual(expected, localization.CurrentLanguage);

        int changes = 0;
        localization.LanguageChanged += (_, _) => changes++;
        vm.InterfaceLanguage = InterfaceLanguage.System;
        Assert.AreEqual(expected, localization.CurrentLanguage);
        Assert.AreEqual(expected, Translations.ActiveLanguage);
        Assert.AreEqual(InterfaceLanguagePolicy.ToCultureName(expected), CultureInfo.CurrentUICulture.Name);
        SettingsManager.Current.LyricsEnabled = false;
        Assert.AreEqual(1, changes);

        vm.InterfaceLanguage = choice;
        vm.ResetAll();
        Assert.AreEqual(InterfaceLanguage.System, vm.InterfaceLanguage);
        Assert.AreEqual(expected, localization.CurrentLanguage);
        Assert.AreEqual(3, changes);
    }

    [STATestMethod]
    public void Bug430_ExistingBindingsSeeOneCompleteLanguageWithoutReorderingTheTheme()
    {
        var slider = new Slider();
        var resources = slider.Resources;
        var dictionaries = resources.MergedDictionaries;
        const string key = "DisplayModes.Width.Row.Fixed.Title";
        const string resource = LocalizationService.ResourceKeyPrefix + key;
        var baseTheme = new ResourceDictionary { ["Theme"] = "light" };
        var overrides = new ResourceDictionary { ["Theme"] = "dark" };
        dictionaries.Add(baseTheme);
        LocalizationService.PublishResources(resources, LocalizationLanguage.English);
        dictionaries.Add(overrides);
        slider.SetResourceReference(AutomationProperties.NameProperty, resource);
        int changes = 0;
        ((INotifyCollectionChanged)dictionaries).CollectionChanged += (_, change) =>
        {
            Assert.AreEqual(NotifyCollectionChangedAction.Replace, change.Action);
            Assert.AreEqual(Translations.Count, ((ResourceDictionary)change.NewItems![0]!).Count);
            changes++;
        };
        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese,
                     LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
        {
            LocalizationService.PublishResources(resources, language);
            var current = dictionaries[1];
            LocalizationService.PublishResources(resources, language);
            Assert.AreSame(current, dictionaries[1]);
            Assert.AreEqual(3, dictionaries.Count);
            Assert.AreSame(baseTheme, dictionaries[0]);
            Assert.AreSame(overrides, dictionaries[2]);
            Assert.AreEqual("dark", slider.FindResource("Theme"));
            Assert.AreEqual(Translations.Get(key, language), AutomationProperties.GetName(slider));
            foreach (string name in Translations.Keys)
                Assert.AreEqual(Translations.Get(name, language), resources[LocalizationService.ResourceKeyPrefix + name], name);
        }
        Assert.AreEqual(3, changes);
    }

    [TestMethod]
    public void Bug430_OnlyLanguageAndReplacementReapplyTheSelectedCulture()
    {
        using var checkpoint = new UiCultureCheckpoint();
        SettingsManager.Current.InterfaceLanguage = InterfaceLanguage.English;
        using var service = new LocalizationService();
        service.Start();
        int notifications = 0;
        service.LanguageChanged += (_, _) => notifications++;
        var temporary = CultureInfo.GetCultureInfo("fr-FR");
        CultureInfo.CurrentUICulture = temporary;
        SettingsManager.Current.LyricsEnabled = !SettingsManager.Current.LyricsEnabled;
        Assert.AreEqual(temporary, CultureInfo.CurrentUICulture);
        SettingsManager.Current.InterfaceLanguage = InterfaceLanguage.TraditionalChinese;
        Assert.AreEqual(LocalizationLanguage.TraditionalChinese, service.CurrentLanguage);
        var restored = SettingsManager.Current.Clone();
        restored.InterfaceLanguage = InterfaceLanguage.SimplifiedChinese;
        SettingsManager.Replace(restored, SettingsResetScope.All);
        Assert.AreEqual(LocalizationLanguage.SimplifiedChinese, service.CurrentLanguage);
        Assert.AreEqual(2, notifications);
    }

    [STATestMethod]
    public void Bug430_QueuedLanguageDoesNotOverwriteANewerSelectionOrSurviveDisposal()
    {
        using var checkpoint = new UiCultureCheckpoint();
        using var service = new LocalizationService();
        var ui = Dispatcher.CurrentDispatcher;
        service.Apply(InterfaceLanguage.English, ui);
        var changes = new List<InterfaceLanguage>();
        service.LanguageChanged += (_, _) =>
        {
            Assert.IsTrue(ui.CheckAccess());
            changes.Add(service.Setting);
        };

        void Enqueue(InterfaceLanguage choice) =>
            Assert.IsTrue(Task.Run(() => service.Apply(choice, ui)).Wait(TimeSpan.FromSeconds(5)));
        void Drain() => ui.Invoke(() => { }, DispatcherPriority.Background);

        Enqueue(InterfaceLanguage.SimplifiedChinese);
        service.Apply(InterfaceLanguage.TraditionalChinese, ui);
        Drain();
        Assert.AreEqual(InterfaceLanguage.TraditionalChinese, service.Setting);
        Enqueue(InterfaceLanguage.English);
        Drain();
        Assert.AreEqual(InterfaceLanguage.English, service.Setting);
        Enqueue(InterfaceLanguage.SimplifiedChinese);
        service.Dispose();
        Drain();
        CollectionAssert.AreEqual(new[] { InterfaceLanguage.TraditionalChinese, InterfaceLanguage.English }, changes);
    }

    [STATestMethod]
    public void Bug244_UnchangedMixedTitleUsesNewLanguageAfterDialogContextReturns()
    {
        using var checkpoint = new UiCultureCheckpoint();
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        using var localization = new LocalizationService();
        localization.Apply(InterfaceLanguage.English);
        const string title = "Melos · 聽見晚风 / 夕焼け";
        var capsule = new TaskBarMediaControl();
        capsule.UpdateSongInfo(MediaSnapshot.Disconnected with
        {
            IsConnected = true, Title = title, SourceId = "fixture", Duration = 30
        });

        void AssertMeasurement(string expected)
        {
            capsule.ApplyPrimaryLength(285);
            var key = (ITuple)typeof(TaskBarMediaControl)
                .GetField("_measuredMediaTextKey", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(capsule)!;
            StringAssert.Contains((string)key[0]!, title);
            Assert.AreEqual(expected, key[key.Length - 1]);
            Assert.AreEqual(expected, Translations.ActiveCulture.Name);
            Assert.IsTrue(Translations.ActiveCulture.IsReadOnly);
        }

        AssertMeasurement("en");
        // The reset confirmation changes the app language in its continuation. The caller
        // then resumes with the original execution context and its previous UI culture.
        ExecutionContext.Run(ExecutionContext.Capture()!, _ => localization.Apply(InterfaceLanguage.System), null);
        Assert.AreEqual("en", CultureInfo.CurrentUICulture.Name);
        AssertMeasurement("zh-Hans");
        localization.Apply(InterfaceLanguage.TraditionalChinese);
        AssertMeasurement("zh-Hant");
    }
}
