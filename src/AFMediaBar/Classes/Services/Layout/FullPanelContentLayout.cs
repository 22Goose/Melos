using AFMediaBar.Classes.Settings;

namespace AFMediaBar.Classes.Services.Layout;

/// <summary>展开卡片与设置预览共享的可见内容及尺寸。 / Content and geometry shared by the expanded card and its settings preview.</summary>
internal readonly record struct FullPanelContentLayout(
    bool Cover, bool Transport, bool Audio, bool Lyrics, bool Square, bool Compact,
    bool MediaInfo, double Width, double Height)
{
    internal bool Panoramic => Cover && Transport && !Lyrics && !Square;
    internal bool Caption => !Transport || Panoramic || (!Cover && !Lyrics);
    internal bool Dock => Transport || Audio;
    internal bool ShowTrackHeader(bool hasLyrics) => Lyrics && !Cover && (MediaInfo || !hasLyrics);
    internal PanelLayoutChoice Choice => !Transport ? PanelLayoutChoice.Custom
        : Lyrics ? PanelLayoutChoice.Lyrics
        : !Cover ? PanelLayoutChoice.Custom
        : Square ? PanelLayoutChoice.Square : PanelLayoutChoice.Wide;

    internal static FullPanelContentLayout Resolve(TaskbarFullPanelSettings sections,
        FullPanelPresentationSettings preferences, double availableWidth = double.PositiveInfinity)
    {
        sections = sections.Normalize();
        bool transport = sections.MediaControlsVisible;
        bool cover = sections.MediaInfoVisible && !preferences.HideArtwork;
        bool lyrics = preferences.LyricsVisible && transport;
        bool square = cover && transport && !lyrics && preferences.SquareSleeve;
        double wideWidth = Math.Clamp(availableWidth, 568, preferences.Compact ? 592 : 636);
        bool compact = preferences.Compact || wideWidth <= 592;
        double shortWidth = Math.Clamp(availableWidth, 432, compact ? 444 : 476);
        double width = square ? (compact ? 276 : 292) : cover && transport ? wideWidth : shortWidth;
        double height = !transport ? (compact ? 120 : 132)
            : square ? width + 82
            : cover ? (compact ? 214 : 224)
            : lyrics ? (compact ? 228 : 240)
            : (compact ? 152 : 164);

        return new(cover, transport, sections.AudioControlsVisible, lyrics, square, compact,
            sections.MediaInfoVisible, width, height);
    }
}
