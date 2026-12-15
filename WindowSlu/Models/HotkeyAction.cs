namespace WindowSlu.Models
{
    public enum HotkeyAction
    {
        None,
        SetOpacity,
        IncreaseOpacity,
        DecreaseOpacity,
        ToggleTopMost,
        ToggleClickThrough,
        SetAllTo80,
        ApplyPreset, // プリセット適用（ParameterにプリセットインデックスまたはPresetIdを使用）
        ReleaseAllClickThrough, // Emergency: makes every managed window clickable again (appended to keep saved numbers)
        ApplyDisplayPreset, // Display preset hotkey (PresetId is the display preset's ID); appended to keep saved numbers
        RestoreDisplaySettings // Goes back to the display settings before the latest display preset
    }
} 