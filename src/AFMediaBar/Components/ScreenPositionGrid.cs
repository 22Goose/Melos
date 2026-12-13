using System.Windows.Controls;
using System.Windows.Input;

namespace AFMediaBar.Components;

/// <summary>方向键沿屏幕上的行和列选择位置，边缘不跳行。 / Moves a radio selection spatially without wrapping at screen edges.</summary>
public sealed class ScreenPositionGrid : Grid
{
    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not RadioButton from ||
            e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down))
            return;

        e.Handled = true;
        if (Neighbor(from, e.Key) is { IsEnabled: true, IsVisible: true } next && next.Focus())
            next.SetCurrentValue(RadioButton.IsCheckedProperty, true);
    }

    internal RadioButton? Neighbor(RadioButton from, Key direction)
    {
        int column = GetColumn(from) + (direction switch { Key.Left => -1, Key.Right => 1, _ => 0 });
        int row = GetRow(from) + (direction switch { Key.Up => -1, Key.Down => 1, _ => 0 });
        return Children.OfType<RadioButton>().FirstOrDefault(button =>
            button != from && GetRow(button) == row && GetColumn(button) == column);
    }
}
