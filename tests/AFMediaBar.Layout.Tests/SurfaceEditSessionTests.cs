using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>验证设置窗口内每种卡片的撤销范围与生命周期。 / Tests one undo per surface during a settings session.</summary>
[TestClass]
[DoNotParallelize]
public sealed class SurfaceEditSessionTests
{
    private const SettingsResetScope Bar = SettingsResetScope.DisplayModes;
    private const SettingsResetScope Panel = SettingsResetScope.FullPanel;
    private const SettingsResetScope Desktop = SettingsResetScope.DesktopCard;
    private readonly SurfaceEditHistory _history = new();
    private readonly AppSettings _saved = SettingsManager.Current.Clone();
    private readonly AppSettings? _defaults = SettingsManager.UserDefaults;
    private static AppSettings Current => SettingsManager.Current;

    [TestInitialize]
    public void Initialize()
    {
        SettingsManager.SetUserDefaults(null);
        SettingsManager.Replace(new AppSettings());
        SettingsManager.SettingsChanged += Observe;
    }

    private void Observe(object? sender, SettingsChangedEventArgs e) => _history.ObserveExternalChange(e);

    [TestCleanup]
    public void Cleanup()
    {
        SettingsManager.SettingsChanged -= Observe;
        SettingsManager.SetUserDefaults(_defaults);
        SettingsManager.Replace(_saved);
    }

    private void SetGap(int gap) => _history.Edit(Bar, () =>
        Current.TaskbarExperience = Current.TaskbarExperience with { ComponentSpacingDip = gap });

    [TestMethod]
    public void Bug186_AppearanceAndSpectrumRoundTripsPreserveTheEditedCapsule()
    {
        double initial = Current.TaskbarExperience.ComponentSpacingDip;
        SetGap(23);
        _history.End();
        Current.TaskbarExperience = Current.TaskbarExperience with { MediaFontSizePercent = 115, SpectrumVisible = false };
        _history.End();
        Assert.IsTrue(_history.CanUndo(Bar));
        Assert.IsFalse(_history.CanUndo(Desktop));
        Assert.IsFalse(_history.CanUndo(Panel));
        _history.Undo(Panel);
        Assert.AreEqual(23d, Current.TaskbarExperience.ComponentSpacingDip);
        _history.Undo(Bar);
        Assert.AreEqual(initial, Current.TaskbarExperience.ComponentSpacingDip);
        Assert.AreEqual(115, Current.TaskbarExperience.MediaFontSizePercent);
        Assert.IsFalse(Current.TaskbarExperience.SpectrumVisible);
        Assert.IsFalse(_history.CanUndo(Bar));
    }

    [TestMethod]
    public void Bug186_EachSurfaceKeepsOnlyItsOwnLastEdit()
    {
        bool topmost = Current.DesktopCard.Topmost;
        bool stay = Current.FullPanelPresentation.StayOpen;
        SetGap(17);
        SetGap(23);
        _history.Edit(Panel, () => Current.FullPanelPresentation = Current.FullPanelPresentation with { StayOpen = !stay });
        _history.Edit(Desktop, () => Current.DesktopCard = Current.DesktopCard with { Topmost = !topmost });
        _history.Undo(Panel);
        Assert.AreEqual(stay, Current.FullPanelPresentation.StayOpen);
        Assert.IsFalse(_history.CanUndo(Panel));
        Assert.AreEqual(!topmost, Current.DesktopCard.Topmost);
        Assert.AreEqual(23d, Current.TaskbarExperience.ComponentSpacingDip);
        _history.Undo(Bar);
        Assert.AreEqual(17d, Current.TaskbarExperience.ComponentSpacingDip);
        Assert.IsFalse(_history.CanUndo(Bar));
        Assert.IsTrue(_history.CanUndo(Desktop));
        _history.Undo(Desktop);
        Assert.AreEqual(topmost, Current.DesktopCard.Topmost);
    }

    [TestMethod]
    public void Bug186_AnExternalChangeCannotResurrectAnOldSnapshot()
    {
        SetGap(23);
        _history.Edit(Desktop, () => Current.DesktopCard = Current.DesktopCard with { IsOpen = !Current.DesktopCard.IsOpen });
        Current.TaskbarExperience = Current.TaskbarExperience with { ComponentSpacingDip = 19 };
        Current.TaskbarExperience = Current.TaskbarExperience with { ComponentSpacingDip = 23 };
        Assert.IsFalse(_history.CanUndo(Bar));
        _history.Undo(Bar);
        Assert.AreEqual(23d, Current.TaskbarExperience.ComponentSpacingDip);
        Assert.IsTrue(_history.CanUndo(Desktop));
        SettingsManager.ResetAll();
        Assert.IsFalse(_history.CanUndo(Desktop), "A global reset preserves live open state but ends editing.");
    }

    [TestMethod]
    public void Bug186_AnApprovedResetIsReversibleWhileExternalResetsInvalidateHistory()
    {
        SetGap(23);
        _history.Edit(Desktop, () => Current.DesktopCard = Current.DesktopCard with { Topmost = !Current.DesktopCard.Topmost });
        Assert.IsTrue(_history.Reset(new SurfaceResetPlan(Bar)));
        Assert.AreEqual(TaskbarExperienceSettings.Default.ComponentSpacingDip, Current.TaskbarExperience.ComponentSpacingDip);
        _history.End();
        _history.Undo(Bar);
        Assert.AreEqual(23d, Current.TaskbarExperience.ComponentSpacingDip);
        Assert.IsTrue(_history.CanUndo(Desktop));
        SetGap(25);
        SettingsManager.ResetDisplayModes();
        Assert.IsFalse(_history.CanUndo(Bar));
        Assert.IsTrue(_history.CanUndo(Desktop));
        SettingsManager.Replace(Current.Clone());
        Assert.IsFalse(_history.CanUndo(Desktop));
    }

    [TestMethod]
    public void Bug186_LayoutResetCannotBeOverriddenByAnEarlierOrientationEdit()
    {
        var original = Current.LayoutOrientationMode;
        Current.LayoutOrientationMode = original == LayoutOrientationMode.Vertical
            ? LayoutOrientationMode.Horizontal : LayoutOrientationMode.Vertical;
        _history.Edit(Bar, () => Current.LayoutOrientationMode = original);
        _history.Edit(Desktop, () => Current.DesktopCard = Current.DesktopCard with { Topmost = !Current.DesktopCard.Topmost });
        Assert.IsTrue(_history.CanUndo(Bar));
        SettingsManager.ResetLayout();
        Assert.IsFalse(_history.CanUndo(Bar));
        Assert.IsTrue(_history.CanUndo(Desktop));
        _history.Undo(Bar);
        Assert.AreEqual(original, Current.LayoutOrientationMode);
    }

    [TestMethod]
    public void Bug186_AnUnrelatedWriteDoesNotSplitADragAndCloseEndsAllHistory()
    {
        _history.Edit(Panel, () => Current.FullPanelPresentation = Current.FullPanelPresentation with
            { StayOpen = !Current.FullPanelPresentation.StayOpen });
        double original = Current.TaskbarExperience.ComponentSpacingDip;
        _history.Begin(Bar);
        SetGap(15);
        SettingsManager.SetLyricTimingOffset("sample", 4);
        SetGap(24);
        _history.End();
        _history.Undo(Bar);
        Assert.AreEqual(original, Current.TaskbarExperience.ComponentSpacingDip);
        Assert.AreEqual(4, SettingsManager.GetLyricTimingOffset("sample"));
        Assert.IsTrue(_history.CanUndo(Panel));
        SetGap(22);
        _history.Clear();
        Assert.IsFalse(_history.CanUndo(Bar));
        Assert.IsFalse(_history.CanUndo(Panel));
    }

    [TestMethod]
    public void Bug186_WindowOwnsHistoryBeyondPageUnload()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views");
        string page = File.ReadAllText(Path.Combine(root, "Pages/DisplayModesPage.xaml.cs"));
        string window = File.ReadAllText(Path.Combine(root, "Windows/SettingsWindow.xaml.cs"));
        StringAssert.Contains(page, "TrackSurfaceEdits(History)");
        Assert.IsFalse(page.Contains("History.Clear()", StringComparison.Ordinal));
        StringAssert.Contains(window, "_surfaceEdits?.ObserveExternalChange(e)");
        StringAssert.Contains(window.Split("private void OnSettingsClosed(")[1].Split("private void OnUpdateStateChanged(")[0],
            "_surfaceEdits?.Clear()");
    }
}
