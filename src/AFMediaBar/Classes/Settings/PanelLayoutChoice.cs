using AFMediaBar.Classes.Services.Layout;

namespace AFMediaBar.Classes.Settings;

/// <summary>卡片布局选项。自定义状态表示分区不符合任何预设。 / Card layouts, including custom section combinations.</summary>
public enum PanelLayoutChoice { Custom, Lyrics, Wide, Square }

/// <summary>卡片与设置页共用同一套布局规则。 / Layout rules shared by the player and settings.</summary>
internal static class PanelLayoutSelection
{
    internal static PanelLayoutChoice Read(AppSettings value) =>
        FullPanelContentLayout.Resolve(value.TaskbarExperience.FullPanel, value.FullPanelPresentation).Choice;

    internal static void Select(PanelLayoutChoice choice)
    {
        if (choice == PanelLayoutChoice.Custom || !Enum.IsDefined(choice)) return;
        bool lyrics = choice == PanelLayoutChoice.Lyrics;
        var experience = SettingsManager.Current.TaskbarExperience;
        var sections = experience.FullPanel;
        var required = sections with
        {
            MediaControlsVisible = !lyrics || sections.MediaControlsVisible,
            MediaInfoVisible = !lyrics || sections.MediaInfoVisible
        };
        if (required != sections)
            SettingsManager.SetTaskbarExperienceSettings(experience with { FullPanel = required });
        var panel = SettingsManager.Current.FullPanelPresentation;
        SettingsManager.SetFullPanelPresentationSettings(panel with
        {
            LyricsVisible = lyrics,
            SquareSleeve = lyrics ? panel.SquareSleeve : choice == PanelLayoutChoice.Square,
            HideArtwork = !lyrics ? false : panel.HideArtwork
        });
    }
}
