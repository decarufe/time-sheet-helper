using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Forecast;
using TimeSheetHelper.Forecast.Submission;

namespace TimeSheetHelper.Tests;

/// <summary>
/// Internal time written through Forecast's REST API (an API key is configured and the task is matched to its category): its cells are
/// created, changed and removed like the others, never over what was typed by hand, never on an approved registration.
/// </summary>
public sealed class DayPlannerInternalTimeRestTests
{
    private static readonly DateOnly Week = new(2026, 11, 30);
    private static readonly DateOnly Day = Week.AddDays(2);

    /// <summary>The MCP server offers nothing but creation: the REST API does not depend on it.</summary>
    private static readonly ForecastCapabilities McpCreateOnly = new(
        ForecastCapability.Available, ForecastCapability.Unavailable, ForecastCapability.Unavailable, "Pas de modification.");

    private static readonly IReadOnlySet<int> Rest = new HashSet<int> { 7 };

    private readonly Dictionary<int, ForecastTask> _tasks = new()
    {
        [1] = new ForecastTask { Id = 1, ExternalId = "T1001", ProjectName = "Alpha", TaskName = "Dev" },
        [7] = new ForecastTask { Id = 7, ExternalId = "Internal Time/Sport", ProjectName = "Internal Time", TaskName = "Sport", NonProjectTimeId = 11 },
        [8] = new ForecastTask { Id = 8, ExternalId = "Internal Time/Formation", ProjectName = "Internal Time", TaskName = "Formation" },
    };

    private static TimesheetEntry Draft(int taskId, decimal hours) => new() { Date = Day, ForecastTaskId = taskId, Hours = hours };

    private static ForecastRemoteEntry NonProject(decimal hours, string entryId, string? approval = null) =>
        new(null, null, Day, hours, null, EntryId: entryId, ApprovalStatus: approval, ProjectName: InternalTime.NonProjectName);

    private static ForecastDayRead Read(params ForecastRemoteEntry[] entries) => new(Day, entries, true, null);

    private static DaySubmission Sent(params (int TaskId, decimal Hours, string? EntryId)[] cells) => new()
    {
        WeekStart = Week, Date = Day, Status = DayStatus.Sent,
        Cells = cells.Select(c => new DaySubmissionCell { ForecastTaskId = c.TaskId, SentHours = c.Hours, ForecastEntryId = c.EntryId }).ToList(),
    };

    private DayPlan Plan(IReadOnlyList<TimesheetEntry> draft, ForecastDayRead forecast, DaySubmission? previous = null) =>
        DayPlanner.Plan(Week, Day, draft, forecast, previous, new HashSet<int>(), _tasks, McpCreateOnly, Rest);

    private static CellPlan Cell(DayPlan plan, int taskId) => plan.Cells.Single(c => c.ForecastTaskId == taskId);

    [Fact]
    public void Internal_time_absent_from_Forecast_is_created_through_the_REST_API()
    {
        var plan = Plan([Draft(7, 1m)], Read());

        Assert.Equal((CellState.New, CellOperation.Create, CellChannel.Rest), (Cell(plan, 7).State, Cell(plan, 7).Operation, Cell(plan, 7).Channel));
        Assert.Equal((DayGate.Send, true), (plan.Gate, plan.IsReady));
    }

    [Fact]
    public void The_registration_the_application_wrote_is_recognised_by_its_id()
    {
        var plan = Plan([Draft(7, 1m)], Read(NonProject(1m, "n1")), Sent((7, 1m, "n1")));

        Assert.Equal((CellState.Unchanged, CellOperation.None, "n1"), (Cell(plan, 7).State, Cell(plan, 7).Operation, Cell(plan, 7).ForecastEntryId));
        Assert.Equal(DayGate.NothingNew, plan.Gate);
    }

    [Fact]
    public void A_changed_draft_updates_the_registration_even_when_the_MCP_server_cannot()
    {
        var plan = Plan([Draft(7, 2m)], Read(NonProject(1m, "n1")), Sent((7, 1m, "n1")));

        Assert.Equal((CellState.Modified, CellOperation.Update, CellChannel.Rest), (Cell(plan, 7).State, Cell(plan, 7).Operation, Cell(plan, 7).Channel));
    }

    [Fact]
    public void Internal_time_removed_from_the_draft_removes_its_registration()
    {
        var plan = Plan([Draft(1, 1m)], Read(NonProject(1m, "n1")), Sent((7, 1m, "n1")));

        Assert.Equal((CellState.Deleted, CellOperation.Delete), (Cell(plan, 7).State, Cell(plan, 7).Operation));
    }

    [Fact]
    public void Internal_time_already_typed_by_hand_is_never_created_again()
    {
        var plan = Plan([Draft(7, 1m)], Read(NonProject(1m, "hand")));

        Assert.Equal((CellState.ManualEntered, CellOperation.None), (Cell(plan, 7).State, Cell(plan, 7).Operation));
        Assert.Equal(DayGate.NothingNew, plan.Gate);
    }

    [Fact]
    public void Internal_time_partly_typed_by_hand_is_left_to_complete_by_hand()
    {
        var plan = Plan([Draft(7, 1m)], Read(NonProject(0.5m, "hand")));

        Assert.Equal((CellState.ManualToEnter, CellOperation.None), (Cell(plan, 7).State, Cell(plan, 7).Operation));
    }

    [Fact]
    public void An_approved_registration_is_never_changed()
    {
        var plan = Plan([Draft(7, 2m)], Read(NonProject(1m, "n1", "APPROVED")), Sent((7, 1m, "n1")));

        Assert.Equal((CellState.Modified, CellOperation.None), (Cell(plan, 7).State, Cell(plan, 7).Operation));
        Assert.NotNull(Cell(plan, 7).BlockedReason);
    }

    [Fact]
    public void A_category_the_REST_API_cannot_write_stays_to_enter_by_hand_beside_one_it_can()
    {
        var plan = Plan([Draft(7, 1m), Draft(8, 2m)], Read());

        Assert.Equal((CellState.New, CellOperation.Create), (Cell(plan, 7).State, Cell(plan, 7).Operation));
        Assert.Equal((CellState.ManualToEnter, CellChannel.Mcp), (Cell(plan, 8).State, Cell(plan, 8).Channel));
        Assert.Equal(DayGate.Send, plan.Gate);
    }

    [Fact]
    public void Internal_time_written_through_the_REST_API_counts_in_the_fingerprint()
    {
        var withRest = DayPlanner.Plan(Week, Day, [Draft(7, 1m)], Read(), null, new HashSet<int>(), _tasks, McpCreateOnly, Rest);
        var byHand = DayPlanner.Plan(Week, Day, [Draft(7, 1m)], Read(), null, new HashSet<int>(), _tasks, McpCreateOnly);

        Assert.NotEqual(byHand.CurrentFingerprint, withRest.CurrentFingerprint);
    }
}
