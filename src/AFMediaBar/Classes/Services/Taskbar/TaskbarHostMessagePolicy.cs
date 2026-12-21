using System.Windows.Automation.Provider;
using AFMediaBar.Classes.Interop;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 集中定义任务栏宿主应暂停环境敏感布局和吞掉的窗口消息。
/// Centralizes messages that taskbar hosts use to pause environment-sensitive layout or stop propagation.
/// </summary>
public static class TaskbarHostMessagePolicy
{
    private const int ObjIdClient = -4;

    // Focus may belong to a child button. A repaint/reorder of that button
    // alone is not evidence that the tray's top-level Z order changed.
    internal static bool IsDockOrderEvent(uint type, bool tray, bool focusedChild) =>
        tray && type is NativeMethods.EVENT_SYSTEM_FOREGROUND or NativeMethods.EVENT_OBJECT_SHOW or
            NativeMethods.EVENT_OBJECT_REORDER or NativeMethods.EVENT_OBJECT_FOCUS ||
        focusedChild && type == NativeMethods.EVENT_OBJECT_FOCUS;

    // Shell buttons can be added, removed or regrouped without moving the tray itself.
    // Ignore focus, selection and progress changes inside the same WinEvent range.
    internal static bool IsLayoutEvent(uint type, int objectId) =>
        (objectId == NativeMethods.OBJID_WINDOW &&
         type is NativeMethods.EVENT_OBJECT_SHOW or NativeMethods.EVENT_OBJECT_HIDE or
             NativeMethods.EVENT_OBJECT_REORDER or NativeMethods.EVENT_OBJECT_LOCATIONCHANGE) ||
        (objectId == ObjIdClient && type == NativeMethods.EVENT_OBJECT_REORDER);

    internal static bool IsClassicSearchOrWeather(ReadOnlySpan<char> className) =>
        className is "TrayDummySearchControl" or "DynamicContent2";

    internal static bool IsLayoutChildClass(string className) => IsClassicSearchOrWeather(className) || className is
        "Start" or "TrayNotifyWnd" or "ReBarWindow32" or "MSTaskSwWClass" or "MSTaskListWClass" or
        "TrayButton" or "Button" or "ToolbarWindow32" or "Windows.UI.Composition.DesktopWindowContentBridge";

    /// <summary>系统设置变更广播消息（含任务栏对齐与工作区变更）。/ System settings change broadcast (includes taskbar alignment and work-area updates).</summary>
    internal const int WmSettingChange = 0x001A;

    /// <summary>工作区变更参数标识（任务栏停靠边缘或尺寸变更时触发）。/ Work-area parameter flag broadcast when taskbar edge or size changes.</summary>
    internal const int SpiSetWorkArea = 0x002F;

    /// <summary>应用激活态变更消息（wParam == 0 表示切换到其他应用）。/ Application activation state message (wParam == 0 indicates deactivation to another app).</summary>
    internal const int WmActivateApp = 0x001C;

    /// <summary>系统取消模态/拖动捕获消息。/ System message requesting cancellation of active modal state or mouse capture.</summary>
    internal const int WmCancelMode = 0x001F;

    /// <summary>鼠标捕获变更通知消息。/ Mouse capture change notification message.</summary>
    internal const int WmCaptureChanged = 0x0215;

    /// <summary>鼠标点击激活查询消息。/ Mouse-click activation query message.</summary>
    internal const int WmMouseActivate = 0x0021;

    /// <summary>不激活窗口且保留鼠标消息的返回值。/ Return value that prevents activation while preserving the mouse message.</summary>
    internal const int MaNoActivate = 3;

    /// <summary>判断消息是否要求立刻取消正在进行的任务栏拖动并释放鼠标捕获。/ Determines whether a message requires immediate cancellation of an active taskbar drag and mouse capture release.</summary>
    public static bool ShouldCancelDrag(int message) => message is WmCancelMode or WmCaptureChanged;

    /// <summary>
    /// 判断消息是否要求立刻释放任务栏宿主及其子控件上的所有鼠标捕获（涵盖 <c>WM_CANCELMODE</c>、<c>WM_CAPTURECHANGED</c> 与应用切走时的 <c>WM_ACTIVATEAPP(0)</c>），
    /// 防止 <c>SetParent</c> 共享输入队列残留捕获导致整条任务栏无法点击。
    /// Determines whether a message requires immediately releasing all mouse captures on the taskbar host and child controls
    /// (covering <c>WM_CANCELMODE</c>, <c>WM_CAPTURECHANGED</c>, and deactivation <c>WM_ACTIVATEAPP(0)</c>) so shared <c>SetParent</c> input queues never freeze the taskbar.
    /// </summary>
    public static bool ShouldReleasePointerCapture(int message, nint wParam) =>
        message is WmCancelMode or WmCaptureChanged || (message == WmActivateApp && wParam == nint.Zero);

    /// <summary>
    /// 判断消息是否应直接返回 <c>MA_NOACTIVATE</c>，防止 <c>WS_CHILD</c> 将 <c>WM_MOUSEACTIVATE</c> 同步转发给 <c>Shell_TrayWnd</c> 引发跨进程焦点争抢与死锁。
    /// Determines whether a message should return <c>MA_NOACTIVATE</c> directly so a <c>WS_CHILD</c> never forwards <c>WM_MOUSEACTIVATE</c> synchronously to <c>Shell_TrayWnd</c>.
    /// </summary>
    public static bool ShouldPreventMouseActivation(int message) => message == WmMouseActivate;

    /// <summary>判断消息是否表示 DPI 或显示环境正在变化。/ Determines whether a message represents a DPI or display-environment change.</summary>
    public static bool IsEnvironmentChange(int message) =>
        message is NativeMethods.WM_DPICHANGED or NativeMethods.WM_DPICHANGED_AFTERPARENT or NativeMethods.WM_DISPLAYCHANGE;

    /// <summary>
    /// 判断 <c>WM_SETTINGCHANGE</c> 是否涉及任务栏设置（如 Win11 居中/靠左切换、任务栏停靠边缘或工作区变更）。
    /// Determines whether a <c>WM_SETTINGCHANGE</c> message affects taskbar placement (such as Win11 TaskbarAl toggle, taskbar edge, or work-area change).
    /// </summary>
    public static bool IsTaskbarSettingChange(int message, nint wParam, string? settingName)
    {
        if (message != WmSettingChange)
            return false;

        return unchecked((int)wParam) == SpiSetWorkArea ||
               string.Equals(settingName, "TraySettings", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>判断消息是否应由任务栏宿主拦截。/ Determines whether a message should be intercepted by the taskbar host.</summary>
    public static bool ShouldSuppressPropagation(int message, nint lParam)
    {
        if (message == NativeMethods.WM_GETOBJECT)
        {
            // Object IDs occupy the low DWORD even when a 64-bit caller zero-extends lParam.
            int objectId = unchecked((int)lParam);
            return objectId != AutomationInteropProvider.RootObjectId && objectId != ObjIdClient;
        }

        return message is NativeMethods.WM_SHOWWINDOW or NativeMethods.WM_WINDOWPOSCHANGING or
            NativeMethods.WM_NCCALCSIZE or NativeMethods.WM_IME_SETCONTEXT or NativeMethods.WM_IME_NOTIFY;
    }
}
