using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Models.Layout;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>
/// 重放快照和尺寸时同步胶囊前景与竖栏入口。
/// Keep capsule ink and the vertical entry in sync when replaying snapshots and sizes.
/// </summary>
[TestClass, DoNotParallelize]
public sealed class CapsuleRestorationTests
{
    private static MediaSnapshot Track => MediaSnapshot.Disconnected with
    {
        IsConnected = true, IsPlaying = true, Title = "Luna", Artist = "Noa",
        SourceId = "local.fixture", Duration = 180
    };

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ReplayedCoverlessTrackUsesTheCurrentSurfaceEvenWithAnUnchangedSample(bool darkTaskbar)
    {
        if (SystemParameters.HighContrast)
            Assert.Inconclusive("High contrast uses the system's text brush.");

        var original = SettingsManager.Current;
        try
        {
            var settings = new AppSettings();
            settings.Appearance = settings.Appearance with { PlayerForegroundMode = PlayerForegroundMode.Automatic };
            settings.TaskbarExperience = settings.TaskbarExperience with
            {
                CapsuleBackgroundMode = CapsuleBackgroundMode.SolidColor,
                CapsuleSolidColor = darkTaskbar ? "#EEEEEE" : "#171717",
                CapsuleSolidOpacityPercent = 86,
                OutputDeviceVisible = true,
                IdleComponents = [TaskbarRestComponent.Artwork, TaskbarRestComponent.OutputDevice]
            };
            SettingsManager.Current = settings;
            var bar = new TaskBarMediaControl();
            var title = (TextBlock)bar.FindName("SongTitle");
            var device = (TextBlock)bar.FindName("TaskbarOutputDeviceGlyph");
            var sample = new PlayerForegroundDecision(darkTaskbar, false)
            {
                ExposedBackground = CapsuleContrastPolicy.ReferenceTaskbar(darkTaskbar)
            };
            Color standby = darkTaskbar ? Colors.White : CapsuleContrastPolicy.DarkText;
            Color solid = darkTaskbar ? CapsuleContrastPolicy.DarkText : Colors.White;
            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Horizontal);
            bar.UpdateSongInfo(MediaSnapshot.Disconnected);
            bar.ApplyAdaptiveForegroundDecision(sample);
            Assert.AreEqual(standby, ((SolidColorBrush)device.Foreground).Color);

            // 重启显示时宿主只重放快照，桌面采样可以保持不变。
            // On re-enable the host only replays the snapshot. The desktop sample can stay unchanged.
            bar.UpdateSongInfo(Track);
            bar.ApplyAdaptiveForegroundDecision(sample);
            Assert.AreEqual(solid, ((SolidColorBrush)title.Foreground).Color);
            Assert.AreEqual(solid, ((SolidColorBrush)device.Foreground).Color);

            bar.UpdateSongInfo(MediaSnapshot.Disconnected);
            bar.ApplyAdaptiveForegroundDecision(sample);
            Assert.AreEqual(standby, ((SolidColorBrush)device.Foreground).Color);
        }
        finally
        {
            SettingsManager.Current = original;
        }
    }

    [STATestMethod]
    [DataRow(true, true)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public void VerticalHandleTracksAvailableSpaceAndEntrySettings(bool fullLayer, bool entry)
    {
        var original = SettingsManager.Current;
        try
        {
            SettingsManager.Current = new AppSettings
            {
                TaskbarExperience = TaskbarExperienceSettings.Default with
                {
                    FullLayerEnabled = fullLayer, FullPanelEntryVisible = entry, RestProgressVisible = true
                }
            };
            var bar = new TaskBarMediaControl();
            var host = new Border { Width = 80, Child = bar };
            var text = (FrameworkElement)bar.FindName("SongInfoStackPanel");
            var handle = (Button)bar.FindName("TaskbarDirectFullPanelHandle");
            double requestedHeight = 0;
            bar.DesiredSizeChanged += (_, e) => requestedHeight = e.Request.Height;

            void Fit(double height, bool expanded)
            {
                bar.ApplyPrimaryLength(height);
                host.Height = height;
                host.Measure(new Size(80, height));
                host.Arrange(new Rect(0, 0, 80, height));
                host.UpdateLayout();
                Assert.AreEqual(expanded ? Visibility.Visible : Visibility.Collapsed, text.Visibility);
                bool available = expanded && fullLayer && entry;
                Assert.AreEqual(available ? Visibility.Visible : Visibility.Collapsed, handle.Visibility);
                Assert.AreEqual(available, handle.IsHitTestVisible);
            }

            bar.ApplyLayout(WindowMode.Taskbar, LayoutOrientation.Vertical, 100, 100);
            bar.UpdateSongInfo(MediaSnapshot.Disconnected);
            Fit(80, false);
            bar.UpdateSongInfo(Track);
            double expandedHeight = requestedHeight;
            Assert.IsTrue(expandedHeight > 90, $"Requested height {expandedHeight}.");
            Fit(expandedHeight, true);
            Fit(64, false);
            Fit(expandedHeight, true);
        }
        finally
        {
            SettingsManager.Current = original;
        }
    }
}
