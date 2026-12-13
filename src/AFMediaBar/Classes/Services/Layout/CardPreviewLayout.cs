using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services.Layout;

/// <summary>卡片设置示意图复用播放器的实际形状和分区。 / Preview geometry and hit areas derived from the player layouts.</summary>
internal readonly record struct CardPreviewLayout(
    SettingsSearchMode Mode, string TitleKey, double Width, double Height,
    bool Cover, bool Transport, bool Audio, bool Lyrics, bool Square, bool Portrait, bool Strip, string HintKey)
{
    internal static CardPreviewLayout ForPanel(TaskbarFullPanelSettings sections, FullPanelPresentationSettings preferences, bool enabled)
    {
        var panel = FullPanelContentLayout.Resolve(sections, preferences);
        string title = panel.Choice switch
        {
            PanelLayoutChoice.Lyrics => "Panel.Preferences.LayoutLyrics",
            PanelLayoutChoice.Square => "Panel.FullPanel.SquareSleeve",
            PanelLayoutChoice.Wide => "Panel.FullPanel.PanoramicSleeve",
            _ => "DisplayModes.Full.Preset.Custom"
        };
        return new(SettingsSearchMode.FullPanel, title, panel.Width, panel.Height, panel.Cover,
            panel.Transport, panel.Audio, panel.Lyrics, panel.Square, false, false,
            enabled ? "Settings.Preview.Locate" : "Settings.Preview.PanelOff");
    }

    internal static CardPreviewLayout ForDesktop(DesktopCardSettings desktop)
    {
        var card = DesktopCardLayoutPolicy.Resolve(desktop);
        bool square = card.Style == DesktopCardStyle.SquareSleeve;
        return new(SettingsSearchMode.DesktopCard, $"DesktopCard.Style.{card.Style}",
            card.BaseWidth, card.BaseHeight, square || !desktop.HideArtwork, true, false,
            desktop.LyricsVisible, square, card.Style == DesktopCardStyle.PortraitVinyl,
            card.Style == DesktopCardStyle.MinimalLyricBar,
            desktop.IsOpen ? "Settings.Preview.Locate" :
            desktop.AutoShowOnSecondaryWhenPrimaryFullscreen ? "Settings.Preview.DesktopAuto" : "Settings.Preview.DesktopOff");
    }

    internal bool Desktop => Mode == SettingsSearchMode.DesktopCard;
    internal string LayoutTarget => Desktop ? "DesktopCard.Settings.Style.Title" : "Panel.Preferences.Layout";
    internal string CoverTarget => !Desktop ? "Panel.Preferences.HideArtwork" :
        Square ? LayoutTarget : "DesktopCard.Settings.HideArtwork.Title";
    internal string TextTarget => Desktop ? "DesktopCard.Settings.Lyrics.Title" :
        Lyrics ? LayoutTarget : "DisplayModes.Full.Row.MediaInfo.Title";
    internal string PlaybackTarget => Desktop ? LayoutTarget : "DisplayModes.Full.Row.MediaControls.Title";

    internal (double Width, double Height) Fit(double maxWidth, double maxHeight)
    {
        var scale = Math.Min(maxWidth / Width, maxHeight / Height);
        return (Width * scale, Height * scale);
    }
}
