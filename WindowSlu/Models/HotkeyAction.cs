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
        ReleaseAllClickThrough // Emergency: makes every managed window clickable again (appended to keep saved numbers)
    }
} 