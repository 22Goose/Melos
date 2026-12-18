using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AFMediaBar.Components;

/// <summary>
/// 歌词滚动时由固定外框裁剪，避免文字的布局裁剪随字形一起左移而吃掉句尾。
/// Let the stationary lyric border clip the moving text. A local layout clip
/// would move with the glyphs and hide the last part of the final character.
/// </summary>
public sealed class MarqueeLyricText : TextBlock
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) =>
        TextTrimming == TextTrimming.None && !ClipToBounds ? null : base.GetLayoutClip(layoutSlotSize);
}
