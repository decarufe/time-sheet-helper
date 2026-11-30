using TimeSheetHelper.Collectors.Windows;
using TimeSheetHelper.Core.Activities;

namespace TimeSheetHelper.Tests;

public class TeamsCallDetectorTests
{
    private const string MainWindow = "Conversation | Nathalie Caron | Contoso Inc | moi@contoso.com | Microsoft Teams";
    private static readonly FocusTrackerOptions Options = new();

    private static WindowInfo Teams(string title, bool visible = true, string process = "ms-teams") => new(process, title, visible);

    [Fact]
    public void Main_window_with_the_signed_in_account_is_not_a_call()
    {
        Assert.Null(TeamsCallDetector.FindCallTitle([Teams(MainWindow)], Options));
    }

    [Fact]
    public void Meeting_window_beside_the_main_window_is_the_call_even_in_the_background()
    {
        var title = TeamsCallDetector.FindCallTitle([Teams(MainWindow), Teams("Daily Nexus | Microsoft Teams")], Options);

        Assert.Equal("Daily Nexus", title);
    }

    [Fact]
    public void Call_with_a_person_is_named_after_the_person()
    {
        Assert.Equal("Nathalie Caron", TeamsCallDetector.FindCallTitle([Teams("Nathalie Caron | Microsoft Teams")], Options));
    }

    [Fact]
    public void Hidden_windows_and_the_bare_product_window_are_not_calls()
    {
        Assert.Null(TeamsCallDetector.FindCallTitle(
            [Teams("Daily Nexus | Microsoft Teams", visible: false), Teams("Microsoft Teams"), Teams("GDI+ Window (ms-teams.exe)")],
            Options));
    }

    [Fact]
    public void Windows_of_other_processes_are_ignored()
    {
        Assert.Null(TeamsCallDetector.FindCallTitle([Teams("Daily Nexus | Microsoft Teams", process: "msedge")], Options));
    }

    [Fact]
    public void Classic_teams_process_is_recognised()
    {
        Assert.Equal("Revue de sprint", TeamsCallDetector.FindCallTitle([Teams("Revue de sprint | Microsoft Teams", process: "Teams")], Options));
    }

    [Theory]
    [InlineData("Notification | Microsoft Teams")]
    [InlineData("Sharing control bar | Microsoft Teams")]
    [InlineData("Chat | Nathalie Caron | Microsoft Teams")]
    [InlineData("Calendrier | Microsoft Teams")]
    public void Excluded_teams_windows_are_not_calls(string title)
    {
        Assert.Null(TeamsCallDetector.CallTitle(title, Options));
    }

    [Fact]
    public void Configured_patterns_add_exclusions_and_invalid_ones_exclude_nothing()
    {
        var options = new FocusTrackerOptions();
        options.TeamsCallExcludedTitlePatterns.Add("^Popout ");
        options.TeamsCallExcludedTitlePatterns.Add("([");

        Assert.Null(TeamsCallDetector.CallTitle("Popout Nathalie | Microsoft Teams", options));
        Assert.Equal("Daily", TeamsCallDetector.CallTitle("Daily | Microsoft Teams", options));
    }
}

public class CallSegmentTrackerTests
{
    private static readonly DateTime T0 = new(2026, 10, 5, 14, 0, 0, DateTimeKind.Utc);

    private readonly CallSegmentTracker _sut = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));

    [Fact]
    public void Call_end_writes_a_teams_call_meeting_segment_titled_after_the_call()
    {
        _sut.Observe("Daily Nexus", T0);
        var segment = Assert.Single(_sut.Observe(null, T0.AddMinutes(20)));

        Assert.Equal(ActivitySource.TeamsCall, segment.Source);
        Assert.Equal(CallSegmentTracker.CallKind, segment.Kind);
        Assert.Equal("Daily Nexus", segment.Subject);
        Assert.Equal("ms-teams", segment.ProcessName);
        Assert.Equal(TimeSpan.FromMinutes(20), segment.Duration);
        Assert.Null(_sut.CurrentTitle);
    }

    [Fact]
    public void Checkpoints_grow_the_same_row_and_keep_the_start_of_the_call()
    {
        _sut.Observe("Daily Nexus", T0);
        var first = Assert.Single(_sut.Checkpoint(T0.AddMinutes(1)));
        var second = Assert.Single(_sut.Checkpoint(T0.AddMinutes(2)));

        Assert.Same(first, second);
        Assert.Equal(T0, second.StartUtc);
        Assert.Equal(T0.AddMinutes(2), second.EndUtc);
        Assert.Equal("Daily Nexus", _sut.CurrentTitle);
        Assert.Equal(T0, _sut.CurrentSinceUtc);
    }

    [Fact]
    public void Call_resumed_within_the_merge_gap_extends_the_previous_row()
    {
        _sut.Observe("Daily Nexus", T0);
        var first = Assert.Single(_sut.Observe(null, T0.AddMinutes(5)));
        _sut.Observe("Daily Nexus", T0.AddMinutes(5).AddSeconds(20));
        var resumed = Assert.Single(_sut.Observe(null, T0.AddMinutes(10)));

        Assert.Same(first, resumed);
        Assert.Equal(T0.AddMinutes(10), resumed.EndUtc);
    }

    [Fact]
    public void Another_call_starts_a_new_row_and_a_blip_is_dropped()
    {
        _sut.Observe("Daily Nexus", T0);
        _sut.Observe("Nathalie Caron", T0.AddMinutes(5));
        var next = Assert.Single(_sut.Observe(null, T0.AddMinutes(6)));
        Assert.Equal("Nathalie Caron", next.Subject);

        _sut.Observe("Blip", T0.AddMinutes(7));
        Assert.Empty(_sut.Observe(null, T0.AddMinutes(7).AddSeconds(3)));
    }
}

public class TeamsCallRedactionTests
{
    private static readonly WindowInfo[] Windows = [new("ms-teams", "Entrevue RH | Microsoft Teams", true)];

    [Fact]
    public void Call_title_follows_the_privacy_settings_of_the_window_tracker()
    {
        Assert.Equal("Entrevue RH", TeamsCallDetector.Redact("Entrevue RH", Windows, new FocusTrackerOptions()));
        Assert.Equal(TeamsCallDetector.PrivateTitle,
            TeamsCallDetector.Redact("Entrevue RH", Windows, new FocusTrackerOptions { ExcludedTitleKeywords = ["entrevue"] }));
        Assert.Equal(TeamsCallDetector.PrivateTitle,
            TeamsCallDetector.Redact("Entrevue RH", Windows, new FocusTrackerOptions { ExcludedProcesses = ["MS-TEAMS"] }));
    }
}
