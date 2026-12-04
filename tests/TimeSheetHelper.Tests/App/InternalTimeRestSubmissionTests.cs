using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Forecast;
using TimeSheetHelper.Forecast.Submission;

namespace TimeSheetHelper.Tests.App;

/// <summary>
/// Internal time sent through Forecast's REST API when an API key is configured: written once, changed and removed by its id, never over
/// hours typed by hand, and back to the manual entry when Forecast refuses it.
/// </summary>
public sealed class InternalTimeRestSubmissionTests : IDisposable
{
    private static readonly DateOnly Monday = DaySubmissionHost.Monday;

    /// <summary>Registers in the fake Forecast server, as the REST API would: the MCP read then finds a registration without project.</summary>
    private sealed class FakeRegistrar(FakeForecastWriteApi server) : IInternalTimeRegistrar
    {
        public List<string> Calls { get; } = [];

        public ForecastRestOutcome? Answer { get; set; }

        public bool IsAvailable => RefusedReason is null;

        public string? RefusedReason { get; private set; }

        public void Reset() => RefusedReason = null;

        public Task<ForecastRestResult> CreateAsync(int nonProjectTimeId, DateOnly date, decimal hours, string? notes, CancellationToken cancellationToken = default)
        {
            Calls.Add($"create {nonProjectTimeId} {date:yyyy-MM-dd} {hours:0.##} {notes}");
            if (Refuse() is { } refused)
                return Task.FromResult(refused);
            var entry = server.AddNonProject(date, hours, notes ?? "");
            return Task.FromResult(new ForecastRestResult(ForecastRestOutcome.Ok, entry.Id));
        }

        public Task<ForecastRestResult> UpdateAsync(string entryId, decimal hours, CancellationToken cancellationToken = default)
        {
            Calls.Add($"update {entryId} {hours:0.##}");
            server.ChangeElsewhere(entryId, hours);
            return Task.FromResult(new ForecastRestResult(ForecastRestOutcome.Ok, entryId));
        }

        public Task<ForecastRestResult> DeleteAsync(string entryId, CancellationToken cancellationToken = default)
        {
            Calls.Add($"delete {entryId}");
            server.Remove(entryId);
            return Task.FromResult(new ForecastRestResult(ForecastRestOutcome.Ok, entryId));
        }

        private ForecastRestResult? Refuse()
        {
            if (Answer is not ForecastRestOutcome.Refused)
                return null;
            RefusedReason = "Forecast refuse le temps interne par l'API.";
            return new ForecastRestResult(ForecastRestOutcome.Refused, null, "Time Registration is not allowed on Internal Time");
        }
    }

    private readonly DaySubmissionHost _host = new();
    private readonly FakeRegistrar _registrar;

    public InternalTimeRestSubmissionTests()
    {
        _registrar = new FakeRegistrar(_host.Server);
        _host.Registrar = _registrar;
        using var db = _host.Db();
        db.ForecastTasks.Single(t => t.Id == _host.Sport.Id).NonProjectTimeId = 11;
        db.SaveChanges();
    }

    private FakeForecastWriteApi Server => _host.Server;

    public void Dispose() => _host.Dispose();

    private async Task SetDraftAsync(decimal sport, string? notes = "Course")
    {
        await using var db = _host.Db();
        var draft = db.TimesheetDrafts.Single();
        db.Entry(draft).Collection(d => d.Entries).Load();
        draft.Entries.RemoveAll(e => e.Date == Monday);
        draft.Entries.Add(new TimesheetEntry { Date = Monday, ForecastTaskId = _host.Dev.Id, Hours = 2m });
        if (sport > 0)
            draft.Entries.Add(new TimesheetEntry { Date = Monday, ForecastTaskId = _host.Sport.Id, Hours = sport, Notes = notes });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Internal_time_is_written_through_the_REST_API_with_its_notes_and_the_day_is_sent()
    {
        await SetDraftAsync(1m);

        var result = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        var after = await _host.Service().PlanAsync(Monday);

        Assert.Equal(["create 11 2026-10-05 1 Course"], _registrar.Calls);
        Assert.Equal((DayStatus.Sent, 2), (result.Status, result.Written));
        Assert.Equal(1, Server.Creates); // the MCP server wrote the project hours only
        Assert.Equal((CellState.Unchanged, CellChannel.Rest), (after.Cells.Single(c => c.ForecastTaskId == _host.Sport.Id).State, after.Cells.Single(c => c.ForecastTaskId == _host.Sport.Id).Channel));
        Assert.Equal((DayGate.NothingNew, "Envoyé"), (after.Gate, DayStateLabels.Day(after).Label));
    }

    [Fact]
    public async Task A_second_send_writes_nothing()
    {
        await SetDraftAsync(1m);
        await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);

        var again = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);

        Assert.Equal(0, again.Written);
        Assert.Single(_registrar.Calls);
    }

    [Fact]
    public async Task A_change_of_the_draft_updates_then_removes_the_registration_by_its_id()
    {
        await SetDraftAsync(1m);
        await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        var id = Server.Entries.Single(e => e.TaskNumber == FakeForecastWriteApi.NonProject).Id;

        await SetDraftAsync(2m);
        var changed = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        await SetDraftAsync(0m);
        var removed = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);

        Assert.Equal(["create 11 2026-10-05 1 Course", $"update {id} 2", $"delete {id}"], _registrar.Calls);
        Assert.Equal((DayStatus.Sent, 1), (changed.Status, changed.Written));
        Assert.Equal((DayStatus.Sent, 1), (removed.Status, removed.Written));
        Assert.DoesNotContain(Server.Entries, e => e.TaskNumber == FakeForecastWriteApi.NonProject);
    }

    [Fact]
    public async Task Internal_time_typed_by_hand_before_is_never_written_again()
    {
        await SetDraftAsync(1m);
        Server.AddNonProject(Monday, 1m, "Sport");

        var result = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);

        Assert.Empty(_registrar.Calls);
        Assert.Equal((DayStatus.Sent, 1), (result.Status, result.Written));
    }

    [Fact]
    public async Task When_Forecast_refuses_internal_time_through_the_API_it_goes_back_to_the_manual_entry_without_retrying()
    {
        _registrar.Answer = ForecastRestOutcome.Refused;
        await SetDraftAsync(1m);

        var result = await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        var after = await _host.Service().PlanAsync(Monday);
        var ready = await _host.Service().SendReadyAsync(Monday);

        Assert.Single(_registrar.Calls);
        Assert.Equal(DayStatus.Sent, result.Status);
        Assert.Equal((CellState.ManualToEnter, DayGate.ManualPending), (after.Cells.Single(c => c.ForecastTaskId == _host.Sport.Id).State, after.Gate));
        Assert.Empty(ready.Sent);
        var journal = await _host.Service().GetJournalAsync(Monday);
        Assert.Contains(journal, j => j.Kind == JournalKind.Failed && j.Message.Contains("à la main", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_matched_category_internal_time_stays_to_enter_by_hand()
    {
        await using (var db = _host.Db())
        {
            db.ForecastTasks.Single(t => t.Id == _host.Sport.Id).NonProjectTimeId = null;
            await db.SaveChangesAsync();
        }
        await SetDraftAsync(1m);

        await _host.Service().SendAsync(Monday, DaySubmissionHost.NoResolutions);
        var after = await _host.Service().PlanAsync(Monday);

        Assert.Empty(_registrar.Calls);
        Assert.Equal(DayGate.ManualPending, after.Gate);
    }
}
