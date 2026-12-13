using System.Windows;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 设置先按首选尺寸居中，再按工作区限制实际大小时，标题栏必须可操作。
/// Keeps Settings reachable when Windows centers the preferred size before WPF caps the final size.
/// </summary>
[TestClass]
public sealed class SettingsWorkAreaTests
{
    [DataTestMethod]
    [DataRow(0, 0, 800, 560, -20, -40, 800, 560, 0, 0)]
    [DataRow(0, 0, 800, 560, 300, 110, 800, 560, 0, 0)]
    [DataRow(48, 0, 752, 600, 20, -20, 752, 600, 48, 0)]
    [DataRow(0, 40, 800, 560, -20, 0, 800, 560, 0, 40)]
    [DataRow(-1080, -320, 1080, 1872, -1240, -360, 1080, 1120, -1080, -320)]
    [DataRow(-1920, 80, 1920, 1040, -1800, 260, 840, 640, -1800, 260)]
    [DataRow(1920, -800, 1280, 720, 2370, -400, 840, 640, 2360, -720)]
    [DataRow(0, 0, 1024, 728, 92, 44, 840, 640, 92, 44)]
    [DataRow(0, 0, 800, 560, -20, -40, 840, 640, 0, 0)]
    public void Bug314_OriginUsesFinalPixelBoundsAndTheCurrentWorkArea(
        int x, int y, int width, int height, int left, int top, int w, int h, int targetX, int targetY)
    {
        var window = new NativeMethods.RECT { Left = left, Top = top, Right = left + w, Bottom = top + h };
        var work = new Rect(x, y, width, height);
        var result = SettingsWindow.FitOrigin(window, work);
        Assert.AreEqual((targetX, targetY), result);

        window = new NativeMethods.RECT { Left = result.X, Top = result.Y, Right = result.X + w, Bottom = result.Y + h };
        Assert.AreEqual(result, SettingsWindow.FitOrigin(window, work));
    }
}
