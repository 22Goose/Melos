using System.Reflection;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class TaskbarLayoutLifetimeTests
{
    [STATestMethod]
    public void Bug221_DiscardQueuedLayoutIfItsNativeTargetWasDestroyed()
    {
        using var source = new HwndSource(new HwndSourceParameters("Layout lifetime")
        {
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080,
            PositionX = -24000, PositionY = -24000, Width = 320, Height = 40
        });
        source.RootVisual = new Border();
        Assert.IsTrue(TaskbarWindow.CanEnterWindowLayout(false, source));
        Assert.IsFalse(TaskbarWindow.CanEnterWindowLayout(true, source));
        Assert.IsFalse(TaskbarWindow.CanEnterWindowLayout(false, null));

        // Do not invoke Window's base layout on a dead target in the test runner. It
        // terminates the whole process via FailFast, which cannot be caught.
        var lateFrame = Dispatcher.CurrentDispatcher.InvokeAsync(
            () => TaskbarWindow.CanEnterWindowLayout(false, source), DispatcherPriority.Render);
        source.Dispose();
        Assert.IsTrue(source.IsDisposed);
        lateFrame.Wait(TimeSpan.FromSeconds(3));
        Assert.AreEqual(DispatcherOperationStatus.Completed, lateFrame.Status);
        Assert.IsFalse(lateFrame.Result);
    }

    [TestMethod]
    [DataRow("MeasureOverride")]
    [DataRow("ArrangeOverride")]
    public void Bug221_BothLayoutPassesInterceptTheWindowInvariant(string name)
    {
        var method = typeof(TaskbarWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(method);
        Assert.AreEqual(typeof(TaskbarWindow), method.DeclaringType);
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../src/AFMediaBar/Views/Windows/TaskbarWindow.xaml.cs");
        StringAssert.Contains(File.ReadAllText(path), $"HasLiveLayoutTarget ? base.{name}(");
    }
}
