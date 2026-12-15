using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using AFMediaBar.Classes.Interop;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 读取可见波点窗口中当前曲目的进度百分比。只做校时，不发送跳转，也不等待 UIA 完成。
/// Samples the visible Flutter playback slider for clock correction without controlling or waiting on the player.
/// </summary>
internal sealed class BodianProgressReader
{
    internal readonly record struct Reading(BodianWindowHandle Player, BodianTrackInfo Track,
        double Fraction, DateTimeOffset SampledAt);

    private Task<Reading?>? _pending;
    private DateTimeOffset _nextProbe;

    // Called from the single provider poll loop. One slow UIA request must not stall logging,
    // delay transport updates or cause additional probes to queue behind it.
    internal Reading? Poll(BodianWindowHandle player, BodianTrackInfo? track, DateTimeOffset now)
    {
        if (_pending is { IsCompleted: false }) return null;
        var ready = _pending?.Result;
        _pending = null;
        if (!player.IsVisible || player.IsMinimized || track is not { DurationSeconds: > 0 } ||
            string.IsNullOrWhiteSpace(track.Title)) return null;

        if (now >= _nextProbe || _nextProbe - now > TimeSpan.FromSeconds(2))
        {
            _nextProbe = now.AddSeconds(1.5);
            _pending = Task.Run(() => TryRead(player, track));
        }

        return ready is { } sample && sample.Player == player && sample.Track == track ? sample : null;
    }

    internal static Reading? TryRead(BodianWindowHandle player, BodianTrackInfo track)
    {
        bool Visible() => BackgroundPlayerWindow.Owns(player.Window, player.ProcessId) &&
            NativeMethods.IsWindowVisible(player.Window) && !NativeMethods.IsIconic(player.Window);
        try
        {
            if (!Visible()) return null;
            var root = AutomationElement.FromHandle(player.Window);
            var slider = root?.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider));
            if (root is null || slider is null || slider.Current.ProcessId != player.ProcessId ||
                slider.Current.IsOffscreen || !IsPlaybackRail(root.Current.BoundingRectangle, slider.Current.BoundingRectangle))
                return null;

            // 1.1.7 exposes the title and playback slider as siblings. Never use an unrelated
            // volume slider, a search result or a rail left over from a different track.
            var bar = TreeWalker.RawViewWalker.GetParent(slider);
            if (bar?.FindFirst(TreeScope.Children, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                    new PropertyCondition(AutomationElement.NameProperty, track.Title))) is null ||
                !slider.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
                pattern is not ValuePattern value || !TryReadFraction(value.Current.Value, out double fraction) ||
                !Visible()) return null;
            return new Reading(player, track, fraction, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A tray transition destroys the Flutter semantic tree.
            return null;
        }
    }

    internal static bool IsPlaybackRail(Rect window, Rect rail) =>
        window.Width > 0 && window.Height > 0 && rail.Height > 0 &&
        rail.Width >= window.Width * .75 && rail.Height <= window.Height * .1 &&
        rail.Top >= window.Top + window.Height * .85 && window.Contains(rail);

    internal static bool TryReadFraction(string? text, out double fraction)
    {
        fraction = 0;
        var value = text.AsSpan().Trim();
        if (value.Length < 2 || value[^1] != '%' ||
            !double.TryParse(value[..^1].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var percent) || !double.IsFinite(percent) || percent is < 0 or > 100) return false;
        fraction = percent / 100;
        return true;
    }
}
