using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Forecast;
using TimeSheetHelper.Forecast.Submission;

namespace TimeSheetHelper.Tests;

/// <summary>
/// Internal time (no project, no task number) cannot be written through the MCP server: its cells are entered by hand in Forecast, never
/// sent, and recognised as a group against the registrations without project of the day.
/// </summary>
public sealed class DayPlannerInternalTimeTests
{
    private static readonly DateOnly Week = new(2026, 11, 30);
    private static readonly DateOnly Day = Week.AddDays(2);

    private static readonly ForecastCapabilities All = new(ForecastCapability.Available, ForecastCapability.Available, ForecastCapability.Available, null);

    private readonly Dictionary<int, ForecastTask> _tasks = new()
    {
        [1] = new ForecastTask { Id = 1, ExternalId = "T1001", ProjectName = "Alpha", TaskName = "Dev" },
        [7] = new ForecastTask { Id = 7, ExternalId = "Internal Time/Sport", ProjectName = "Internal Time", TaskName = "Sport" },
        [8] = new ForecastTask { Id = 8, ExternalId = "Internal Time/Formation", ProjectName = "Internal Time", TaskName = "Formation" },
    };

    private static TimesheetEntry Draft(int taskId, decimal hours) => new() { Date = Day, ForecastTaskId = taskId, Hours = hours };

    private static ForecastRemoteEntry NonProject(decimal hours, string notes = "Sport", string entryId = "n1") =>
        new(null, null, Day, hours, null, EntryId: entryId, Notes: notes, ProjectName: "Non-project time");

    private static ForecastRemoteEntry Alpha(decimal hours) => new(null, "T1001", Day, hours, null, EntryId: "a1", ProjectName: "Alpha");

    private static ForecastDayRead Read(params ForecastRemoteEntry[] entries) => new(Day, entries, true, null);

    private DayPlan Plan(IReadOnlyList<TimesheetEntry> draft, ForecastDayRead forecast, DaySubmission? previous = null, IReadOnlySet<int>? ignored = null) =>
        DayPlanner.Plan(Week, Day, draft, forecast, previous, ignored ?? new HashSet<int>(), _tasks, All);

    private static CellPlan Cell(DayPlan plan, int taskId) => plan.Cells.Single(c => c.ForecastTaskId == taskId);

    [Fact]
    public void Internal_time_absent_from_Forecast_is_to_enter_by_hand_and_never_sent()
    {
        var plan = Plan([Draft(7, 1m)], Read());

        var cell = Cell(plan, 7);
        Assert.Equal((CellState.ManualToEnter, CellOperation.None, (string?)null), (cell.State, cell.Operation, cell.BlockedReason));
        Assert.Equal((DayGate.ManualPending, false), (plan.Gate, plan.IsReady));
    }

    [Fact]
    public void Internal_time_entered_by_hand_in_Forecast_is_recognised()
    {
        var plan = Plan([Draft(7, 1m)], Read(NonProject(1m)));

        var cell = Cell(plan, 7);
        Assert.Equal((CellState.ManualEntered, CellOperation.None, (decimal?)1m), (cell.State, cell.Operation, cell.ForecastHours));
        Assert.Equal(DayGate.NothingNew, plan.Gate);
    }

    [Fact]
    public void Internal_time_is_compared_as_a_group_because_Forecast_does_not_tell_the_category()
    {
        var entered = Plan([Draft(7, 1m), Draft(8, 2m)], Read(NonProject(2m, "Formation", "n1"), NonProject(1m, "Sport", "n2")));
        var missing = Plan([Draft(7, 1m), Draft(8, 2m)], Read(NonProject(2m)));

        Assert.All(entered.Cells, c => Assert.Equal(CellState.ManualEntered, c.State));
        Assert.All(entered.Cells, c => Assert.Equal(3m, c.ForecastHours));
        Assert.All(missing.Cells, c => Assert.Equal(CellState.ManualToEnter, c.State));
        Assert.All(missing.Cells, c => Assert.Equal(2m, c.ForecastHours));
    }

    [Fact]
    public void More_internal_time_in_Forecast_than_in_the_draft_counts_as_entered()
    {
        var plan = Plan([Draft(7, 1m)], Read(NonProject(1.5m)));

        Assert.Equal(CellState.ManualEntered, Cell(plan, 7).State);
    }

    [Fact]
    public void Project_work_of_the_same_day_is_still_sent_and_internal_time_does_not_hold_it_back()
    {
        var plan = Plan([Draft(1, 4m), Draft(7, 1m)], Read());

        Assert.Equal((CellState.New, CellOperation.Create), (Cell(plan, 1).State, Cell(plan, 1).Operation));
        Assert.Equal(CellState.ManualToEnter, Cell(plan, 7).State);
        Assert.Equal((DayGate.Send, true), (plan.Gate, plan.IsReady));
    }

    [Fact]
    public void A_sent_day_with_internal_time_left_to_enter_is_pending_not_resumed()
    {
        var previous = new DaySubmission
        {
            WeekStart = Week, Date = Day, Status = DayStatus.Sent,
            Cells = [new DaySubmissionCell { ForecastTaskId = 1, SentHours = 4m, ForecastEntryId = "a1" }],
        };

        var plan = Plan([Draft(1, 4m), Draft(7, 1m)], Read(Alpha(4m)), previous);

        Assert.Equal(CellState.Unchanged, Cell(plan, 1).State);
        Assert.Equal((DayStatus.Sent, DayGate.ManualPending, false), (plan.Status, plan.Gate, plan.IsReady));
    }

    [Fact]
    public void Registrations_without_project_are_never_attributed_to_project_tasks()
    {
        var plan = Plan([Draft(1, 1m)], Read(NonProject(1m)));

        Assert.Equal((CellState.New, CellOperation.Create, (decimal?)null), (Cell(plan, 1).State, Cell(plan, 1).Operation, Cell(plan, 1).ForecastHours));
    }

    [Fact]
    public void Internal_time_is_left_out_of_the_fingerprint()
    {
        var with = Plan([Draft(1, 4m), Draft(7, 1m)], Read());
        var without = Plan([Draft(1, 4m)], Read());

        Assert.Equal(without.CurrentFingerprint, with.CurrentFingerprint);
    }

    [Fact]
    public void An_internal_task_excluded_from_the_submission_stays_ignored()
    {
        var plan = Plan([Draft(7, 1m)], Read(), ignored: new HashSet<int> { 7 });

        Assert.Equal(CellState.Ignored, Cell(plan, 7).State);
        Assert.Equal(DayGate.NothingToSend, plan.Gate);
    }

    [Fact]
    public void Every_cell_carries_the_notes_of_the_draft_to_copy_into_Forecast()
    {
        var plan = Plan(
        [
            new TimesheetEntry { Date = Day, ForecastTaskId = 7, Hours = 0.5m, Notes = "Course" },
            new TimesheetEntry { Date = Day, ForecastTaskId = 7, Hours = 0.5m, Notes = " Yoga " },
            new TimesheetEntry { Date = Day, ForecastTaskId = 7, Hours = 0.25m, Notes = "Course" },
            new TimesheetEntry { Date = Day, ForecastTaskId = 1, Hours = 1m, Notes = "Dev" },
        ], Read());

        Assert.Equal("Course ; Yoga", Cell(plan, 7).Notes);
        Assert.Equal("Dev", Cell(plan, 1).Notes);
    }

    [Fact]
    public void An_incomplete_read_compares_nothing()
    {
        var plan = Plan([Draft(7, 1m)], new ForecastDayRead(Day, [], false, "tronqué"));

        Assert.Equal(CellState.NotAttempted, Cell(plan, 7).State);
        Assert.Equal(DayGate.ReadForecastFirst, plan.Gate);
    }
}
