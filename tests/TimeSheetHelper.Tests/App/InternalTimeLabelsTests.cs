using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Forecast;
using TimeSheetHelper.Forecast.Submission;

namespace TimeSheetHelper.Tests.App;

/// <summary>What the day panel says about internal time: to enter by hand in Forecast, never « Envoyé » while hours are missing.</summary>
public sealed class InternalTimeLabelsTests
{
    private static readonly DateOnly Week = new(2026, 11, 30);
    private static readonly DateOnly Day = Week.AddDays(2);

    private static readonly ForecastCapabilities All = new(ForecastCapability.Available, ForecastCapability.Available, ForecastCapability.Available, null);

    private static readonly Dictionary<int, ForecastTask> Tasks = new()
    {
        [1] = new ForecastTask { Id = 1, ExternalId = "T1001", ProjectName = "Alpha", TaskName = "Dev" },
        [7] = new ForecastTask { Id = 7, ExternalId = "Internal Time/Sport", ProjectName = "Internal Time", TaskName = "Sport" },
    };

    private static DayPlan Plan(DayStatus? previous, params ForecastRemoteEntry[] forecast)
    {
        var submission = previous is { } status
            ? new DaySubmission
            {
                WeekStart = Week, Date = Day, Status = status,
                Cells = [new DaySubmissionCell { ForecastTaskId = 1, SentHours = 4m, ForecastEntryId = "a1" }],
            }
            : null;
        return DayPlanner.Plan(Week, Day,
            [new TimesheetEntry { Date = Day, ForecastTaskId = 1, Hours = 4m }, new TimesheetEntry { Date = Day, ForecastTaskId = 7, Hours = 1m }],
            new ForecastDayRead(Day, forecast, true, null), submission, new HashSet<int>(), Tasks, All);
    }

    private static ForecastRemoteEntry Alpha => new(null, "T1001", Day, 4m, null, EntryId: "a1", ProjectName: "Alpha");

    private static ForecastRemoteEntry Sport => new(null, null, Day, 1m, null, EntryId: "n1", Notes: "Sport", ProjectName: InternalTime.NonProjectName);

    [Fact]
    public void A_sent_day_with_internal_time_to_enter_says_so_instead_of_sent()
    {
        var plan = Plan(DayStatus.Sent, Alpha);

        var label = DayStateLabels.Day(plan);
        Assert.Equal(("Temps interne à saisir", "warn"), (label.Label, label.Tone));
        Assert.Contains("à la main", DayStateLabels.Gate(plan.Gate).Reason);
    }

    [Fact]
    public void A_sent_day_whose_internal_time_is_in_Forecast_is_sent()
    {
        var plan = Plan(DayStatus.Sent, Alpha, Sport);

        Assert.Equal("Envoyé", DayStateLabels.Day(plan).Label);
    }

    [Fact]
    public void The_cell_note_tells_what_to_enter_by_hand()
    {
        var plan = Plan(null);
        var cell = plan.Cells.Single(c => c.ForecastTaskId == 7);

        Assert.Equal("1 h à saisir à la main dans Forecast (temps interne : le serveur Forecast ne peut pas l'écrire).", DayStateLabels.CellNote(cell, null));
    }

    [Fact]
    public void The_summary_counts_internal_time_apart()
    {
        var plan = Plan(null);

        Assert.Equal("1 à écrire · 0 déjà dans Forecast · 0 ignorée · 1 à saisir à la main · 0 non envoyée", DayStateLabels.Summary(plan));
    }
}
