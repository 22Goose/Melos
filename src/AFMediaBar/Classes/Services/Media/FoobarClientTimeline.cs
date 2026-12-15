using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Accessibility;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Interop;
using AFMediaBar.Classes.Models;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 从零插件 foobar2000 状态栏读取到的只读时间轴快照（仅供进度显示与在线歌词同步，不提供拖动跳转）。
/// View-only timeline snapshot read from plugin-free foobar2000's Win32 status bar (for progress display and lyric sync; non-seekable).
/// </summary>
internal sealed record FoobarTimelineState(double Position, double Duration, DateTimeOffset UpdatedAt,
    nint MainWindow = 0, int ProcessId = 0);

/// <summary>
/// 从零插件 foobar2000 主窗口与状态栏读取的只读回退状态（用于 Windows 11 23H2 便携版等内置 UVC 未暴露 SMTC 会话的场景）。
/// View-only fallback snapshot read from plugin-free foobar2000's main window and status bar
/// (used when Windows 11 23H2 does not surface foobar2000's legacy BackgroundMediaPlayer UVC session in SMTC).
/// </summary>
internal sealed record FoobarWindowState(
    string Title,
    string Artist,
    string Album,
    double Position,
    double Duration,
    string? ExecutablePath);

/// <summary>
/// L2 零插件 foobar2000 时间轴补充读取器：仅在 SMTC 未上报时长（<c>Duration &lt;= 0</c>）且
/// 未接入 <c>foo_beefweb</c> 时，通过标准 MSAA (<c>IAccessible</c>) 读取默认界面（DUI）
/// <c>{97E27FAA-C0B3-4b8e-A693-ED7881E99FC1}</c>（及含标准状态栏的 CUI）子窗口
/// <c>msctls_statusbar32</c> 中的 <c>mm:ss / mm:ss</c> 文本。
/// 默认界面最小化到托盘后仍会更新状态栏。仅在同曲同窗口读不到新值时沿用上次读数，进度只读。
/// L2 plugin-free foobar2000 timeline supplement: runs only when SMTC reports <c>Duration &lt;= 0</c>
/// and <c>foo_beefweb</c> is absent. Reads <c>mm:ss / mm:ss</c> from the standard Win32
/// <c>msctls_statusbar32</c> child of DUI (<c>{97E27FAA-C0B3-4b8e-A693-ED7881E99FC1}</c>) or CUI via MSAA
/// (<c>IAccessible</c>). Prefer the live tray clock, retaining a previous sample only for the same hidden player and song.
/// </summary>
internal static partial class FoobarClientTimeline
{
    internal const string DefaultUiWindowClass = "{97E27FAA-C0B3-4b8e-A693-ED7881E99FC1}";
    internal const string ColumnsUiWindowClass = "{E7076D1C-A7BF-4f39-B771-BCBE88F2A2A8}";
    internal const string AtlStatusBarWindowClass = "ATL:msctls_statusbar32";
    internal const string StatusBarWindowClass = "msctls_statusbar32";
    private const uint ObjidClient = unchecked((uint)-4);
    private const int MaxStatusBarParts = 16;

    private static readonly SemaphoreSlim Access = new(1, 1);

    [GeneratedRegex(@"(?<![\d:-])(?<pos>\d{1,2}:\d{2}(?::\d{2})?)\s*/\s*(?<dur>\d{1,2}:\d{2}(?::\d{2})?)(?![\d:])", RegexOptions.CultureInvariant)]
    private static partial Regex StatusBarClockRegex();

    [GeneratedRegex(@"^\[(?<album>[^\]]+)\]\s*(?<rest>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AlbumPrefixRegex();

    [GeneratedRegex(@"\s+(?:CD\d+|#\d+)(?:\s+#\d+)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AlbumDiscTrackSuffixRegex();

    [GeneratedRegex(@"\s*\[foobar2000\]\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FoobarCaptionSuffixRegex();

    [GeneratedRegex(@"^foobar2000(?:\s+v?\d[\d.\w\s\[\]-]*)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IdleFoobarCaptionRegex();

    internal static bool IsSource(string? sourceId) =>
        MediaSourceKindPolicy.MatchesSourceId(sourceId, MediaSourceKindPolicy.FoobarIdFragments);

    internal static async Task<FoobarTimelineState?> ReadAsync(MediaSnapshot snapshot, FoobarTimelineState? previous, CancellationToken token)
    {
        if (!snapshot.IsConnected || !IsSource(snapshot.SourceId) || snapshot.Duration > 0 ||
            !Access.Wait(0, token))
        {
            return null;
        }

        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                // The standard status bar keeps ticking in the tray, including across seeks
                // and track changes. Never show or activate the window to read it.
                if (!string.IsNullOrWhiteSpace(snapshot.Title) && IsHiddenPlayerWindow(previous))
                {
                    var caption = ReadCaption(previous!.MainWindow);
                    if (!MatchesTrayTrack(caption, snapshot.Title, hasAnchor: true)) return null;

                    var sample = ReadStatusBar(previous.MainWindow, token);
                    return ResolveTrayClock(previous, sample, snapshot.IsPlaying);
                }

                return ReadStatusBar(FindMainWindow(snapshot.Title), token);
            }, token).ConfigureAwait(false);
        }
        finally
        {
            Access.Release();
        }
    }

    internal static bool IsHiddenPlayerWindow(FoobarTimelineState? previous) =>
        previous is { MainWindow: not 0, ProcessId: > 0, Duration: > 0 } &&
        !NativeMethods.IsWindowVisible(previous.MainWindow) &&
        NativeMethods.GetWindowThreadProcessId(previous.MainWindow, out int owner) != 0 &&
        owner == previous.ProcessId;

    // A custom caption alone cannot identify a new recording. An existing verified
    // window may keep its clock until we see an explicit stop or a different title.
    internal static bool MatchesTrayTrack(string caption, string trackTitle, bool hasAnchor)
    {
        if (string.IsNullOrWhiteSpace(trackTitle) || IdleFoobarCaptionRegex().IsMatch(caption.Trim())) return false;
        return TryParseWindowCaption(caption, out var title, out _, out _)
            ? title.Equals(trackTitle.Trim(), StringComparison.OrdinalIgnoreCase)
            : hasAnchor;
    }

    internal static FoobarTimelineState? ResolveTrayClock(FoobarTimelineState previous, FoobarTimelineState? sample, bool playing)
    {
        // A suspended skin can repeat one integer second for the entire song. Do not
        // continually re-anchor to it. A seek or a changed duration must still win.
        if (sample is null) return previous;
        if (sample.ProcessId != previous.ProcessId || sample.MainWindow != previous.MainWindow) return null;
        return playing && sample.Position == previous.Position && sample.Duration == previous.Duration ? previous : sample;
    }

    private static FoobarTimelineState? ReadStatusBar(nint mainWindow, CancellationToken token)
    {
        var acquired = new List<IAccessible>();
        try
        {
            token.ThrowIfCancellationRequested();
            if (mainWindow == 0 || NativeMethods.GetWindowThreadProcessId(mainWindow, out int owner) == 0)
            {
                return null;
            }

            var statusBar = FindStatusBarWindow(mainWindow);
            if (statusBar == 0 || (NativeMethods.IsWindowVisible(mainWindow) && !NativeMethods.IsWindowVisible(statusBar)))
            {
                return null;
            }

            token.ThrowIfCancellationRequested();
            if (TryReadStatusBarViaUia(statusBar, out var uiaPos, out var uiaDur))
            {
                return new FoobarTimelineState(uiaPos, uiaDur, DateTimeOffset.UtcNow, mainWindow, owner);
            }

            var accessible = OpenAccessibility(statusBar, acquired);
            if (accessible is null)
            {
                return null;
            }

            foreach (var partText in EnumerateStatusBarTexts(accessible, acquired, token))
            {
                if (TryParseStatusBarClock(partText, out var position, out var duration))
                {
                    return new FoobarTimelineState(position, duration, DateTimeOffset.UtcNow, mainWindow, owner);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error) when (IsAccessibilityFailure(error))
        {
            // Window destruction or layout reload can invalidate MSAA objects between reads.
        }
        finally
        {
            ReleaseAll(acquired);
        }

        return null;
    }

    private static IEnumerable<string> EnumerateStatusBarTexts(
        IAccessible statusBar,
        ICollection<IAccessible> acquired,
        CancellationToken token)
    {
        var texts = new List<string>();
        var rootName = SafeGetName(statusBar, 0);
        if (!string.IsNullOrWhiteSpace(rootName))
        {
            texts.Add(rootName);
        }

        var childCount = 0;
        try
        {
            childCount = Math.Clamp(statusBar.accChildCount, 0, MaxStatusBarParts);
        }
        catch (Exception error) when (IsAccessibilityFailure(error))
        {
            return texts;
        }

        // Standard Win32 msctls_statusbar32 exposes each pane as a 1-based simple MSAA child ID.
        for (var childId = 1; childId <= childCount; childId++)
        {
            token.ThrowIfCancellationRequested();
            var paneName = SafeGetName(statusBar, childId);
            if (!string.IsNullOrWhiteSpace(paneName))
            {
                texts.Add(paneName);
            }
        }

        if (texts.Count == 0 && childCount > 0)
        {
            var buffer = new object[childCount];
            if (AccessibleChildren(statusBar, 0, childCount, buffer, out var received) >= 0)
            {
                var limit = Math.Min(received, buffer.Length);
                for (var i = 0; i < limit; i++)
                {
                    if (buffer[i] is IAccessible childObj)
                    {
                        acquired.Add(childObj);
                    }
                }

                for (var i = 0; i < limit; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (buffer[i] is IAccessible childObj)
                    {
                        var name = SafeGetName(childObj, 0);
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            texts.Add(name);
                        }
                    }
                    else if (buffer[i] is int id)
                    {
                        var name = SafeGetName(statusBar, id);
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            texts.Add(name);
                        }
                    }
                }
            }
        }

        return texts;
    }

    private static nint FindMainWindow(string trackTitle)
    {
        var candidates = FindPlayerWindows(includePath: false);
        if (candidates.Count == 1 && candidates[0].Visible) return candidates[0].Handle;
        if (string.IsNullOrWhiteSpace(trackTitle)) return 0;

        // Never bind a new song to a hidden window still showing the previous song.
        var title = trackTitle.Trim();
        nint match = 0;
        foreach (var candidate in candidates)
        {
            bool matches = candidate.Visible
                ? candidate.Caption.Contains(title, StringComparison.OrdinalIgnoreCase)
                : MatchesTrayTrack(candidate.Caption, title, hasAnchor: false);
            if (!matches) continue;
            if (match != 0) return 0;
            match = candidate.Handle;
        }
        return match;
    }

    /// <summary>
    /// 零插件主窗口回退读取：当系统 SMTC 未暴露 foobar2000 会话且未安装 <c>foo_beefweb</c> 时，
    /// 从 DUI/CUI 主窗口读取曲目信息和只读进度。隐藏的窗口必须同时提供有效的歌名和时钟。
    /// Reads the DUI/CUI window without SMTC or a plugin. Hidden players must supply both a title and a clock.
    /// </summary>
    internal static FoobarWindowState? TryReadWindowState()
    {
        var acquired = new List<IAccessible>();
        try
        {
            var windows = FindPlayerWindows(includePath: true);
            var found = windows.OrderByDescending(w => w.Visible).ThenByDescending(w => w.IsDefaultUi).FirstOrDefault();
            if (found is null || (!found.Visible && windows.Count != 1))
            {
                return null;
            }

            if (!TryParseWindowCaption(found.Caption, out var title, out var artist, out var album))
            {
                return null;
            }

            double position = 0;
            double duration = 0;
            var statusBar = FindStatusBarWindow(found.Handle);
            if (statusBar != 0 && (!found.Visible || NativeMethods.IsWindowVisible(statusBar)))
            {
                var statusText = TryReadRawStatusBarText(statusBar, acquired);
                if (!string.IsNullOrWhiteSpace(statusText))
                {
                    if (statusText.Contains("Playback stopped", StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }

                    TryParseStatusBarClock(statusText, out position, out duration);
                }
            }

            if (!found.Visible && duration <= 0) return null;
            return new FoobarWindowState(title, artist, album, position, duration, found.ExecutablePath);
        }
        catch (Exception error) when (IsAccessibilityFailure(error))
        {
            return null;
        }
        finally
        {
            ReleaseAll(acquired);
        }
    }

    /// <summary>
    /// 解析 foobar2000 默认 DUI/CUI 窗口标题（如 <c>周杰伦 - [叶惠美] 晴天  [foobar2000]</c>），
    /// 提取标题、歌手与专辑，并拒绝空闲主窗口标题（如 <c>foobar2000 v2.26.3</c>）。
    /// Parses stock foobar2000 DUI/CUI window captions into title, artist, and album while rejecting idle captions.
    /// </summary>
    internal static bool TryParseWindowCaption(string? caption, out string title, out string artist, out string album)
    {
        title = string.Empty;
        artist = string.Empty;
        album = string.Empty;
        if (string.IsNullOrWhiteSpace(caption))
        {
            return false;
        }

        var trimmed = caption.Trim();
        if (IdleFoobarCaptionRegex().IsMatch(trimmed))
        {
            return false;
        }

        var hadSuffix = FoobarCaptionSuffixRegex().IsMatch(trimmed);
        var core = FoobarCaptionSuffixRegex().Replace(trimmed, string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(core) || IdleFoobarCaptionRegex().IsMatch(core))
        {
            return false;
        }

        // Require either the stock "[foobar2000]" suffix or a track delimiter so arbitrary dialog captions never match.
        if (!hadSuffix && !core.Contains(" - ", StringComparison.Ordinal))
        {
            return false;
        }

        var trackArtist = string.Empty;
        var doubleSlash = core.LastIndexOf(" // ", StringComparison.Ordinal);
        if (doubleSlash > 0)
        {
            trackArtist = core[(doubleSlash + 4)..].Trim();
            core = core[..doubleSlash].Trim();
        }

        var dash = core.IndexOf(" - ", StringComparison.Ordinal);
        string remainder;
        if (dash > 0)
        {
            artist = core[..dash].Trim();
            remainder = core[(dash + 3)..].Trim();
        }
        else
        {
            remainder = core;
        }

        var albumMatch = AlbumPrefixRegex().Match(remainder);
        if (albumMatch.Success)
        {
            album = AlbumDiscTrackSuffixRegex().Replace(albumMatch.Groups["album"].Value.Trim(), string.Empty).Trim();
            title = albumMatch.Groups["rest"].Value.Trim();
        }
        else
        {
            title = remainder.Trim();
        }

        if (!string.IsNullOrWhiteSpace(trackArtist))
        {
            artist = trackArtist;
        }

        return !string.IsNullOrWhiteSpace(title);
    }

    /// <summary>
    /// 通过 foobar2000 原生单实例命令行开关（内部经 <c>WM_COPYDATA</c> 转发至已运行实例，无弹窗）执行零插件播控命令。
    /// Dispatches plugin-free transport commands to the running foobar2000 instance via its native single-instance CLI switches.
    /// </summary>
    internal static bool TrySendCliCommand(MediaTransportCommand command, string? executablePath = null)
    {
        var switchArg = command switch
        {
            MediaTransportCommand.Play => "/play",
            MediaTransportCommand.Pause => "/pause",
            MediaTransportCommand.TogglePlayPause => "/playpause",
            MediaTransportCommand.Previous => "/prev",
            MediaTransportCommand.Next => "/next",
            _ => null
        };
        if (switchArg is null)
        {
            return false;
        }

        var exePath = !string.IsNullOrWhiteSpace(executablePath) && File.Exists(executablePath)
            ? executablePath
            : FindRunningExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = switchArg,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            return process is not null;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private sealed record PlayerWindow(nint Handle, string Caption, string? ExecutablePath, bool IsDefaultUi, bool Visible);

    private static List<PlayerWindow> FindPlayerWindows(bool includePath)
    {
        var windows = new List<PlayerWindow>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var className = new StringBuilder(64);
            if (NativeMethods.GetClassName(hwnd, className, className.Capacity) == 0)
            {
                return true;
            }

            var cls = className.ToString();
            var isDui = string.Equals(cls, DefaultUiWindowClass, StringComparison.OrdinalIgnoreCase);
            var isCui = !isDui && string.Equals(cls, ColumnsUiWindowClass, StringComparison.OrdinalIgnoreCase);
            if (!isDui && !isCui)
            {
                return true;
            }

            if (NativeMethods.GetWindowThreadProcessId(hwnd, out var pid) == 0)
            {
                return true;
            }

            string? exePath = null;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.ProcessName.Equals("foobar2000", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                try
                {
                    if (includePath) exePath = process.MainModule?.FileName;
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                {
                }
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
            {
                return true;
            }

            windows.Add(new(hwnd, ReadCaption(hwnd), exePath, isDui, NativeMethods.IsWindowVisible(hwnd)));
            return true;
        }, 0);
        return windows;
    }

    private static string? FindRunningExecutablePath()
    {
        Process[] processes = [];
        try
        {
            processes = Process.GetProcessesByName("foobar2000");
            foreach (var process in processes)
            {
                try
                {
                    if (!process.HasExited && process.MainModule?.FileName is { Length: > 0 } path)
                    {
                        return path;
                    }
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException)
                {
                }
            }
        }
        catch
        {
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return null;
    }

    private static string? TryReadRawStatusBarText(nint statusBarHwnd, ICollection<IAccessible> acquired)
    {
        try
        {
            var element = AutomationElement.FromHandle(statusBarHwnd);
            if (element is not null)
            {
                var rootName = element.Current.Name;
                if (!string.IsNullOrWhiteSpace(rootName))
                {
                    return rootName;
                }

                var children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
                var limit = Math.Min(children.Count, MaxStatusBarParts);
                for (var i = 0; i < limit; i++)
                {
                    var childName = children[i].Current.Name;
                    if (!string.IsNullOrWhiteSpace(childName))
                    {
                        return childName;
                    }
                }
            }
        }
        catch (Exception error) when (IsAccessibilityFailure(error) || error is ElementNotAvailableException)
        {
        }

        var accessible = OpenAccessibility(statusBarHwnd, acquired);
        if (accessible is null)
        {
            return null;
        }

        foreach (var text in EnumerateStatusBarTexts(accessible, acquired, CancellationToken.None))
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析 foobar2000 状态栏文本中的 <c>当前位置 / 总时长</c> 时钟片段。
    /// 支持默认 DUI 格式（如 <c>MP3 | 128 kbps | 44100 Hz | stereo | 0:04 / 1:05</c>）以及小时格式（<c>1:02:03 / 1:15:00</c>），
    /// 自动拒绝负数倒计时（如 <c>-1:01 / 2:30</c>）、无总时长的流媒体时间及越界时钟。
    /// Parses a <c>position / duration</c> clock pair from foobar2000 status bar text, supporting stock DUI
    /// pipe-delimited output and hour-length tracks while rejecting remaining-time countdowns (<c>-m:ss</c>) and invalid bounds.
    /// </summary>
    internal static bool TryParseStatusBarClock(string? statusText, out double position, out double duration)
    {
        position = 0;
        duration = 0;
        if (string.IsNullOrWhiteSpace(statusText))
        {
            return false;
        }

        // Scan segments from right to left because stock DUI places "%playback_time% / %length%" at the end,
        // avoiding accidental matches against numeric metadata earlier in the status bar.
        var segments = statusText.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            if (TryParseSegmentClock(segments[i], out position, out duration))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseSegmentClock(string segment, out double position, out double duration)
    {
        position = 0;
        duration = 0;
        var matches = StatusBarClockRegex().Matches(segment);
        for (var i = matches.Count - 1; i >= 0; i--)
        {
            var match = matches[i];
            if (TryParseTimestamp(match.Groups["pos"].Value, out var left) &&
                TryParseTimestamp(match.Groups["dur"].Value, out var right) &&
                right > 0 &&
                left <= right + 1)
            {
                position = Math.Min(left, right);
                duration = right;
                return true;
            }
        }

        return false;
    }

    private static bool TryParseTimestamp(string raw, out double seconds)
    {
        seconds = 0;
        var fields = raw.Split(':');
        if (fields.Length is not (2 or 3))
        {
            return false;
        }

        for (var i = 0; i < fields.Length; i++)
        {
            if (!int.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out var part) ||
                part < 0 ||
                (i > 0 && part >= 60))
            {
                return false;
            }

            seconds = seconds * 60 + part;
        }

        return true;
    }

    internal static bool IsStatusBarClassName(string? className) =>
        !string.IsNullOrWhiteSpace(className) &&
        (string.Equals(className, AtlStatusBarWindowClass, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(className, StatusBarWindowClass, StringComparison.OrdinalIgnoreCase) ||
         className.EndsWith(StatusBarWindowClass, StringComparison.OrdinalIgnoreCase));

    private static nint FindStatusBarWindow(nint mainWindow)
    {
        var direct = FindWindowEx(mainWindow, 0, AtlStatusBarWindowClass, null);
        if (direct != 0)
        {
            return direct;
        }

        direct = FindWindowEx(mainWindow, 0, StatusBarWindowClass, null);
        if (direct != 0)
        {
            return direct;
        }

        nint nested = 0;
        EnumChildWindows(mainWindow, (child, _) =>
        {
            var cls = new StringBuilder(64);
            if (NativeMethods.GetClassName(child, cls, cls.Capacity) > 0 && IsStatusBarClassName(cls.ToString()))
            {
                nested = child;
                return false;
            }

            return true;
        }, 0);
        return nested;
    }

    private static bool TryReadStatusBarViaUia(nint statusBarHwnd, out double position, out double duration)
    {
        position = 0;
        duration = 0;
        try
        {
            var element = AutomationElement.FromHandle(statusBarHwnd);
            if (element is null)
            {
                return false;
            }

            if (TryParseStatusBarClock(element.Current.Name, out position, out duration))
            {
                return true;
            }

            var children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
            var limit = Math.Min(children.Count, MaxStatusBarParts);
            for (var i = 0; i < limit; i++)
            {
                if (TryParseStatusBarClock(children[i].Current.Name, out position, out duration))
                {
                    return true;
                }
            }
        }
        catch (Exception error) when (IsAccessibilityFailure(error) || error is ElementNotAvailableException)
        {
        }

        return false;
    }

    private static IAccessible? OpenAccessibility(nint hwnd, ICollection<IAccessible> acquired)
    {
        var iid = typeof(IAccessible).GUID;
        if (NetEaseClientFavorite.AccessibleObjectFromWindow(hwnd, ObjidClient, ref iid, out var value) == 0 &&
            value is not null)
        {
            acquired.Add(value);
            return value;
        }

        return null;
    }

    private static string SafeGetName(IAccessible node, object childId)
    {
        try
        {
            return node.get_accName(childId) ?? string.Empty;
        }
        catch (Exception error) when (IsAccessibilityFailure(error))
        {
            return string.Empty;
        }
    }

    private static void ReleaseAll(List<IAccessible> acquired)
    {
        foreach (var item in acquired)
        {
            try
            {
                if (Marshal.IsComObject(item))
                {
                    Marshal.ReleaseComObject(item);
                }
            }
            catch (Exception error) when (IsAccessibilityFailure(error))
            {
            }
        }
    }

    private static bool IsAccessibilityFailure(Exception error) => error is COMException or InvalidComObjectException or
        InvalidOperationException or ArgumentException or Win32Exception or NotImplementedException;

    private static string ReadCaption(nint hwnd)
    {
        var value = new StringBuilder(512);
        GetWindowText(hwnd, value, value.Capacity);
        return value.ToString();
    }

    private delegate bool EnumChildProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parentHandle, EnumChildProc callback, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parentHandle, nint childAfter, string? className, string? windowTitle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder output, int length);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(IAccessible container, int start, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object[] children, out int received);
}
