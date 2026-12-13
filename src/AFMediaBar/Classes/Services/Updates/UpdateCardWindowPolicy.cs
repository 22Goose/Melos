using AFMediaBar.Classes.Models.Updates;
using AFMediaBar.Resources;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>
/// 更新窗口顶部关闭或按 Esc 键时应采取的动作。
/// Action taken when the user triggers Close or Escape on the update card window.
/// </summary>
public enum UpdateWindowDismissAction
{
    /// <summary>关闭更新窗口（不写入 24 小时暂缓，不取消已就绪安装包）。/ Close the update window cleanly without writing a 24h snooze.</summary>
    Close = 0,

    /// <summary>最小化并收进任务栏胶囊继续后台执行，绝不取消下载。/ Minimize into the taskbar capsule and keep background download running.</summary>
    MinimizeToCapsule = 1,

    /// <summary>写入 24 小时版本暂缓并关闭窗口。/ Persist a 24-hour version snooze and close.</summary>
    SnoozeAndClose = 2
}

/// <summary>
/// 邀请态主按钮点击后应执行的行为。
/// Action triggered by the primary CTA button on the invitation view.
/// </summary>
public enum UpdateInvitationPrimaryBehavior
{
    /// <summary>开始下载安装包并进入进度视图。/ Start downloading the installer package and enter progress view.</summary>
    StartDownload = 0,

    /// <summary>安装包已就绪，直接校验并启动安装。/ Installer is ready; verify and launch Setup directly.</summary>
    InstallNow = 1,

    /// <summary>无直链安装包（如 ManualOnly），打开官方手动下载页。/ No direct package available (e.g. ManualOnly); open the manual download page.</summary>
    OpenDownloadPage = 2
}

/// <summary>
/// 更新窗口交互、焦点礼仪、就绪确认与失败标题解析的纯策略。
/// Pure interaction, focus-etiquette, ready-confirmation, and failure-headline policy for the update card window.
/// </summary>
public static class UpdateCardWindowPolicy
{
    // A verified file stays Ready after a failed hand-off. Reopening the window must
    // expose that failure and retry Setup, not return to the initial download prompt.
    internal static bool ShouldShowFailure(UpdateState state) => state.Phase == UpdatePhase.Failed ||
        !state.IsInstallPaused && (state.IsInstallBlocked || state.IsReady && state.FailureReason is not null);

    /// <summary>
    /// 解析邀请态主按钮行为：无直链安装包时直达手动下载页，绝不卡死在 0% 准备界面。
    /// Resolves the invitation primary CTA action so ManualOnly never stalls on a 0% download screen.
    /// </summary>
    public static UpdateInvitationPrimaryBehavior ResolveInvitationPrimaryBehavior(UpdateState state)
    {
        if (state is null)
            return UpdateInvitationPrimaryBehavior.OpenDownloadPage;

        if (state.Phase == UpdatePhase.Ready && !state.IsInstallBlocked)
            return UpdateInvitationPrimaryBehavior.InstallNow;

        if (state.Phase == UpdatePhase.ManualOnly || state.Manifest?.HasInstallablePackage != true)
            return UpdateInvitationPrimaryBehavior.OpenDownloadPage;

        return UpdateInvitationPrimaryBehavior.StartDownload;
    }

    /// <summary>
    /// 决定卡片内联渲染的更新亮点条数：存在完整更新日志外链且超出上限时截断为上限条数（配合“另有 N 项”），
    /// 无外链时全部渲染在滚动区域内避免信息丢失。
    /// Determines how many changelog items render inline so any "+N more" footer strictly matches hidden items.
    /// </summary>
    public static int ResolveInlineChangelogCount(int totalCount, int visibleCap, bool hasReleaseNotesUrl)
    {
        if (totalCount <= 0)
            return 0;
        if (hasReleaseNotesUrl && visibleCap >= 0 && totalCount > visibleCap)
            return visibleCap;
        return totalCount;
    }
    /// <summary>
    /// 解析点击窗口右上角关闭按钮时的动作：下载或核对进行中转为最小化至胶囊续传，避免误取消。
    /// Resolves Close button behavior: active download/verification minimizes to the capsule instead of aborting.
    /// </summary>
    public static UpdateWindowDismissAction ResolveCloseButtonAction(
        UpdatePhase phase,
        bool isPreviewMode,
        bool isPreviewActiveProgress)
    {
        if (isPreviewMode && isPreviewActiveProgress)
            return UpdateWindowDismissAction.MinimizeToCapsule;

        if (!isPreviewMode && phase is UpdatePhase.Downloading or UpdatePhase.Verifying)
            return UpdateWindowDismissAction.MinimizeToCapsule;

        return UpdateWindowDismissAction.Close;
    }

    /// <summary>
    /// 解析按下 Esc 键时的动作：下载或核对中最小化至胶囊，其余阶段与关闭按钮保持一致的关闭语义。
    /// Resolves Escape key behavior: minimizes during active progress and matches Close otherwise.
    /// </summary>
    public static UpdateWindowDismissAction ResolveEscapeKeyAction(
        UpdatePhase phase,
        bool isMandatory,
        bool isPreviewMode,
        bool isPreviewActiveProgress)
    {
        _ = isMandatory;
        return ResolveCloseButtonAction(phase, isPreviewMode, isPreviewActiveProgress);
    }

    /// <summary>
    /// 下载与核对完成后是否自动退出 Melos 并拉起安装程序：始终返回 false，等待用户明确点击「立即重启并安装」。
    /// Whether Ready should automatically exit Melos and launch Setup: always false so playback or games are never interrupted.
    /// </summary>
    public static bool ShouldAutoInstallOnReady(bool isPreviewMode) => false;

    /// <summary>
    /// 呈现更新窗口时是否主动调用 Activate 抢占前景焦点：仅用户主动打开或还原时为 true，自动发现更新弹出时不抢焦点。
    /// Whether presenting the update window should activate foreground focus: true only for user-initiated opens/restores.
    /// </summary>
    public static bool ShouldActivateOnPresent(bool userInitiated) => userInitiated;

    /// <summary>
    /// 为失败或安装受阻状态生成明确指出问题的中文/本地化标题，避免回落为泛化的「软件更新」。
    /// Resolves a specific failure or install-blocked headline rather than a generic title.
    /// </summary>
    public static string ResolveFailureHeadline(UpdateState state)
    {
        if (state is null)
            return ResolveText("Update.Card.Phase.FailedDownload", "下载未能完成");

        if (UpdateInstallPlanPolicy.IsPortableBlockedReason(state.InstallBlockedReason))
            return ResolveText("Update.Card.Phase.PortableGuide", "便携版需通过安装向导升级");

        if (string.Equals(state.InstallBlockedReason, UpdateInstallPlanPolicy.OtherInstancesBlockedReason, StringComparison.Ordinal))
            return ResolveText("Update.Card.Phase.OtherInstanceBlocked", "请先关闭其他正在运行的 Melos");

        if (state.IsInstallBlocked || state.IsReady)
            return ResolveText("Update.Card.Phase.InstallBlocked", "暂时无法直接安装");

        return ResolveText("Update.Card.Phase.FailedDownload", "下载未能完成");
    }

    /// <summary>
    /// 计算被折叠隐藏的额外更新亮点数量，确保超出显示上限时永远给用户可见提示。
    /// Computes how many changelog highlights remain beyond the visible cap so truncation is never silent.
    /// </summary>
    public static int ResolveChangelogMoreCount(int totalCount, int visibleCap) =>
        totalCount > visibleCap && visibleCap >= 0 ? totalCount - visibleCap : 0;

    private static string ResolveText(string key, string fallback)
    {
        var value = Translations.Get(key);
        return string.Equals(value, key, StringComparison.Ordinal) ? fallback : value;
    }
}
