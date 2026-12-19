using System.Runtime.InteropServices;
using Accessibility;
using static AFMediaBar.Classes.Services.BackgroundPlayerWindow;
using static AFMediaBar.Classes.Services.NetEaseClientFavorite;

namespace AFMediaBar.Classes.Services;

internal static partial class NetEaseProgress
{
    private const int DialogRole = 18;
    private const int PromotionScanNodes = 96;

    // A non-modal pet tip can be visible at the same time. Only recognize the centered
    // two-button promotion. Never search for a generic close button across the player.
    internal static bool IsCenteredPromotion(int x, int y, int width, int height, int viewWidth, int viewHeight,
        int state, string name) =>
        (state & 0x100000) != 0 && (state & 0x18001) == 0 && name.Length == 0 &&
        width > 0 && height > 0 && width < viewWidth && height < viewHeight &&
        Math.Abs(2L * x + width - viewWidth) <= 6 && Math.Abs(2L * y + height - viewHeight) <= 6;

    internal static bool IsPromotionActionSet(IReadOnlyList<string> buttons) =>
        buttons is ["去体验", "close"] or ["close", "去体验"];

    private static IAccessible? PromotionClose(IAccessible dialog, int left, int top, int width, int height,
        List<IAccessible> acquired)
    {
        dialog.accLocation(out int x, out int y, out int w, out int h, 0);
        if (!IsCenteredPromotion(x - left, y - top, w, h, width, height,
            Convert.ToInt32(dialog.get_accState(0)), Name(dialog))) return null;

        var buttons = new List<string>(2);
        IAccessible? close = null;
        int count = 0;
        foreach (var node in Descendants(dialog, 10, CancellationToken.None, acquired))
        {
            if (++count > 48) return null;
            switch (Role(node))
            {
                case DialogRole when count == 1:
                case 20: // grouping
                case 40: // graphic
                case 41: // static text
                    break;
                case 43: // push button
                    string label = Name(node);
                    buttons.Add(label);
                    if (label == "close") close = node;
                    break;
                default: return null;
            }
        }
        if (close is null || !IsPromotionActionSet(buttons)) return null;
        close.accLocation(out int bx, out int by, out int bw, out int bh, 0);
        return bx >= x + w * .75 && by >= y && by <= y + h * .25 &&
            bw > 0 && bh > 0 && bx + bw <= x + w + 2 && by + bh <= y + h &&
            (Convert.ToInt32(close.get_accState(0)) & 0x18001) == 0 ? close : null;
    }

    // User explicitly selected "Dismiss promotion and seek". Re-read the active dialog
    // on this renderer. No cached COM objects, pointer clicks, Escape or window activation.
    private static bool DismissPromotion(nint renderer, Func<bool> ready)
    {
        var acquired = new List<IAccessible>();
        var previous = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(renderer));
        try
        {
            var iid = typeof(IAccessible).GUID;
            if (!ready() || AccessibleObjectFromWindow(renderer, unchecked((uint)-4), ref iid, out var doc) != 0 ||
                doc is null) return false;
            acquired.Add(doc);
            doc.accLocation(out int x, out int y, out int w, out int h, 0);
            foreach (var node in Descendants(doc, 18, CancellationToken.None, acquired).Take(PromotionScanNodes))
            {
                if (Role(node) != DialogRole) continue;
                var close = PromotionClose(node, x, y, w, h, acquired);
                if (close is null || !ready()) return false;
                close.accDoDefaultAction(0);
                return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or InvalidCastException or
            InvalidOperationException or NotSupportedException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            ReleaseAccessibles(acquired);
            if (previous != 0) SetThreadDpiAwarenessContext(previous);
        }
    }
}
