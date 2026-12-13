using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Accessibility;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models;
using static AFMediaBar.Classes.Services.NetEaseClientFavorite;

namespace AFMediaBar.Classes.Services;

internal static class NetEasePlaybackMode
{
    public static Task<MediaRepeatMode> ReadAsync() =>
        Task.Run(() => FindButton(keepButton: false)?.Mode ?? MediaRepeatMode.Unavailable);

    public static Task<bool> CycleAsync() => Task.Run(async () =>
    {
        if (FindButton(keepButton: true) is not { } before)
            return false;
        try
        {
            before.Button?.accDoDefaultAction(0);
        }
        catch (COMException)
        {
            // Repainting the CEF button can disconnect the object during dispatch.
            // A second press would change the mode a second time.
        }
        catch (Exception ex) when (ex is InvalidComObjectException or NotImplementedException or NotSupportedException or
                                   InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            ReleaseAccessible(before.Button);
        }
        var attempts = NativeMethods.IsIconic(before.Host) ? 7 : 3;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            await Task.Delay(130).ConfigureAwait(false);
            if (FindButton(keepButton: false) is { } after && after.Host == before.Host && after.Mode != before.Mode)
                return true;
        }
        // A minimized renderer can report the old mode until its next repaint.
        // Leave the client's window in place and let the next panel refresh read it.
        return false;
    });

    private sealed record ModeButton(nint Host, IAccessible? Button, MediaRepeatMode Mode);

    private static ModeButton? FindButton(bool keepButton)
    {
        try
        {
            var host = NativeMethods.FindWindow(NetEaseMediaProvider.NetEaseWindowClass, null);
            if (host == 0 || NativeMethods.GetWindowThreadProcessId(host, out var pid) == 0)
                return null;
            using var player = Process.GetProcessById(pid);
            if (!player.ProcessName.Equals("cloudmusic", StringComparison.OrdinalIgnoreCase))
                return null;

            var iid = typeof(IAccessible).GUID;
            foreach (var hwnd in Renderers(host, pid))
            {
                for (var wakeAttempt = 0; wakeAttempt < 2; wakeAttempt++)
                {
                    var acquired = new List<IAccessible>();
                    IAccessible? preserved = null;
                    var needsColdStartRetry = false;
                    try
                    {
                        if (AccessibleObjectFromWindow(hwnd, unchecked((uint)-4), ref iid, out var document) != 0 ||
                            document is null)
                            break;
                        acquired.Add(document);

                        if (wakeAttempt == 0 && document.accChildCount <= 0)
                        {
                            needsColdStartRetry = true;
                            continue;
                        }

                        // The mode button sits near the footer transport strip (same container as previous/next or its immediate parent).
                        // Search from the end of the tree to avoid traversing the playlist.
                        var anchor = Descendants(document, 18, CancellationToken.None, acquired).Take(900)
                            .FirstOrDefault(node =>
                                NetEaseTransport.IsTransportButtonRole(Role(node)) &&
                                NetEaseTransport.ClassifyTransportButton(Name(node)) is NetEaseTransportButtonKind.Previous or NetEaseTransportButtonKind.Next);
                        if (anchor?.accParent is not IAccessible transport)
                            break;
                        acquired.Add(transport);

                        if (TryFindModeButtonInContainer(transport, depth: 2, acquired, keepButton, out var matchedMode, out var matchedButton))
                        {
                            preserved = matchedButton;
                            return new ModeButton(host, preserved, matchedMode);
                        }

                        if (transport.accParent is IAccessible stripParent)
                        {
                            acquired.Add(stripParent);
                            if (TryFindModeButtonInContainer(stripParent, depth: 3, acquired, keepButton, out matchedMode, out matchedButton))
                            {
                                preserved = matchedButton;
                                return new ModeButton(host, preserved, matchedMode);
                            }
                        }
                        break;
                    }
                    finally
                    {
                        ReleaseAccessibles(acquired, preserved);
                        if (needsColdStartRetry)
                        {
                            Thread.Sleep(350);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or NotImplementedException or
                                   NotSupportedException or InvalidOperationException or Win32Exception or
                                   ArgumentException or UnauthorizedAccessException)
        {
            // The client may be closing or rebuilding its playback surface.
        }
        return null;
    }

    private static bool TryFindModeButtonInContainer(
        IAccessible container,
        int depth,
        List<IAccessible> acquired,
        bool keepButton,
        out MediaRepeatMode resolvedMode,
        out IAccessible? preservedButton)
    {
        resolvedMode = MediaRepeatMode.Unavailable;
        preservedButton = null;

        foreach (var button in Descendants(container, depth, CancellationToken.None, acquired)
            .Where(node => NetEaseTransport.IsTransportButtonRole(Role(node))))
        {
            var buttonName = Name(button);
            var image = Descendants(button, 3, CancellationToken.None, acquired).FirstOrDefault(node => Role(node) == 40);
            var imageName = image is null ? null : Name(image);
            var mode = ResolveMode(buttonName, imageName);
            if (mode == MediaRepeatMode.Unavailable)
                continue;

            resolvedMode = mode;
            preservedButton = keepButton ? button : null;
            return true;
        }

        return false;
    }

    internal static MediaRepeatMode ResolveMode(string? buttonName, string? imageName)
    {
        var primary = ModeFromIcon(buttonName ?? string.Empty);
        var secondary = ModeFromIcon(imageName ?? string.Empty);
        if (primary != MediaRepeatMode.Unavailable && secondary != MediaRepeatMode.Unavailable)
            return primary == secondary ? primary : MediaRepeatMode.Unavailable;

        return primary != MediaRepeatMode.Unavailable ? primary : secondary;
    }

    internal static MediaRepeatMode ModeFromIcon(string icon)
    {
        var trimmed = icon?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return MediaRepeatMode.Unavailable;

        var firstToken = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
        var byToken = ParseExactModeToken(trimmed);
        if (byToken != MediaRepeatMode.Unavailable)
            return byToken;

        if (!string.Equals(firstToken, trimmed, StringComparison.Ordinal))
        {
            var byFirst = ParseExactModeToken(firstToken);
            if (byFirst != MediaRepeatMode.Unavailable)
                return byFirst;
        }

        if (trimmed.Contains("单曲循环", StringComparison.Ordinal) || trimmed.Contains("單曲循環", StringComparison.Ordinal))
            return MediaRepeatMode.One;
        if (trimmed.Contains("列表循环", StringComparison.Ordinal) || trimmed.Contains("列表循環", StringComparison.Ordinal))
            return MediaRepeatMode.All;
        if (trimmed.Contains("随机播放", StringComparison.Ordinal) || trimmed.Contains("隨機播放", StringComparison.Ordinal))
            return MediaRepeatMode.Shuffle;
        if (trimmed.Contains("顺序播放", StringComparison.Ordinal) || trimmed.Contains("順序播放", StringComparison.Ordinal))
            return MediaRepeatMode.Off;
        if (trimmed.Contains("心动模式", StringComparison.Ordinal) || trimmed.Contains("心動模式", StringComparison.Ordinal))
            return MediaRepeatMode.Radar;

        return MediaRepeatMode.Unavailable;
    }

    private static MediaRepeatMode ParseExactModeToken(string token) => token.ToLowerInvariant() switch
    {
        "order" or "sequential" or "顺序播放" or "順序播放" => MediaRepeatMode.Off,
        "loop" or "listloop" or "list_loop" or "列表循环" or "列表循環" => MediaRepeatMode.All,
        "singleloop" or "single_loop" or "single" or "单曲循环" or "單曲循環" => MediaRepeatMode.One,
        "shuffle" or "random" or "随机播放" or "隨機播放" => MediaRepeatMode.Shuffle,
        "heartbeat" or "heart" or "intelligence" or "radar" or "心动模式" or "心動模式" => MediaRepeatMode.Radar,
        _ => MediaRepeatMode.Unavailable
    };
}
