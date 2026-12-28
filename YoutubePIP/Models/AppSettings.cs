namespace YoutubePIP.Models;
public sealed class AppSettings
{
    // Saving an unrelated preference while disconnected must not activate a stale view.
    internal AppSettings WithSavedView(AppSettings previous)
    {
        var copy = (AppSettings)MemberwiseClone();
        if (RestoreLastCrop)
        {
            copy.CropX = previous.CropX;
            copy.CropY = previous.CropY;
            copy.CropWidth = previous.CropWidth;
            copy.CropHeight = previous.CropHeight;
            copy.CropSourceWidth = previous.CropSourceWidth;
            copy.CropSourceHeight = previous.CropSourceHeight;
            copy.CropFromVideoFit = previous.CropFromVideoFit;
        }
        if (RestoreSourceControl) copy.WebtoonModeEnabled = previous.WebtoonModeEnabled;
        return copy;
    }

    public int PipX { get; set; } = 110;
    public int PipY { get; set; } = 110;
    public int PipWidth { get; set; } = 640;
    public int PipHeight { get; set; } = 390;
    public int CropX { get; set; }
    public int CropY { get; set; }
    public int CropWidth { get; set; }
    public int CropHeight { get; set; }
    private int _scrollSensitivity = 100;
    public int ScrollSensitivity
    {
        get => _scrollSensitivity;
        set => _scrollSensitivity = Math.Clamp(value, 50, 200);
    }
    public int OpacityPercent { get; set; } = 100;
    public bool AlwaysOnTop { get; set; } = true;
    public bool KeepAspectRatio { get; set; } = true;
    public bool ClickThrough { get; set; } = false;
    public bool ClockUse12Hour { get; set; } = false;
    public int ClickThroughShortcut { get; set; }
    public int SourceControlShortcut { get; set; }
    public bool RestorePipSize { get; set; }
    public bool RestoreLastCrop { get; set; } = true;
    public bool RestoreSourceControl { get; set; }
    public bool KeepDiscordVideoActive { get; set; } = true;
    public bool PauseOnHide { get; set; } = true;
    public int PlayPauseShortcut { get; set; }
    public int SeekBackwardShortcut { get; set; }
    public int SeekForwardShortcut { get; set; }
    public int CropSourceWidth { get; set; }
    public int CropSourceHeight { get; set; }
    public bool CropFromVideoFit { get; set; }
    public int HideWindowShortcut { get; set; } = 0;
    public bool PositionLocked { get; set; } = false;
    public bool WebtoonModeEnabled { get; set; } = false;
    public bool ShortcutsEnabled { get; set; } = false;
    public bool VideoShortcutsInNormalMode { get; set; }
    public int ShortsNextShortcut { get; set; }
    public int ShortsPreviousShortcut { get; set; }
    public bool AutoReconnect { get; set; }
    public string LastSourceProcess { get; set; } = "";
    public string LastSourceTitle { get; set; } = "";
}
