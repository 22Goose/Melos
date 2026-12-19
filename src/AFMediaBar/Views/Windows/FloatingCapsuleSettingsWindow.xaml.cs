using System.Windows.Input;
using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Views.Windows;

internal partial class FloatingCapsuleSettingsWindow : Window
{
    private readonly Action<int, int> _preview;
    private readonly Action _dock;
    private readonly (int Width, int Opacity) _initial;
    private bool _closing;

    internal FloatingCapsuleSettingsWindow(bool dark, Action<int, int> preview, Action dock)
    {
        InitializeComponent();
        _preview = preview;
        _dock = dock;
        SettingsGlassPalette.ApplyWorkspace(Resources, dark ? Color.FromRgb(28, 29, 32) : Color.FromRgb(248, 248, 246),
            dark ? Colors.White : Colors.Black, dark, SystemParameters.HighContrast);

        var settings = SettingsManager.Current.TaskbarExperience;
        _initial = (settings.FloatingCapsuleWidth, settings.FloatingCapsuleOpacityPercent);
        WidthSlider.Maximum = TaskbarExperienceSettings.MaximumFloatingCapsuleWidth;
        WidthSlider.Minimum = TaskbarExperienceSettings.MinimumFloatingCapsuleWidth;
        OpacitySlider.Minimum = TaskbarExperienceSettings.MinimumFloatingCapsuleOpacityPercent;
        WidthSlider.Value = _initial.Width;
        OpacitySlider.Value = _initial.Opacity;
        WidthSlider.ValueChanged += Preview;
        OpacitySlider.ValueChanged += Preview;
    }

    internal void ShowNextTo(TrayIconBounds bounds)
    {
        Opacity = 0;
        Show();
        TaskbarPopupPlacement.PositionFlyout(this, Sheet, bounds, Width, double.PositiveInfinity, false, TaskbarEdge.Top);
        Opacity = 1;
        WidthSlider.Focus();
    }

    private void Preview(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        _preview((int)WidthSlider.Value, (int)OpacitySlider.Value);

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        WidthSlider.Value = TaskbarExperienceSettings.DefaultFloatingCapsuleWidth;
        OpacitySlider.Value = 100;
    }

    private void Dock_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _dock();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (!_closing && IsVisible) Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        WidthSlider.ValueChanged -= Preview;
        OpacitySlider.ValueChanged -= Preview;
        base.OnClosed(e);

        // Commit once. Moving the thumb should not relayout every taskbar on each tick.
        int width = (int)WidthSlider.Value, opacity = (int)OpacitySlider.Value;
        if ((width, opacity) == _initial) return;
        var current = SettingsManager.Current.TaskbarExperience;
        SettingsManager.SetTaskbarExperienceSettings(current with
        {
            FloatingCapsuleWidth = width,
            FloatingCapsuleOpacityPercent = opacity
        });
    }
}
