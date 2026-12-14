using System.Globalization;
using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Resources;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>
/// 最小化至任务栏/灵动岛胶囊时的软件更新动画状态快照。
/// Immutable snapshot driving the minimized software-update overlay inside the taskbar or Dynamic Island capsule.
/// </summary>
/// <param name="IsActive">胶囊更新动画是否处于激活状态。/ Whether the capsule update overlay is active.</param>
/// <param name="Phase">当前更新阶段。/ Current update phase.</param>
/// <param name="VersionText">已格式化的目标版本显示文案（例如 V1.4.3）。/ Formatted target version text (e.g. V1.4.3).</param>
/// <param name="ProgressPercent">下载或核对进度（0–100）。/ Download or verification progress (0–100).</param>
/// <param name="IsPreview">是否来自设置页的交互式演示模式。/ Whether this state originates from the About preview demo.</param>
/// <param name="IsInstallBlocked">安装当前是否受阻（例如便携版或其他实例运行中）。/ Whether installation is currently blocked.</param>
/// <param name="FailureReason">失败或受阻原因。/ Failure or blocked reason, if any.</param>
/// <param name="ChannelText">当前下载通道说明。/ Active download channel description, if any.</param>
/// <param name="TotalBytes">清单声明的安装包字节数（可选）。/ Declared installer size in bytes, when available.</param>
public sealed record CapsuleUpdateBannerState(
    bool IsActive,
    UpdatePhase Phase,
    string VersionText,
    double ProgressPercent,
    bool IsPreview,
    bool IsInstallBlocked,
    string? FailureReason,
    string? ChannelText,
    long? TotalBytes)
{
    internal bool IsChoosingSource { get; init; }

    /// <summary>未激活的空胶囊更新状态。/ Inactive sentinel capsule update state.</summary>
    public static CapsuleUpdateBannerState Inactive { get; } = new(
        IsActive: false,
        Phase: UpdatePhase.Idle,
        VersionText: string.Empty,
        ProgressPercent: 0d,
        IsPreview: false,
        IsInstallBlocked: false,
        FailureReason: null,
        ChannelText: null,
        TotalBytes: null);
}

/// <summary>
/// 胶囊更新覆盖层按可用尺寸选择的排布档位。
/// Responsive layout mode chosen for the capsule update overlay based on available dimensions.
/// </summary>
public enum CapsuleUpdateLayoutMode
{
    /// <summary>极窄或方形待机胶囊（宽 &lt; 76 DIP）：仅居中绘制状态环/图标，防止文字重叠。/ Ultra-narrow or square idle pill (&lt; 76 DIP): centered glyph/ring only.</summary>
    IconOnly = 0,

    /// <summary>紧凑横条（76–118 DIP）：左侧状态图标 + 右侧百分比或展开箭头，隐藏中间文案。/ Compact horizontal pill (76–118 DIP): glyph + trailing readout only.</summary>
    CompactNoLabel = 1,

    /// <summary>标准横向胶囊（≥ 118 DIP）：左图标 + 自适应中间文案 + 右读数/箭头。/ Standard horizontal pill (≥ 118 DIP): glyph + adaptive label + trailing readout.</summary>
    StandardHorizontal = 2,

    /// <summary>竖向任务栏胶囊：顶部状态图标 + 中部简短读数 + 右侧竖向进度轨。/ Vertical taskbar capsule: top glyph + centered readout + right vertical rail.</summary>
    Vertical = 3
}

/// <summary>
/// 任务栏胶囊更新动画的纯视觉与文案策略：控制自适应宽度文字、进度比例、传输体积格式化与零空转动画门控。
/// Pure presentation and motion-gating policy for the minimized update overlay inside the taskbar capsule.
/// </summary>
public static class CapsuleUpdateVisualPolicy
{
    private const double IconOnlyWidthThresholdDip = 76.0;
    private const double CompactNoLabelWidthThresholdDip = 118.0;
    private const double CompactWidthThresholdDip = 215.0;
    private const double UltraCompactWidthThresholdDip = 148.0;

    /// <summary>
    /// 按胶囊实际几何尺寸选择不会造成图形/文字重叠的布局档位。
    /// Selects a non-overlapping layout mode for the given capsule width and height.
    /// </summary>
    public static CapsuleUpdateLayoutMode ResolveLayoutMode(double widthDip, double heightDip)
    {
        if (heightDip > widthDip * 1.35)
            return CapsuleUpdateLayoutMode.Vertical;
        if (widthDip < IconOnlyWidthThresholdDip)
            return CapsuleUpdateLayoutMode.IconOnly;
        if (widthDip < CompactNoLabelWidthThresholdDip)
            return CapsuleUpdateLayoutMode.CompactNoLabel;
        return CapsuleUpdateLayoutMode.StandardHorizontal;
    }

    /// <summary>
    /// 判断胶囊更新动画是否应当驱动连续光影帧循环；仅在真实下载/核对推进且未启用减弱动效、宿主未挂起时开启，
    /// 其余静止状态（可用、已就绪、失败、全屏/熄屏）严格保持 0 Hz 零空转。
    /// Returns true only when continuous progress sheen should tick; static states and suspended hosts stay at 0 Hz.
    /// </summary>
    public static bool ShouldAnimateSheen(CapsuleUpdateBannerState state, bool reducedMotion, bool hostSuspended) =>
        state is { IsActive: true } &&
        !reducedMotion &&
        !hostSuspended &&
        state.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying;

    /// <summary>
    /// 将更新状态映射为 0..1 之间的胶囊进度条比例。
    /// Maps update state to a normalized [0, 1] progress fill fraction for the capsule.
    /// </summary>
    public static double ResolveProgressFraction(CapsuleUpdateBannerState state)
    {
        if (state is null || !state.IsActive)
            return 0d;

        return state.Phase switch
        {
            UpdatePhase.Ready => 1d,
            UpdatePhase.Downloading or UpdatePhase.Verifying =>
                double.IsFinite(state.ProgressPercent)
                    ? Math.Clamp(state.ProgressPercent / 100d, 0d, 1d)
                    : 0d,
            _ => 0d
        };
    }

    /// <summary>
    /// 解析胶囊右侧等宽数字读数（下载/核对中显示百分比，其余阶段留空以展示展开图标）。
    /// Resolves the trailing tabular percentage readout during active transfer, or empty for static states.
    /// </summary>
    public static string ResolveTrailingReadout(CapsuleUpdateBannerState state)
    {
        if (state is null || !state.IsActive)
            return string.Empty;

        if (state.IsChoosingSource || state.Phase is not (UpdatePhase.Downloading or UpdatePhase.Verifying))
            return string.Empty;

        var clamped = double.IsFinite(state.ProgressPercent)
            ? Math.Clamp(state.ProgressPercent, 0d, 100d)
            : 0d;
        var rounded = (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
        return FormattableString.Invariant($"{rounded}%");
    }

    /// <summary>
    /// 按胶囊当前可用宽度与横竖方向生成不拥挤的胶囊主标签。
    /// Resolves a width-adaptive single-line label for horizontal or vertical capsule layouts.
    /// </summary>
    public static string ResolvePrimaryLabel(CapsuleUpdateBannerState state, double availableWidthDip, bool isVertical)
    {
        if (state is null || !state.IsActive)
            return string.Empty;

        var ver = string.IsNullOrWhiteSpace(state.VersionText) ? "Melos" : state.VersionText.Trim();
        bool ultraCompact = isVertical || availableWidthDip < UltraCompactWidthThresholdDip;
        bool compact = !ultraCompact && availableWidthDip < CompactWidthThresholdDip;

        if (state.Phase == UpdatePhase.Downloading)
        {
            if (state.IsChoosingSource && !ultraCompact && !compact)
                return ResolveText("Update.Status.ChoosingSource", "正在选择下载线路…");
            return ultraCompact
                ? ResolveText("Update.Capsule.Short.Downloading", "更新")
                : compact
                    ? ResolveText("Update.Capsule.Compact.Downloading", "正在更新")
                    : ResolveFormat("Update.Capsule.Full.Downloading", "正在下载 {0}", ver);
        }

        if (state.Phase == UpdatePhase.Verifying)
        {
            return ultraCompact
                ? ResolveText("Update.Capsule.Short.Verifying", "核对")
                : compact
                    ? ResolveText("Update.Capsule.Compact.Verifying", "核对中")
                    : ResolveText("Update.Capsule.Full.Verifying", "正在核对安装包");
        }

        if (state.Phase == UpdatePhase.Ready && !state.IsInstallBlocked && string.IsNullOrWhiteSpace(state.FailureReason))
        {
            if (state.IsPreview)
            {
                return ultraCompact || compact
                    ? ResolveText("Update.Capsule.Compact.PreviewDone", "演示完成")
                    : ResolveText("Update.Capsule.Full.PreviewDone", "演示完成 · 点击查看");
            }

            return ultraCompact
                ? ResolveText("Update.Capsule.Short.Ready", "就绪")
                : compact
                    ? ResolveText("Update.Capsule.Compact.Ready", "已就绪")
                    : ResolveFormat("Update.Capsule.Full.Ready", "{0} 已就绪 · 点击安装", ver);
        }

        if (state.Phase == UpdatePhase.Failed || state.IsInstallBlocked || !string.IsNullOrWhiteSpace(state.FailureReason))
        {
            return ultraCompact
                ? ResolveText("Update.Capsule.Short.Failed", "中断")
                : compact
                    ? ResolveText("Update.Capsule.Compact.Failed", "更新中断")
                    : ResolveText("Update.Capsule.Full.Failed", "更新未完成 · 点击查看");
        }

        return ultraCompact
            ? ResolveText("Update.Capsule.Short.Available", "新版")
            : compact
                ? ResolveFormat("Update.Capsule.Compact.Available", "新版本 {0}", ver)
                : ResolveFormat("Update.Capsule.Full.Available", "发现 {0} · 点击查看", ver);
    }

    /// <summary>
    /// 生成鼠标悬停在任务栏更新胶囊上时的完整提示文案。
    /// Builds the hover tooltip describing the minimized update state and click-to-restore affordance.
    /// </summary>
    public static string ResolveTooltip(CapsuleUpdateBannerState state)
    {
        if (state is null || !state.IsActive)
            return string.Empty;

        var ver = string.IsNullOrWhiteSpace(state.VersionText) ? "Melos" : state.VersionText.Trim();
        var pct = ResolveTrailingReadout(state);

        return state.Phase switch
        {
            UpdatePhase.Downloading when state.IsChoosingSource => ResolveText("Update.Status.ChoosingSource", "正在选择下载线路…"),
            UpdatePhase.Downloading => ResolveFormat("Update.Capsule.Tooltip.Downloading", "正在下载 Melos {0}（{1}）· 点击展开更新窗口", ver, pct),
            UpdatePhase.Verifying => ResolveFormat("Update.Capsule.Tooltip.Verifying", "正在核对 Melos {0} 安装包 · 点击展开更新窗口", ver),
            UpdatePhase.Ready when state.IsPreview => ResolveText("Update.Capsule.Tooltip.PreviewDone", "更新演示已完成 · 点击展开窗口"),
            UpdatePhase.Ready when state.IsInstallBlocked || !string.IsNullOrWhiteSpace(state.FailureReason) =>
                ResolveText("Update.Capsule.Tooltip.Failed", "更新未完成 · 点击展开查看详情或重试"),
            UpdatePhase.Ready =>
                ResolveFormat("Update.Capsule.Tooltip.Ready", "Melos {0} 已准备就绪 · 点击展开并安装", ver),
            UpdatePhase.Failed => ResolveText("Update.Capsule.Tooltip.Failed", "更新未完成 · 点击展开查看详情或重试"),
            _ => ResolveFormat("Update.Capsule.Tooltip.Available", "发现新版本 Melos {0} · 点击展开更新窗口", ver)
        };
    }

    /// <summary>
    /// 格式化单行可读的下载进度体积说明（绝不重复拼接渠道名称）。
    /// Formats a clean single-line transfer telemetry string without duplicating the download channel text.
    /// </summary>
    public static string FormatTransferTelemetry(double progressPercent, long? declaredTotalBytes)
    {
        var clamped = double.IsFinite(progressPercent)
            ? Math.Clamp(progressPercent, 0d, 100d)
            : 0d;

        if (declaredTotalBytes is { } total && total > 0)
        {
            double totalMb = total / (1024d * 1024d);
            double downloadedMb = totalMb * (clamped / 100d);
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:F1} MB / {1:F1} MB",
                downloadedMb,
                totalMb);
        }

        var rounded = (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
        return ResolveFormat("Update.Card.Detail.TransferPercent", "已下载 {0}%", rounded);
    }

    private static string ResolveText(string key, string fallback)
    {
        var value = Translations.Get(key);
        return string.Equals(value, key, StringComparison.Ordinal) ? fallback : value;
    }

    private static string ResolveFormat(string key, string fallbackFormat, params object?[] args)
    {
        var template = ResolveText(key, fallbackFormat);
        return string.Format(CultureInfo.CurrentCulture, template, args);
    }
}
