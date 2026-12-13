namespace AFMediaBar.Classes.Services.Layout;

/// <summary>区分用户收起、空间不足和临时查看。 / Separate explicit collapse, limited space and a temporary preview.</summary>
internal readonly record struct SettingsPreviewState(bool Collapsed, bool Compact, bool Temporary)
{
    // 屏幕选择按钮高 80 DIP，上下各留 12 DIP。 / Allow the 80 DIP monitor button and 12 DIP above and below.
    internal const double MinimumSettingsHeight = 80 + 2 * 12;

    internal bool Visible => !Collapsed && (!Compact || Temporary);

    // 始终按预览展开时的剩余高度判断，收起后让出的空间不能参与下一次判定。
    // Always use the space with the preview in place, never the extra room from hiding it.
    internal SettingsPreviewState Fit(double heightWithPreview, bool focusInPreview)
    {
        bool compact = heightWithPreview < MinimumSettingsHeight;
        return compact == Compact ? this : new(Collapsed, compact, compact && focusInPreview && !Collapsed);
    }

    internal SettingsPreviewState Toggle() => new(Visible, Compact, Compact && !Visible);

    internal SettingsPreviewState ReturnToSettings() => this with { Temporary = false };
}
