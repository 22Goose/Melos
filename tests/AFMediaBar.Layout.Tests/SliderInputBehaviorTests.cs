using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AFMediaBar.Components;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>设置滑杆的按键与长按生命周期。 / Arrow input and hold lifetime on settings sliders.</summary>
[TestClass]
[DoNotParallelize]
public sealed class SliderInputBehaviorTests
{
    private sealed class Source : PresentationSource
    {
        public override Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    private static readonly DependencyProperty Hold = (DependencyProperty)typeof(SliderInputBehavior)
        .GetField("HoldProperty", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static DispatcherTimer? Timer(object? hold) =>
        (DispatcherTimer?)hold?.GetType().GetProperty("Timer")!.GetValue(hold);

    private static Slider Create()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10, SmallChange = 1, Value = 5 };
        SliderInputBehavior.SetIsEnabled(slider, true);
        return slider;
    }

    private static void Arrow(Slider slider, Key key, bool up = false, bool repeat = false)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, new Source(), 0, key)
        {
            RoutedEvent = up ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent
        };
        if (repeat) typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(args, [true]);
        slider.RaiseEvent(args);
        if (!up) Assert.IsTrue(args.Handled);
    }

    [STATestMethod]
    [DataRow(305d)]
    [DataRow(1428d)]
    [DataRow(4096d)]
    public void Bug441_PreciseWidthTapSurvivesAvailableRangeChanges(double largerMaximum)
    {
        var slider = Create();
        try
        {
            slider.Maximum = 256;
            slider.Minimum = 160;
            slider.IsSnapToTickEnabled = true;
            slider.TickFrequency = 1;
            slider.Value = 196;
            Arrow(slider, Key.Left);
            Arrow(slider, Key.Left, up: true);
            Assert.AreEqual(195d, slider.Value);
            slider.Maximum = largerMaximum;
            Arrow(slider, Key.Right);
            Arrow(slider, Key.Right, up: true);
            Assert.AreEqual(196d, slider.Value);
            Arrow(slider, Key.Left);
            Arrow(slider, Key.Left, up: true);
            Assert.AreEqual(195d, slider.Value);

            // A slider without a local single-tick override retains its existing coarse steps.
            slider.ClearValue(Slider.SmallChangeProperty);
            Arrow(slider, Key.Right);
            Arrow(slider, Key.Right, up: true);
            Assert.IsTrue(slider.Value > 196);
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug442_OnlyARealHoldStartsRepeatingAfterTheInitialDelay(bool precise)
    {
        var slider = Create();
        try
        {
            slider.IsSnapToTickEnabled = precise;
            slider.TickFrequency = 1;
            Arrow(slider, Key.Right);
            var first = Timer(slider.GetValue(Hold))!;
            Assert.AreEqual(SliderAdjustmentPolicy.AccelerationStartDelay, first.Interval);
            Arrow(slider, Key.Right, repeat: true);
            Assert.AreEqual(6d, slider.Value);
            Arrow(slider, Key.Right, up: true);
            Assert.IsFalse(first.IsEnabled);
            Arrow(slider, Key.Left);
            var current = Timer(slider.GetValue(Hold))!;
            Assert.AreEqual(SliderAdjustmentPolicy.AccelerationStartDelay, current.Interval);
            NextTick(current);
            Assert.AreEqual(SliderAdjustmentPolicy.RepeatInterval, current.Interval);
            Assert.IsTrue(slider.Value < 5);
            Arrow(slider, Key.Left, up: true);
            Assert.IsFalse(current.IsEnabled);
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }

    private static void NextTick(DispatcherTimer timer)
    {
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(3) };
        bool ticked = false;
        void Complete(object? sender, EventArgs e) { ticked = true; frame.Continue = false; }
        void Expire(object? sender, EventArgs e) => frame.Continue = false;
        timer.Tick += Complete;
        timeout.Tick += Expire;
        try
        {
            timeout.Start();
            Dispatcher.PushFrame(frame);
            Assert.IsTrue(ticked);
        }
        finally
        {
            timeout.Stop();
            timeout.Tick -= Expire;
            timer.Tick -= Complete;
        }
    }

    [STATestMethod]
    [DataRow("focus")]
    [DataRow("unload")]
    [DataRow("detach")]
    [DataRow("release")]
    [DataRow("reverse")]
    public void FirstStepCanCancelOrReplaceTheHoldWithoutLeavingAnOrphanTimer(string interrupt)
    {
        var slider = Create();
        object? first = null;
        slider.ValueChanged += (_, _) =>
        {
            if (first is not null) return;
            first = slider.GetValue(Hold);
            switch (interrupt)
            {
                case "focus":
                    slider.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, slider, null)
                        { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                    break;
                case "unload": slider.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); break;
                case "detach": SliderInputBehavior.SetIsEnabled(slider, false); break;
                case "release": Arrow(slider, Key.Right, up: true); break;
                case "reverse": Arrow(slider, Key.Left); break;
            }
        };

        try
        {
            Arrow(slider, Key.Right);
            Assert.IsNotNull(first);
            Assert.IsFalse(Timer(first)?.IsEnabled == true, "Cancelled hold started a detached timer.");
            if (interrupt == "reverse")
            {
                Assert.AreEqual(5d, slider.Value);
                Assert.IsTrue(Timer(slider.GetValue(Hold))?.IsEnabled);
            }
            else
            {
                Assert.AreEqual(6d, slider.Value);
                Assert.IsNull(slider.GetValue(Hold));
            }
        }
        finally
        {
            Timer(first)?.Stop();
            SliderInputBehavior.SetIsEnabled(slider, false);
        }
    }

    [STATestMethod]
    [DataRow(Key.Right, Key.Left)]
    [DataRow(Key.Left, Key.Right)]
    public void ReleasingThePreviousArrowKeepsTheNewDirectionRunning(Key first, Key second)
    {
        var slider = Create();
        try
        {
            Arrow(slider, first);
            var previous = Timer(slider.GetValue(Hold))!;
            Arrow(slider, second);
            var current = Timer(slider.GetValue(Hold))!;
            Assert.IsFalse(previous.IsEnabled);
            Assert.AreEqual(5d, slider.Value);
            Arrow(slider, first, up: true);
            Assert.IsTrue(current.IsEnabled, "The old release cancelled the new hold.");
            NextTick(current);
            Assert.IsTrue(second == Key.Left ? slider.Value < 5 : slider.Value > 5);
            Arrow(slider, second, up: true);
            Assert.IsFalse(current.IsEnabled);
            Assert.IsNull(slider.GetValue(Hold));
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }

    [STATestMethod]
    public void ARepeatCannotStealTheNewDirectionOrRestartACancelledHold()
    {
        var slider = Create();
        try
        {
            Arrow(slider, Key.Right);
            Arrow(slider, Key.Right, repeat: true);
            Assert.AreEqual(6d, slider.Value);
            Arrow(slider, Key.Left);
            var current = Timer(slider.GetValue(Hold))!;
            Arrow(slider, Key.Right, repeat: true);
            Assert.AreEqual(5d, slider.Value);
            Assert.IsTrue(current.IsEnabled);
            Arrow(slider, Key.Left, up: true);
            Arrow(slider, Key.Right, repeat: true);
            Assert.AreEqual(5d, slider.Value);
            Assert.IsNull(slider.GetValue(Hold));
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }

    [STATestMethod]
    public void AltPressedAfterAnArrowDoesNotHideItsRelease()
    {
        var slider = Create();
        try
        {
            Arrow(slider, Key.Right);
            var timer = Timer(slider.GetValue(Hold))!;
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, new Source(), 0, Key.Right)
                { RoutedEvent = Keyboard.PreviewKeyUpEvent };
            typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(args, null);
            Assert.AreEqual(Key.System, args.Key);
            Assert.AreEqual(Key.Right, args.SystemKey);
            slider.RaiseEvent(args);
            Assert.IsFalse(timer.IsEnabled);
            Assert.IsNull(slider.GetValue(Hold));
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }

    [STATestMethod]
    [DataRow(0, Key.Left)]
    [DataRow(1, Key.Left)]
    [DataRow(9, Key.Right)]
    [DataRow(10, Key.Right)]
    public void HoldingAgainstABoundDoesNotArmAnIdleTimer(int value, Key key)
    {
        var slider = Create();
        try
        {
            slider.Value = value;
            Arrow(slider, key);
            Assert.AreEqual(key == Key.Left ? 0d : 10d, slider.Value);
            Assert.IsNull(slider.GetValue(Hold));
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }

    [STATestMethod]
    [DataRow("limit")]
    [DataRow("unload")]
    [DataRow("reverse")]
    public void RepeatingStopsAtTheBoundAndSurvivesReentrantCancellation(string action)
    {
        var slider = Create();
        try
        {
            slider.Value = 8;
            Arrow(slider, Key.Right);
            var timer = Timer(slider.GetValue(Hold))!;
            slider.ValueChanged += (_, _) =>
            {
                if (slider.Value < 10) return;
                if (action == "unload") slider.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                if (action == "reverse") Arrow(slider, Key.Left);
            };
            NextTick(timer);
            Assert.IsFalse(timer.IsEnabled);
            Assert.AreEqual(action == "reverse" ? 9d : 10d, slider.Value);
            if (action == "reverse") Assert.IsTrue(Timer(slider.GetValue(Hold))?.IsEnabled);
            else Assert.IsNull(slider.GetValue(Hold));
        }
        finally { SliderInputBehavior.SetIsEnabled(slider, false); }
    }
}
