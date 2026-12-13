using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services;

/// <summary>
/// 试用只在升级卡片中预览。保留时以最新偏好为准，避免覆盖期间在设置页选的新材质。
/// The upgrade card owns the trial. Commit against current settings, without overwriting a newer material.
/// </summary>
internal sealed class CapsuleMaterialTrial
{
    private CapsuleBackgroundMode? _original;
    internal bool IsActive => _original.HasValue;

    internal void Begin(TaskbarExperienceSettings current) =>
        _original = current.CapsuleBackgroundMode == CapsuleBackgroundMode.AlbumColor
            ? null
            : current.CapsuleBackgroundMode;

    internal void Cancel() => _original = null;

    internal void Observe(TaskbarExperienceSettings current)
    {
        if (_original != current.CapsuleBackgroundMode)
            Cancel();
    }

    internal bool TryKeep(TaskbarExperienceSettings current, out TaskbarExperienceSettings result)
    {
        Observe(current);
        if (!IsActive)
        {
            result = current;
            return false;
        }

        Cancel();
        result = current with { CapsuleBackgroundMode = CapsuleBackgroundMode.AlbumColor };
        return true;
    }
}
