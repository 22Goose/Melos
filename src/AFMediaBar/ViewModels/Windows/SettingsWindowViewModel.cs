using System.Windows.Media;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;

namespace AFMediaBar.ViewModels.Windows;

/// <summary>提供设置窗口的标题和当前媒体预览。 / Provides the settings window title and current media preview.</summary>
public partial class SettingsWindowViewModel : ObservableObject
{
    public string ApplicationTitle => "Melos";

    // Session-only. A recovered primary and an unreadable personal snapshot are independent.
    private bool _dismissedRecovery;
    internal void DismissRecovery() => _dismissedRecovery = true;

    internal string? RecoveryNoticeKey(SettingsRecoverySource source, bool awaitingPrimaryRead) =>
        _dismissedRecovery || awaitingPrimaryRead ? null : source switch
        {
            SettingsRecoverySource.Backup => "Settings.Recovery.Backup",
            SettingsRecoverySource.Defaults => "Settings.Recovery.Defaults",
            _ => null,
        };

    [ObservableProperty]
    private string? _previewTitle;

    [ObservableProperty]
    private string? _previewArtist;

    [ObservableProperty]
    private ImageSource? _previewArtwork;

    [ObservableProperty]
    private bool _previewHasTimeline = true;

    internal void UpdatePreview(MediaSnapshot? snapshot)
    {
        PreviewTitle = snapshot is { IsConnected: true } && !string.IsNullOrWhiteSpace(snapshot.Title)
            ? snapshot.Title : null;
        PreviewHasTimeline = PreviewTitle is null || snapshot is { Duration: > 0 };
        PreviewArtist = PreviewTitle != null && !string.IsNullOrWhiteSpace(snapshot?.Artist) ? snapshot.Artist : null;
        PreviewArtwork = snapshot is { IsConnected: true } ? snapshot.Artwork : null;
    }
}
