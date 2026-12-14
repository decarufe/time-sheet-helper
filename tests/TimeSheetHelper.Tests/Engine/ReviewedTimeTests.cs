using Microsoft.EntityFrameworkCore;
using TimeSheetHelper.Core.Activities;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Rules;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Engine;
using TimeSheetHelper.Engine.Allocation;
using TimeSheetHelper.Engine.Proposals;

namespace TimeSheetHelper.Tests.Engine;

/// <summary>Observed time (what the activity saw) against confirmed time (what the user validated): only the latter reaches the draft.</summary>
public sealed class ReviewedTimeTests : IAsyncLifetime
{
    private static readonly DateOnly Tuesday = Fx.Monday.AddDays(1);

    private EngineTestHost _host = null!;
    private WeekService _sut = null!;
    private ForecastTask _dev = null!;
    private ForecastTask _support = null!;

    public async Task InitializeAsync()
    {
        _host = new EngineTestHost();
        _sut = _host.Get<WeekService>();
        _dev = await _host.AddTaskAsync("Contoso", "Dev");
        _support = await _host.AddTaskAsync("Contoso", "Support");
        await _host.AddRuleAsync(RuleField.Repo, RuleOperator.Equals, "contoso/api", _dev.Id);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static ActivityEvent Code(DateTime start, DateTime end, string repo) =>
        Fx.Act(ActivitySource.VsCode, start, end, a => { a.Repo = repo; a.Title = "Program.cs - " + repo; a.ProcessName = "Code"; });

    private async Task<DayProposal> MondayAsync() => (await _sut.GetWeekAsync(Fx.Monday)).Days[0];

    [Fact]
    public async Task Predicted_time_is_observed_and_to_review_and_never_reaches_the_draft()
    {
        await _host.AddActivitiesAsync(Code(Fx.Mon(9), Fx.Mon(11), "contoso/api"));

        var monday = await MondayAsync();

        Assert.Equal((0m, 2m, 2m, 0m), (monday.ConfirmedHours, monday.ObservedHours, monday.UnreviewedHours, monday.UnclassifiedHours));
        var dev = Assert.Single(monday.Tasks);
        Assert.Equal((0m, 2m, 2m), (dev.ConfirmedHours, dev.ObservedHours, dev.PendingHours));
        Assert.False(monday.IsReviewed);
        Assert.Empty((await _sut.RebuildDraftAsync(Fx.Monday)).Draft.Entries);
        Assert.Equal(2m, await _host.Get<IDayReview>().GetUnreviewedHoursAsync(Fx.Monday));
    }

    [Fact]
    public async Task Confirming_moves_time_from_observed_to_confirmed_and_moving_it_keeps_it_observed_where_the_activity_saw_it()
    {
        await _host.AddActivitiesAsync(Code(Fx.Mon(9), Fx.Mon(11), "contoso/api"));

        await _sut.AssignSlotStartsAsync([Fx.Mon(9), Fx.Mon(9, 15), Fx.Mon(9, 30), Fx.Mon(9, 45)], _dev.Id);
        await _sut.AssignSlotStartsAsync([Fx.Mon(10), Fx.Mon(10, 15)], _support.Id);
        await _sut.AssignSlotStartsAsync([Fx.Mon(10, 30)], null);

        var monday = await MondayAsync();
        var dev = monday.Tasks.Single(t => t.ForecastTaskId == _dev.Id);
        var support = monday.Tasks.Single(t => t.ForecastTaskId == _support.Id);

        Assert.Equal((1m, 2m, 0.25m), (dev.ConfirmedHours, dev.ObservedHours, dev.PendingHours));
        Assert.Equal((0.5m, 0m, 0m), (support.ConfirmedHours, support.ObservedHours, support.PendingHours));
        Assert.Equal((1.5m, 2m, 0.25m), (monday.ConfirmedHours, monday.ObservedHours, monday.UnreviewedHours));

        var entries = (await _sut.RebuildDraftAsync(Fx.Monday)).Draft.Entries;
        Assert.Equal(
            [(_dev.Id, 1m), (_support.Id, 0.5m)],
            entries.OrderBy(e => e.ForecastTaskId).Select(e => (e.ForecastTaskId, e.Hours)));
    }

    [Fact]
    public async Task A_day_is_reviewed_once_every_observed_slot_is_confirmed_or_rejected()
    {
        await _host.AddActivitiesAsync(
            Code(Fx.Mon(9), Fx.Mon(10), "contoso/api"),
            Code(Fx.Mon(14), Fx.Mon(14, 30), "fabrikam/web"));

        var before = await MondayAsync();
        Assert.Equal((1.5m, 0.5m), (before.UnreviewedHours, before.UnclassifiedHours));

        await _host.ConfirmPredictionsAsync(Fx.Monday);
        await _sut.AssignSlotStartsAsync([Fx.Mon(14), Fx.Mon(14, 15)], null);

        var after = await MondayAsync();
        Assert.Equal((1m, 1.5m, 0m, 0m), (after.ConfirmedHours, after.ObservedHours, after.UnreviewedHours, after.UnclassifiedHours));
        Assert.True(after.IsReviewed);
    }

    [Fact]
    public async Task The_daily_objective_counts_confirmed_time_only()
    {
        await _host.AddActivitiesAsync(Code(Fx.Mon(9), Fx.Mon(17), "contoso/api"));

        Assert.Equal(DayFlag.UnderTarget, (await MondayAsync()).Flag);

        await _host.ConfirmPredictionsAsync(Fx.Monday);
        Assert.Equal(DayFlag.Ok, (await MondayAsync()).Flag);
    }

    [Fact]
    public void Summarize_counts_each_kind_of_slot_once()
    {
        var start = Fx.Mon(9);
        SlotAssignment Slot(int quarter, SlotKind kind, int? task, int? observed, string? group = null) =>
            new(start.AddMinutes(15 * quarter), kind, task, null, 1.0, [], [], TimeSpan.Zero, ObservedTaskId: observed, ObservedGroupKey: group);
        var slots = new List<SlotAssignment>
        {
            Slot(0, SlotKind.Activity, 1, 1),                    // pending on 1
            Slot(1, SlotKind.Override, 1, 1),                    // confirmed on 1
            Slot(2, SlotKind.Override, 2, 1),                    // moved: observed on 1, confirmed on 2
            Slot(3, SlotKind.Override, 2, null),                 // entered by hand
            Slot(4, SlotKind.ExcludedByOverride, null, 1),       // rejected, still observed
            Slot(5, SlotKind.Activity, null, null, "g"),         // unclassified
            Slot(6, SlotKind.Removed, null, null),
            Slot(7, SlotKind.Empty, null, null),
        };

        var day = WeekProposalBuilder.Summarize(Fx.Monday, slots, 8m);

        var one = day.Tasks.Single(t => t.ForecastTaskId == 1);
        var two = day.Tasks.Single(t => t.ForecastTaskId == 2);
        Assert.Equal((0.25m, 1m, 0.25m), (one.ConfirmedHours, one.ObservedHours, one.PendingHours));
        Assert.Equal((0.5m, 0m, 0m), (two.ConfirmedHours, two.ObservedHours, two.PendingHours));
        Assert.Equal((0.75m, 1.25m, 0.5m, 0.25m), (day.ConfirmedHours, day.ObservedHours, day.UnreviewedHours, day.UnclassifiedHours));
        Assert.Equal(7.25m, day.Gap);
    }

    // ── Days sent before confirmations existed ─────────────────────────────────────────────────────

    [Fact]
    public async Task The_days_already_sent_have_their_predictions_confirmed_once_without_teaching_the_engine()
    {
        await _host.AddActivitiesAsync(
            Code(Fx.Mon(9), Fx.Mon(11), "contoso/api"),
            Code(Fx.Mon(14), Fx.Mon(14, 30), "fabrikam/web"),
            Code(Fx.Local(Tuesday, 9), Fx.Local(Tuesday, 10), "contoso/api"));
        await using (var db = _host.Db())
        {
            db.DaySubmissions.Add(new DaySubmission { WeekStart = Fx.Monday, Date = Fx.Monday, Status = DayStatus.Sent, SentUtc = Fx.Mon(18) });
            await db.SaveChangesAsync();
        }
        var migration = _host.Get<SentDaysConfirmation>();

        Assert.Equal(8, await migration.ApplyAsync());

        var monday = await MondayAsync();
        Assert.Equal((2m, 0.5m), (monday.ConfirmedHours, monday.UnreviewedHours)); // unclassified time was never sent: still to review
        var tuesday = (await _sut.GetWeekAsync(Fx.Monday)).Days[1];
        Assert.Equal((0m, 1m), (tuesday.ConfirmedHours, tuesday.UnreviewedHours)); // never sent: untouched
        await using (var db = _host.Db())
        {
            Assert.Empty(db.AssignmentFeedback);
            Assert.All(db.SlotOverrides, o => Assert.Null(o.Notes));
            Assert.Single(db.DataMigrations);
        }

        await _sut.ClearSlotStartsAsync([Fx.Mon(9)]);
        Assert.Equal(0, await migration.ApplyAsync()); // once only: a confirmation cleared later is not brought back
        Assert.Equal(1.75m, (await MondayAsync()).ConfirmedHours);
    }

    [Fact]
    public async Task A_week_submitted_as_a_whole_counts_as_sent_and_a_slot_reviewed_meanwhile_keeps_its_choice()
    {
        await _host.AddActivitiesAsync(Code(Fx.Local(Tuesday, 9), Fx.Local(Tuesday, 10), "contoso/api"));
        await _sut.AssignSlotStartsAsync([Fx.Local(Tuesday, 9)], null);
        await using (var db = _host.Db())
        {
            db.TimesheetDrafts.Add(new TimesheetDraft { WeekStart = Fx.Monday, SubmittedUtc = Fx.Mon(18) });
            await db.SaveChangesAsync();
        }

        Assert.Equal(3, await _host.Get<SentDaysConfirmation>().ApplyAsync());

        var tuesday = (await _sut.GetWeekAsync(Fx.Monday)).Days[1];
        Assert.Equal((0.75m, 0m), (tuesday.ConfirmedHours, tuesday.UnreviewedHours));
        var rejected = (await _sut.GetDayTimelineAsync(Tuesday)).Slots.Single(s => s.SlotStartUtc == Fx.Local(Tuesday, 9));
        Assert.Equal(SlotKind.ExcludedByOverride, rejected.Kind);
    }
}
