using System.Collections.ObjectModel;
using System.Xml.Linq;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Services.Lyrics;
using AFMediaBar.Classes.Settings;
using AFMediaBar.ViewModels.Pages;
using CommunityToolkit.Mvvm.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证歌词页排序与分享链接交互。 / Verify ordering and share-link interactions on the Lyrics page.</summary>
[TestClass]
public sealed class LyricsPageInteractionTests
{
    private static string PagePath => Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Pages/LyricsPage.xaml");

    [TestMethod]
    public void Bug364_ShareInputPrecedesItsActionInKeyboardAndVisualOrder()
    {
        var doc = XDocument.Load(PagePath);
        var name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        var link = doc.Descendants().Single(x => (string?)x.Attribute(name) == "SodaShareLink");
        var button = doc.Descendants().Single(x => (string?)x.Attribute(name) == "SodaShareButton");
        Assert.IsTrue(XNode.DocumentOrderComparer.Compare(link, button) < 0);
        Assert.AreSame(link.Parent!.Parent, button.Parent);
        Assert.AreEqual("1", (string?)button.Attribute("Grid.Column"));
        foreach (var control in new[] { link, button })
        {
            Assert.IsNull(control.Attribute("TabIndex"));
            Assert.AreNotEqual("False", (string?)control.Attribute("IsTabStop"));
        }
    }

    [TestMethod]
    public void Bug166_OrderButtonsTrackTheCurrentRowsAndReset()
    {
        SettingsManager.ResetAll();
        try
        {
            using var localization = new LocalizationService();
            var vm = new LyricsViewModel(localization);
            VerifyMoves(vm.SourceEntries, vm.MoveSourceUpCommand, vm.MoveSourceDownCommand, vm.ResetSourceOrderCommand);
            VerifyMoves(vm.SecondaryLineEntries, vm.MoveSecondaryLineUpCommand, vm.MoveSecondaryLineDownCommand, vm.ResetSecondaryLineOrderCommand);
            var previous = vm.SourceEntries[0];
            SettingsManager.SetLyricsSourceSettings(new LyricsSourceSettings([LyricsSourceCatalog.Kugou]));
            Assert.IsFalse(vm.MoveSourceDownCommand.CanExecute(previous));
            Assert.IsFalse(vm.MoveSourceUpCommand.CanExecute(vm.SourceEntries[0]));
            Assert.IsTrue(vm.MoveSourceDownCommand.CanExecute(vm.SourceEntries[0]));
            vm.NewSeparatorText = "  ";
            Assert.IsFalse(vm.AddSeparatorCommand.CanExecute(null));
            vm.NewSeparatorText = "feat.";
            Assert.IsTrue(vm.AddSeparatorCommand.CanExecute(null));
            vm.AddSeparatorCommand.Execute(null);
            Assert.IsFalse(vm.AddSeparatorCommand.CanExecute(null));
        }
        finally
        {
            SettingsManager.ResetAll();
        }
    }

    private static void VerifyMoves<T>(ObservableCollection<T> rows, IRelayCommand<T?> up,
        IRelayCommand<T?> down, IRelayCommand reset) where T : class
    {
        int upEvents = 0, downEvents = 0;
        up.CanExecuteChanged += (_, _) => upEvents++;
        down.CanExecuteChanged += (_, _) => downEvents++;
        void Verify()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.AreEqual(i > 0, up.CanExecute(rows[i]));
                Assert.AreEqual(i + 1 < rows.Count, down.CanExecute(rows[i]));
            }
        }
        Verify();
        Assert.IsFalse(down.CanExecute(null));
        var first = rows[0];
        up.Execute(first);
        Assert.AreSame(first, rows[0]);
        for (int i = 1; i < rows.Count; i++)
        {
            down.Execute(first);
            Assert.AreSame(first, rows[i]);
            Verify();
        }
        Assert.IsTrue(upEvents > 0 && downEvents > 0);
        upEvents = downEvents = 0;
        reset.Execute(null);
        Assert.AreSame(first, rows[0]);
        Assert.IsTrue(upEvents > 0 && downEvents > 0);
        Verify();
    }

    [TestMethod]
    public void Bug166_OrderActionsIdentifyTheOperationAndItsRow()
    {
        var buttons = XDocument.Load(PagePath).Descendants()
            .Where(x => x.Attribute("Command")?.Value.Contains(".Move", StringComparison.Ordinal) == true).ToArray();
        Assert.AreEqual(4, buttons.Length);
        foreach (var button in buttons)
        {
            Assert.AreEqual(button.Attribute("ToolTip")!.Value, button.Attribute("AutomationProperties.Name")?.Value);
            Assert.AreEqual("{Binding DisplayName}", button.Attribute("AutomationProperties.HelpText")?.Value);
        }
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Bug167_EditInvalidatesLateResultsWithOrWithoutResubmission(bool resubmit)
    {
        var link = XDocument.Load(PagePath).Descendants().Single(x =>
            (string?)x.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == "SodaShareLink");
        Assert.AreEqual("SodaShareLink_TextChanged", link.Attribute("TextChanged")?.Value);
        string code = File.ReadAllText(PagePath + ".cs");
        StringAssert.Contains(code, "SodaShareLink_TextChanged(object sender, TextChangedEventArgs e) => ResetShareLookup()");
        var reset = code.Split("private void ResetShareLookup()")[1].Split('}')[0];
        StringAssert.Contains(reset, "_shareLookupScope.CancelAll()");
        StringAssert.Contains(reset, "SodaShareStatus?.ClearValue(TextBlock.TextProperty)");
        StringAssert.Contains(code, "SodaShareStatus.SetResourceReference");

        using var scope = new ShareLookupCancellationScope();
        var oldResponse = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? applied = null;
        async Task CompleteAsync(Task<string> response)
        {
            var (token, sequence) = scope.BeginNext();
            try
            {
                // This provider can return even after cancellation.
                string result = await response;
                if (!token.IsCancellationRequested && scope.IsCurrent(sequence))
                    applied = result;
            }
            finally
            {
                scope.Complete(sequence);
            }
        }
        var old = CompleteAsync(oldResponse.Task);
        scope.CancelAll();
        if (resubmit)
            await CompleteAsync(Task.FromResult("new"));
        oldResponse.SetResult("old");
        await old;
        Assert.AreEqual(resubmit ? "new" : null, applied);
    }
}
