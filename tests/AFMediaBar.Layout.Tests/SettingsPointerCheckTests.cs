using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Resources;
using AFMediaBar.Views.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 检查遮挡的搜索入口与一次性结果，不读取当前桌面。/ Tests the manual check and its messages without inspecting the desktop.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SettingsPointerCheckTests
{
    private const string Prefix = "About.Row.ClickCheck.";

    [TestMethod]
    public void Bug300_ClickProblemsLeadToTheCheckAndDiagnosticsStillLeadsToLogs()
    {
        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
        {
            var entries = SettingsSearchIndex.Build(language);
            foreach (var query in new[] { "点不动", "点击无反应", "遮挡", "點不動", "點擊無反應", "遮擋",
                "blocked", "can't click", "can’t click", "cannot click",
                Translations.Get(Prefix + "Title", language), Translations.Get(Prefix + "Button", language) })
            {
                var hits = SettingsSearchPolicy.Search(query, entries);
                var first = hits.First();
                Assert.AreEqual(Prefix + "Title", first.TargetKey, $"{language} / {query}");
                Assert.AreEqual(SettingsPageKey.Application, first.Page);
                Assert.AreEqual(2, first.GroupIndex);
                Assert.AreEqual(1, hits.Count(hit => hit.Page == first.Page && hit.GroupIndex == first.GroupIndex));
            }

            foreach (var query in new[] { "诊断", "診斷", "diagnostics" })
                Assert.AreEqual("About.Row.LogFolder.Button", SettingsSearchPolicy.Search(query, entries).First().TargetKey, $"{language} / {query}");
        }
    }

    [TestMethod]
    public void Bug300_OnlyAnIdentifiedObstructionMayNameAnApplication()
    {
        const string name = "MockOverlay";
        Assert.AreEqual(Translations.Format(Prefix + "CoveredBy", name),
            ApplicationPage.PointerCheckMessage(new(TaskbarClickState.Covered, name)));
        foreach (var missing in new[] { null, "", "   " })
            Assert.AreEqual(Translations.Get(Prefix + "Covered"),
                ApplicationPage.PointerCheckMessage(new(TaskbarClickState.Covered, missing)));

        foreach (var state in new[] { TaskbarClickState.Clear, TaskbarClickState.NotVisible, TaskbarClickState.Inconclusive })
        {
            var message = ApplicationPage.PointerCheckMessage(new(state, name));
            Assert.AreEqual(Translations.Get(Prefix + state), message);
            Assert.IsFalse(message.Contains(name, StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void Bug434_ObstructionOffersAnOptionalLinkToTheTaskbarPosition()
    {
        var page = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/ApplicationPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var status = page.Descendants().Single(el => (string?)el.Attribute(x + "Name") == "PointerCheckStatus");
        var actions = status.ElementsAfterSelf().First();
        Assert.AreEqual("Collapsed", (string?)actions.Attribute("Visibility"));
        var link = actions.Elements().First();
        Assert.AreEqual("PointerPlacementButton", (string?)link.Attribute(x + "Name"));
        Assert.AreEqual("PointerPlacement_Click", (string?)link.Attribute("Click"));
        const string label = "DisplayModes.Width.ViewPlacement";
        Assert.AreEqual("{DynamicResource Loc." + label + "}", (string?)link.Attribute("Content"));
        Assert.AreEqual((string?)link.Attribute("Content"), (string?)link.Attribute("AutomationProperties.Name"));

        const string key = "DisplayModes.Placement.Row.Position.Title";
        var hit = SettingsSearchIndex.FindTarget(key, SettingsSearchMode.Taskbar);
        Assert.IsTrue(hit is { Page: SettingsPageKey.DisplayModes, Mode: SettingsSearchMode.Taskbar,
            GroupKey: "Common.Group.ScreenAndPlacement", TargetKey: key });
        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
        {
            Assert.AreNotEqual(label, Translations.Get(label, language));
            Assert.IsTrue(SettingsSearchIndex.Build(language).Any(entry => entry.Mode == SettingsSearchMode.Taskbar &&
                entry.Page == SettingsPageKey.DisplayModes && entry.TargetKey == key && entry.GroupKey == "Common.Group.ScreenAndPlacement"));
        }
    }

    [TestMethod]
    public void Bug439_ThePlayerFollowsPlacementInTheSameTemporaryActionGroup()
    {
        var page = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/ApplicationPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var placement = page.Descendants().Single(el => (string?)el.Attribute(x + "Name") == "PointerPlacementButton");
        var player = placement.ElementsAfterSelf().Single();
        Assert.AreEqual("PointerPlayerButton", (string?)player.Attribute(x + "Name"));
        Assert.AreEqual("PointerPlayer_Click", (string?)player.Attribute("Click"));
        const string key = Prefix + "ShowPlayer";
        Assert.AreEqual("{DynamicResource Loc." + key + "}", (string?)player.Attribute("Content"));
        Assert.AreEqual((string?)player.Attribute("Content"), (string?)player.Attribute("AutomationProperties.Name"));
        foreach (var language in new[] { LocalizationLanguage.SimplifiedChinese, LocalizationLanguage.TraditionalChinese, LocalizationLanguage.English })
            Assert.AreNotEqual(key, Translations.Get(key, language));
    }

    [TestMethod]
    public void Bug300_TheManualActionUsesAnAccessibleButtonAndInlineWrappingResult()
    {
        var page = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/ApplicationPage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var row = page.Descendants().Single(el => (string?)el.Attribute("Title") == "{DynamicResource Loc.About.Row.ClickCheck.Title}");
        var action = row.Elements().Single();
        Assert.AreEqual("CheckPointer_Click", (string?)action.Attribute("Click"));
        Assert.AreEqual("{DynamicResource Loc.About.Row.ClickCheck.Button}", (string?)action.Attribute("Content"));
        Assert.AreEqual((string?)action.Attribute("Content"), (string?)action.Attribute("AutomationProperties.Name"));
        Assert.AreEqual("{DynamicResource Loc.About.Row.ClickCheck.Help}", (string?)action.Attribute("AutomationProperties.HelpText"));
        var feedback = row.ElementsAfterSelf().First();
        Assert.AreEqual("PointerCheckStatus", (string?)feedback.Attribute(x + "Name"));
        Assert.AreEqual("{StaticResource ActionStatusStyle}", (string?)feedback.Attribute("Style"));
        var style = page.Descendants().Single(el => (string?)el.Attribute(x + "Key") == "ActionStatusStyle");
        Assert.IsTrue(style.Elements().Any(el => (string?)el.Attribute("Property") == "TextWrapping" && (string?)el.Attribute("Value") == "Wrap"));
        Assert.IsTrue(style.Elements().Any(el => (string?)el.Attribute("Property") == "AutomationProperties.LiveSetting" && (string?)el.Attribute("Value") == "Polite"));
    }
}
