using AFMediaBar.Classes.Services.Updates;
using AFMediaBar.Resources;
using System.Diagnostics;
using Microsoft.Win32;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 开机自动启动的注册表登记项：只管理当前用户的 Run 键，不申请提权，也不改动 Windows 自己的启动项审批状态。
/// The run-at-startup registration: it manages the current user's Run key only, asks for no elevation, and never touches Windows'
/// own per-entry approval state.
/// </summary>
public sealed class StartupRegistrationService
{
    /// <summary>注册表值名；固定值使重复写入始终覆盖同一条记录。 / Registry value name; a fixed name keeps repeated writes on one single entry.</summary>
    public const string ValueName = "AFMediaBar";

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly InstalledApplicationProbe _installation;

    /// <summary>使用本机的安装记录。 / Uses local installation records.</summary>
    public StartupRegistrationService() : this(new InstalledApplicationProbe()) { }

    /// <summary>只识别与当前程序路径一致的安装。 / Recognizes installations matching the running copy.</summary>
    public StartupRegistrationService(InstalledApplicationProbe installation) => _installation = installation;

    internal bool IsIsolated => SettingsPersistenceService.HasIsolatedDataDirectoryOverride;
    internal string? LastFailure { get; private set; }
    internal (bool Enabled, bool Automatic)? FailedRequest { get; private set; }

    /// <summary>
    /// 登记或取消登记开机自动启动。
    /// Registers or unregisters run-at-startup.
    /// </summary>
    /// <param name="enabled">是否随登录启动。/ Whether the application should start with the session.</param>
    /// <returns>失败原因；成功时为 null。/ The failure reason, or null on success.</returns>
    public string? Apply(bool enabled) => Apply(enabled, automatic: false);

    internal string? Restore(bool enabled) => Apply(enabled, automatic: true);

    private string? Apply(bool enabled, bool automatic)
    {
        LastFailure = ApplyCore(enabled, automatic);
        FailedRequest = LastFailure is null ? null : (enabled, automatic);
        return LastFailure;
    }

    private string? ApplyCore(bool enabled, bool automatic)
    {
        // 沙盒隔离运行期间不得改写用户本机的 HKCU 开机启动项。
        // Never mutate the user's real HKCU Run key when running inside an isolated data-dir sandbox.
        if (IsIsolated)
            return null;

        var executable = ResolveExecutablePath();
        if (executable is null)
            return Translations.Get("Service.Startup.ExecutablePathUnavailable");

        try
        {
            // A matching entry (or no entry to remove) needs no write permission.
            var existing = ReadCommand();
            if (!StartupRegistrationPolicy.NeedsChange(existing, executable, enabled))
                return null;

            // An inherited preference is not consent to move an existing entry or register a new portable copy.
            if (automatic && !StartupRegistrationPolicy.CanRestore(Classify(existing, executable)))
                return null;

            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? (enabled ? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true) : null);
            if (key is null)
                return enabled ? Translations.Get("Service.Startup.RegistryKeyUnavailable") : null;

            if (enabled)
            {
                // Another process can change the owner between the read and the writable open.
                if (automatic && !string.Equals(existing, key.GetValue(ValueName) as string, StringComparison.Ordinal))
                    return null;
                key.SetValue(ValueName, StartupRegistrationPolicy.BuildCommandLine(executable), RegistryValueKind.String);
            }
            else if (StartupRegistrationPolicy.Matches(key.GetValue(ValueName) as string, executable))
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return null;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"[StartupRegistrationService] Apply failed: {exception}");
            return exception.Message;
        }
    }

    /// <summary>
    /// 读取当前是否已登记开机自动启动。注册表不可读时返回 null，调用方据此保留设置里的意图而不谎报状态。
    /// Reads whether run-at-startup is currently registered. An unreadable registry returns null so callers can keep the stored
    /// intent instead of reporting a state they could not verify.
    /// </summary>
    public bool? IsRegistered() => ReadState() switch
    {
        StartupRegistrationState.Unknown => null,
        StartupRegistrationState.Registered => true,
        _ => false
    };

    internal bool? ReadRecoveredPreference() => StartupRegistrationPolicy.RecoveredPreference(ReadState());

    private StartupRegistrationState Classify(string? command, string executable) =>
        StartupRegistrationPolicy.Classify(command, executable,
            string.IsNullOrWhiteSpace(command) && _installation.Probe().IsInstalled);

    internal StartupRegistrationState ReadState()
    {
        if (IsIsolated)
            return StartupRegistrationState.Unknown;
        var executable = ResolveExecutablePath();
        if (executable is null)
            return StartupRegistrationState.Unknown;

        try
        {
            var command = ReadCommand();
            var state = Classify(command, executable);
            if (FailedRequest is { } requested &&
                ((requested.Automatic && !StartupRegistrationPolicy.CanRestore(state)) ||
                 !StartupRegistrationPolicy.NeedsChange(command, executable, requested.Enabled)))
            {
                FailedRequest = null;
                LastFailure = null;
            }
            return state;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"[StartupRegistrationService] Read failed: {exception}");
            return StartupRegistrationState.Unknown;
        }
    }

    private static string? ReadCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) as string;
    }

    private static string? ResolveExecutablePath()
    {
        var path = Environment.ProcessPath;
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
