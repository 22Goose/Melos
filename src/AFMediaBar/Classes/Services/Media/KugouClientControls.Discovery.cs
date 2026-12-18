using Accessibility;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services;

internal static partial class KugouClientControls
{
    internal sealed record Track(string Title, string Artist, bool Playing, bool Previous, bool Next);

    internal static bool TryReadCaptionTrack(string caption, out string title, out string artist)
    {
        title = artist = string.Empty;
        if (!TryExtractDirectCaptionBody(caption, out var body) &&
            !TryExtractRotatedCaptionBody(caption, out body)) return false;
        if (body is "桌面歌词" or "酷狗音乐" or "酷狗概念版" or "消息中心" or "播放列表" ||
            MarqueeSuffixRegex.IsMatch(body)) return false;

        // The desktop player scrolls "Artist - Title - 酷狗音乐 ". Hyphens inside
        // an artist or title are not field separators.
        var separator = CaptionSeparatorRegex.Match(body);
        if (separator.Success)
        {
            artist = body[..separator.Index].Trim();
            title = body[(separator.Index + separator.Length)..].Trim();
        }
        else title = body;
        return title.Length > 0;
    }

    internal static async Task<(Track? Track, bool Busy)> DiscoverAsync(CancellationToken token)
    {
        if (!Access.Wait(0, token)) return (null, true);
        try
        {
            return (await Task.Run(() => InspectTransport(null, null, token, null), token).ConfigureAwait(false), false);
        }
        finally { Access.Release(); }
    }

    internal static async Task<bool> InvokeAsync(MediaTransportCommand command, MediaSnapshot expected,
        Func<bool> current, CancellationToken token)
    {
        if (!await Access.WaitAsync(TimeSpan.FromMilliseconds(800), token).ConfigureAwait(false)) return false;
        try
        {
            return await Task.Run(() => current() && InspectTransport(expected, command, token, current) is not null,
                token).ConfigureAwait(false);
        }
        finally { Access.Release(); }
    }

    // KuGou 20 hides the track label in the expanded lyrics view. The window caption
    // is still checked before and after the footer scan, including on transport requests.
    internal static bool IsDetailFooter(string artist, bool expanded, string? clock, bool ambiguous) =>
        expanded && !ambiguous && !string.IsNullOrWhiteSpace(artist) && clock is not null &&
        TryReadClock(clock, out _, out var duration) && duration > 0;

    private static Track? InspectTransport(MediaSnapshot? expected, MediaTransportCommand? command,
        CancellationToken token, Func<bool>? current)
    {
        var (window, pid) = FindWindow(expected);
        if (window == 0 || !TryReadCaptionTrack(ReadCaption(window), out var title, out var artist)) return null;
        var acquired = new List<IAccessible>();
        try
        {
            if (OpenAccessibility(window, acquired) is not { } root ||
                FindFooter(root, FooterSearchDepth, token, acquired) is not { } footer) return null;

            IAccessible? toggle = null, previous = null, next = null;
            bool playing = false, matched = false, expanded = false, ambiguous = false;
            string? clock = null;
            foreach (var node in Descendants(footer, 4, MaxFooterScanNodes, token, acquired, visibleOnly: true))
            {
                var role = Role(node);
                if (role is not (LinkRole or TextRole or ButtonRole)) continue;
                var label = Name(node);
                if (role is LinkRole or TextRole)
                {
                    if (string.IsNullOrWhiteSpace(label)) continue;
                    if (role == TextRole && TryReadClock(label, out _, out _))
                    {
                        ambiguous |= clock is not null && clock != label;
                        clock = label;
                    }
                    else if (!matched)
                    {
                        matched = MatchesBody(label, title, artist) || TitlesMatchLoosely(label, title);
                        ambiguous |= !matched;
                    }
                }
                else if ((State(node) & 1) == 0)
                {
                    switch (label)
                    {
                        case "收起歌曲详情页": expanded = true; break;
                        case "上一首": previous = node; break;
                        case "下一首": next = node; break;
                        case "播放" or "暂停": toggle = node; playing = label == "暂停"; break;
                    }
                }
                if (matched && toggle is not null && next is not null && previous is not null) break;
            }

            matched |= IsDetailFooter(artist, expanded, clock, ambiguous);
            if (!matched || toggle is null || !BackgroundPlayerWindow.Owns(window, pid) ||
                !MatchesCaption(ReadCaption(window), title, artist)) return null;
            var track = new Track(title, artist, playing, previous is not null, next is not null);
            if (command is null) return track;

            token.ThrowIfCancellationRequested();
            if (expected?.Title != title || expected.Artist != artist || !IsWindowEnabled(window) ||
                current?.Invoke() != true) return null;
            if (command == MediaTransportCommand.Play && playing ||
                command == MediaTransportCommand.Pause && !playing) return track;
            var button = command switch
            {
                MediaTransportCommand.Play or MediaTransportCommand.Pause or MediaTransportCommand.TogglePlayPause => toggle,
                MediaTransportCommand.Previous => previous,
                MediaTransportCommand.Next => next,
                _ => null
            };
            if (button is null) return null;
            button.accDoDefaultAction(0);
            return track;
        }
        catch (Exception e) when (IsAccessibilityFailure(e) || e is UnauthorizedAccessException) { return null; }
        finally { ReleaseAll(acquired); }
    }
}
