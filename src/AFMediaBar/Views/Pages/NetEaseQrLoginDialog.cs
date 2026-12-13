namespace AFMediaBar.Views.Pages;

using System.Windows;
using AFMediaBar.Classes.Services.NetEaseMusic;
using AFMediaBar.Classes.Services.QQMusic;

internal static class NetEaseQrLoginDialog
{
    public static Task<QQMusicQrPollResult?> ShowAsync(
        FrameworkElement owner,
        NetEaseQrLoginService qrService,
        CancellationToken cancellationToken = default) =>
        MusicQrDialog.ShowAsync<NetEaseQrSession>(owner, MusicQrMethod.NetEase,
            (_, ct) => qrService.CreateSessionAsync(ct),
            session => session.QrBytes, qrService.PollStatusAsync, cancellationToken);
}
