using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.Core.Forecast;

namespace TimeSheetHelper.Tests.App;

/// <summary>The week grid: lines to enter by hand apart, the comments as tooltip, the note copied on click.</summary>
public sealed class WeekGridLabelsTests
{
    private static readonly ForecastTask Project = new() { ExternalId = "T1001", ProjectName = "Alpha", TaskName = "Dev" };

    private static ForecastTask Internal(int? category = null) =>
        new() { ExternalId = "Internal Time/Sport", ProjectName = "Internal Time", TaskName = "Sport", NonProjectTimeId = category };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_project_task_is_sent_to_Forecast(bool restAvailable) =>
        Assert.False(WeekGridLabels.IsManualEntry(Project, restAvailable));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Internal_time_without_category_is_entered_by_hand(bool restAvailable) =>
        Assert.True(WeekGridLabels.IsManualEntry(Internal(), restAvailable));

    [Fact]
    public void Internal_time_matched_to_a_category_is_sent_when_the_REST_API_is_available() =>
        Assert.False(WeekGridLabels.IsManualEntry(Internal(11), restAvailable: true));

    [Fact]
    public void Internal_time_matched_to_a_category_is_entered_by_hand_when_the_REST_API_is_unavailable() =>
        Assert.True(WeekGridLabels.IsManualEntry(Internal(11), restAvailable: false));

    [Fact]
    public void An_unknown_task_is_sent() =>
        Assert.False(WeekGridLabels.IsManualEntry(null, restAvailable: false));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_cell_without_comment_has_no_tooltip(string? notes) =>
        Assert.Null(WeekGridLabels.CellTooltip(notes));

    [Fact]
    public void The_tooltip_is_the_comments_only() =>
        Assert.Equal("Revue PR ; Démo", WeekGridLabels.CellTooltip("  Revue PR ; Démo "));

    [Fact]
    public void The_copy_reports_the_note_or_that_there_is_none()
    {
        Assert.Equal("Commentaire copié : « Revue PR ; Démo »", WeekGridLabels.CopiedMessage("Revue PR ; Démo"));
        Assert.Equal("Aucun commentaire à copier pour cette cellule.", WeekGridLabels.CopiedMessage(" "));
    }

    [Fact]
    public void Screen_readers_hear_whether_the_hours_have_a_comment_to_copy()
    {
        Assert.Equal("Copier le commentaire.", WeekGridLabels.CopyHint("Revue PR"));
        Assert.Equal("Aucun commentaire.", WeekGridLabels.CopyHint(" "));
    }
}
