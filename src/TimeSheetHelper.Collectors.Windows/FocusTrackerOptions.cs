namespace TimeSheetHelper.Collectors.Windows;

public sealed class FocusTrackerOptions
{
    public const string SectionName = "FocusTracker";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan IdleThreshold { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan MinSegmentDuration { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan MergeGap { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan CheckpointInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Processes whose title and files are never recorded (only the process name is kept).</summary>
    public List<string> ExcludedProcesses { get; set; } = [];

    /// <summary>Case-insensitive keywords that redact a window title when present.</summary>
    public List<string> ExcludedTitleKeywords { get; set; } = [];

    /// <summary>
    /// Turns off the recording of Teams calls and meetings in progress (their own window, even while another window has
    /// the focus). A negative flag so the unchecked box of the settings page matches the default.
    /// </summary>
    public bool IgnoreTeamsCalls { get; set; }

    /// <summary>Process names of Teams (new and classic), without ".exe".</summary>
    public List<string> TeamsProcesses { get; set; } = ["ms-teams", "Teams"];

    /// <summary>Last segment of the title of every Teams window (" | " separated).</summary>
    public List<string> TeamsTitleSuffixes { get; set; } = ["Microsoft Teams"];

    /// <summary>
    /// Case-insensitive regexes: a Teams window whose title (without " | Microsoft Teams") matches one is not a call
    /// (pop-out chats, notifications, sharing toolbar...). Configured patterns are added to these defaults.
    /// </summary>
    public List<string> TeamsCallExcludedTitlePatterns { get; set; } =
    [
        "^(Notification|Teams notification|Notifications)$",
        "(Sharing control bar|Barre de contrôle du partage|Barre d'outils de partage)",
        "^(Chat|Conversation|Activité|Activity|Calendrier|Calendar|Équipes|Teams|Fichiers|Files)( \\||$)",
    ];

    /// <summary>
    /// Per-process regexes applied to the window title. Named groups "file" and "folder" are extracted
    /// when no better source (COM, extension) knows the file. Key is the process name without ".exe".
    /// </summary>
    public Dictionary<string, string> TitlePatterns { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Code"] = @"^(?:● )?(?<file>.+?) - (?<folder>.+?) - Visual Studio Code",
        ["devenv"] = @"^(?<folder>.+?) - Microsoft Visual Studio",
        ["notepad"] = @"^\*?(?<file>.+?) - Notepad",
    };
}
