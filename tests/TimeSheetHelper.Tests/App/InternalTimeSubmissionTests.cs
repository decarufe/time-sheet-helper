using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Forecast.Submission;

namespace TimeSheetHelper.Tests.App;

/// <summary>
/// Internal time through the day by day submission: never written (the MCP server cannot register time without a project), never a failed
/// send retried in a loop, and recognised once entered by hand in Forecast.
/// </summary>
public sealed class InternalTimeSubmissionTests : IDisposable
{
    private static readonly DateOnly Monday = DaySubmissionHost.Monday;

    private readonly DaySubmissionHost _host = new();

    private FakeForecastWriteApi Server => _host.Server;

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task The_project_hours_of_the_day_are_sent_and_internal_time_is_left_to_enter_by_hand()
    {
        await _host.SetDraftAsync(Monday, (_host.Dev, 2m), (_host.Sport, 1m));

        var result = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        var after = await _host.Service().PlanAsync(Monday);

        Assert.Equal((DayStatus.Sent, 1), (result.Status, result.Written));
        Assert.Equal([(3382, 120)], _host.ForecastOn(Monday));
        Assert.Equal(1, Server.Creates);
        Assert.Equal((DayGate.ManualPending, false), (after.Gate, after.IsReady));
        Assert.Equal(CellState.ManualToEnter, after.Cells.Single(c => c.ForecastTaskId == _host.Sport.Id).State);
        Assert.Equal("Temps interne à saisir", DayStateLabels.Day(after).Label);
    }

    [Fact]
    public async Task A_day_of_internal_time_only_is_never_sent_nor_retried()
    {
        await _host.SetDraftAsync(Monday, (_host.Sport, 1m));

        var first = await _host.Service().SendReadyAsync(Monday);
        var again = await _host.Service().SendReadyAsync(Monday);

        Assert.Empty(first.Sent);
        Assert.Empty(again.Sent);
        Assert.Equal(0, Server.WriteCount);
        var skipped = Assert.Single(again.SkippedDays);
        Assert.Equal(Monday, skipped.Date);
        Assert.Contains("à la main", skipped.Reason);
    }

    [Fact]
    public async Task Internal_time_entered_by_hand_in_Forecast_settles_the_day()
    {
        await _host.SetDraftAsync(Monday, (_host.Dev, 2m), (_host.Sport, 1m));
        await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        Server.AddNonProject(Monday, 1m, "Sport");

        var plan = await _host.Service().PlanAsync(Monday);

        Assert.Equal(CellState.ManualEntered, plan.Cells.Single(c => c.ForecastTaskId == _host.Sport.Id).State);
        Assert.Equal((DayStatus.Sent, DayGate.NothingNew), (plan.Status, plan.Gate));
        Assert.Equal("Envoyé", DayStateLabels.Day(plan).Label);
        Assert.Equal(1, Server.WriteCount);
    }
}
