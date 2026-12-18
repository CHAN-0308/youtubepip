namespace YoutubePIP.Models;
public sealed class AppSettings
{
    public int PipX { get; set; } = 110;
    public int PipY { get; set; } = 110;
    public int PipWidth { get; set; } = 640;
    public int PipHeight { get; set; } = 390;
    public int CropX { get; set; }
    public int CropY { get; set; }
    public int CropWidth { get; set; }
    public int CropHeight { get; set; }
    public int OpacityPercent { get; set; } = 100;
    public bool AlwaysOnTop { get; set; } = true;
    public bool KeepAspectRatio { get; set; } = true;
    public bool ClickThrough { get; set; } = false;
    public bool ClockUse12Hour { get; set; } = false;
    public int ClickThroughShortcut { get; set; }
    public int HideWindowShortcut { get; set; } = 0;
    public bool PositionLocked { get; set; } = false;
    public bool WebtoonModeEnabled { get; set; } = false;
    public bool ShortsModeEnabled { get; set; } = false;
    public bool ShortcutsEnabled { get; set; } = false;
    public int ShortsNextShortcut { get; set; }
    public int ShortsPreviousShortcut { get; set; }
    public bool AutoReconnect { get; set; }
    public string LastSourceProcess { get; set; } = "";
    public string LastSourceTitle { get; set; } = "";
}
