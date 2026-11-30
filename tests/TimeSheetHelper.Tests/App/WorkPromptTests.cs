using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TimeSheetHelper.App;
using TimeSheetHelper.App.Components.Shared;
using TimeSheetHelper.App.Services;
using TimeSheetHelper.Core.Activities;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Engine;
using TimeSheetHelper.Engine.Allocation;
using TimeSheetHelper.Tests.Engine;

namespace TimeSheetHelper.Tests.App;

public class WorkPromptPolicyTests
{
    private static readonly WorkPromptOptions Options = new();

    private static readonly Dictionary<int, ForecastTask> Tasks = new()
    {
        [1] = new ForecastTask { Id = 1, ExternalId = "1", ClientName = "Contoso", ProjectName = "P", TaskName = "Dev" },
        [2] = new ForecastTask { Id = 2, ExternalId = "2", ClientName = "Fabrikam", ProjectName = "P", TaskName = "Support" },
        [9] = new ForecastTask { Id = 9, ExternalId = ForecastTask.IgnoredExternalId, ProjectName = "-", TaskName = "-" },
    };

    private static SlotAssignment Unclear(DateTime start) => new(start, SlotKind.Activity, 1, null, 0.5,
        [new SlotCandidate(2, null, 1, 0.3), new SlotCandidate(null, "repo:contoso/web", 1, 0.15), new SlotCandidate(9, null, 1, 0.05)],
        [], TimeSpan.FromMinutes(12));

    private static SlotAssignment Clear(DateTime start) => new(start, SlotKind.Activity, 1, null, 0.95, [], [], TimeSpan.FromMinutes(12));

    private static SlotAssignment Of(DateTime start, SlotKind kind) => new(start, kind, null, null, kind == SlotKind.Empty ? 0 : 1, [], [], TimeSpan.Zero);

    private static WorkPrompt? Evaluate(IReadOnlyList<SlotAssignment> slots, DateTime now, IReadOnlyList<WorkNote>? notes = null) =>
        WorkPromptPolicy.Evaluate(slots, notes ?? [], Tasks, now, Options);

    [Fact]
    public void Asks_from_the_first_unclear_slot_when_two_of_the_last_three_are_unclear()
    {
        // 9:45 is not finished yet: 9:00, 9:15 and 9:30 are looked at.
        var prompt = Evaluate([Clear(Fx.Mon(9)), Unclear(Fx.Mon(9, 15)), Unclear(Fx.Mon(9, 30)), Clear(Fx.Mon(9, 45))], Fx.Mon(9, 47));

        Assert.NotNull(prompt);
        Assert.Equal(Fx.Mon(9, 15), prompt.StartUtc);
        Assert.Equal(Fx.Mon(9, 47), prompt.AskedUtc);
        Assert.Equal(["Contoso / Dev", "Fabrikam / Support", "Dépôt : contoso/web"], prompt.Hints);
    }

    [Fact]
    public void One_unclear_slot_is_not_enough()
    {
        Assert.Null(Evaluate([Clear(Fx.Mon(9)), Clear(Fx.Mon(9, 15)), Unclear(Fx.Mon(9, 30))], Fx.Mon(9, 46)));
    }

    [Fact]
    public void Nothing_is_asked_during_a_meeting_or_a_call()
    {
        var slots = new List<SlotAssignment> { Unclear(Fx.Mon(9)), Unclear(Fx.Mon(9, 15)), Unclear(Fx.Mon(9, 30)), Of(Fx.Mon(9, 45), SlotKind.Meeting) };

        Assert.Null(Evaluate(slots, Fx.Mon(9, 50)));
        Assert.Null(Evaluate([Unclear(Fx.Mon(9)), Unclear(Fx.Mon(9, 15)), Of(Fx.Mon(9, 30), SlotKind.Meeting)], Fx.Mon(9, 46)));
    }

    [Theory]
    [InlineData(SlotKind.Empty)]
    [InlineData(SlotKind.Override)]
    [InlineData(SlotKind.ExcludedByOverride)]
    public void Nothing_is_asked_when_the_user_is_away_or_already_decided_the_last_slot(SlotKind kind)
    {
        Assert.Null(Evaluate([Unclear(Fx.Mon(9)), Unclear(Fx.Mon(9, 15)), Of(Fx.Mon(9, 30), kind)], Fx.Mon(9, 46)));
    }

    [Fact]
    public void Nothing_is_asked_at_the_start_of_the_day_or_after_a_gap()
    {
        Assert.Null(Evaluate([Unclear(Fx.Mon(9)), Unclear(Fx.Mon(9, 15))], Fx.Mon(9, 31)));
        Assert.Null(Evaluate([Unclear(Fx.Mon(8)), Unclear(Fx.Mon(9, 15)), Unclear(Fx.Mon(9, 30))], Fx.Mon(9, 46)));
    }

    [Fact]
    public void Nothing_is_asked_again_for_a_period_a_note_already_covers()
    {
        var note = new WorkNote { StartUtc = Fx.Mon(9, 20), EndUtc = Fx.Mon(9, 40), Text = "Revue", CreatedUtc = Fx.Mon(9, 40) };

        Assert.Null(Evaluate([Clear(Fx.Mon(9)), Unclear(Fx.Mon(9, 15)), Unclear(Fx.Mon(9, 30))], Fx.Mon(9, 46), [note]));
    }
}

public class WorkPromptScheduleTests
{
    private readonly WorkPromptOptions _options = new() { Cooldown = TimeSpan.FromMinutes(60), Snooze = TimeSpan.FromMinutes(30) };

    [Fact]
    public void Cooldown_after_a_question_snooze_and_skipped_day()
    {
        var sut = new WorkPromptSchedule(() => _options);
        Assert.True(sut.CanAsk(Fx.Mon(9), Fx.Monday));

        sut.MarkAsked(Fx.Mon(9));
        Assert.False(sut.CanAsk(Fx.Mon(9, 59), Fx.Monday));
        Assert.True(sut.CanAsk(Fx.Mon(10), Fx.Monday));

        sut.Snooze(Fx.Mon(10));
        Assert.False(sut.CanAsk(Fx.Mon(10, 29), Fx.Monday));
        Assert.True(sut.CanAsk(Fx.Mon(10, 30), Fx.Monday));

        sut.SkipDay(Fx.Monday);
        Assert.False(sut.CanAsk(Fx.Mon(15), Fx.Monday));
        Assert.True(sut.CanAsk(Fx.Local(Fx.Monday.AddDays(1), 9), Fx.Monday.AddDays(1)));
    }

    [Fact]
    public void Changed_settings_apply_at_once()
    {
        var sut = new WorkPromptSchedule(() => _options);
        sut.MarkAsked(Fx.Mon(9));

        _options.Cooldown = TimeSpan.FromMinutes(10);

        Assert.True(sut.CanAsk(Fx.Mon(9, 10), Fx.Monday));
    }
}

public class WorkPromptTextTests
{
    [Fact]
    public void Question_and_hints_are_in_french()
    {
        Assert.Equal("Sur quoi travaillez-vous depuis 09:15 ?", WorkPromptText.Question(new DateTime(2026, 10, 5, 9, 15, 0)));
        Assert.Equal("Votre activité est partagée entre : A · B.", WorkPromptText.Hints(["A", "B"]));
        Assert.Null(WorkPromptText.Hints([]));
    }

    [Fact]
    public void Selection_notes_and_their_local_period()
    {
        var slot = new SlotAssignment(Fx.Mon(9), SlotKind.Activity, null, null, 0.5, [], [], TimeSpan.Zero);
        var inside = new WorkNote { Id = 2, StartUtc = Fx.Mon(9, 5), EndUtc = Fx.Mon(9, 50), Text = "B", CreatedUtc = Fx.Mon(9, 50) };
        var before = new WorkNote { Id = 1, StartUtc = Fx.Mon(8), EndUtc = Fx.Mon(9), Text = "A", CreatedUtc = Fx.Mon(9) };

        Assert.Equal([inside], TimesheetUi.SelectionNotes([slot], [inside, before]));
        Assert.Equal("09:05–09:50", TimesheetUi.NoteTime(inside, FixedTimeProvider.Toronto));
    }
}

public sealed class WorkPromptServiceTests : IAsyncLifetime
{
    private sealed class StaticOptions(WorkPromptOptions value) : IOptionsMonitor<WorkPromptOptions>
    {
        public WorkPromptOptions CurrentValue => value;
        public WorkPromptOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<WorkPromptOptions, string?> listener) => null;
    }

    private EngineTestHost _host = null!;
    private WorkPromptService _sut = null!;
    private readonly List<WorkPrompt> _raised = [];

    public async Task InitializeAsync()
    {
        _host = new EngineTestHost();
        // Three slots split between two unclassified windows: nothing wins clearly.
        await _host.AddActivitiesAsync(
            Fx.Act(ActivitySource.Focus, Fx.Mon(9), Fx.Mon(9, 45), a => { a.ProcessName = "msedge"; a.Title = "Recherche"; }),
            Fx.Act(ActivitySource.Focus, Fx.Mon(9), Fx.Mon(9, 45), a => { a.ProcessName = "OUTLOOK"; a.Title = "Courriel"; }));
        _sut = new WorkPromptService(
            _host.Get<WeekService>(), _host.Get<WorkNoteStore>(), _host.Get<SlotAllocator>(),
            new StaticOptions(new WorkPromptOptions()), new FixedTimeProvider(new DateTimeOffset(Fx.Mon(9, 47))),
            NullLogger<WorkPromptService>.Instance);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Nobody_listening_means_no_question()
    {
        Assert.Null(await _sut.CheckAsync());
    }

    [Fact]
    public async Task Question_is_raised_once_and_the_answer_becomes_a_note_over_the_period()
    {
        _sut.PromptRaised += _raised.Add;

        var prompt = await _sut.CheckAsync();

        Assert.NotNull(prompt);
        Assert.Same(prompt, Assert.Single(_raised));
        Assert.Same(prompt, _sut.Pending);
        Assert.Null(await _sut.CheckAsync()); // already showing

        var note = await _sut.AnswerAsync(prompt, "Préparation de la démo");

        Assert.Null(_sut.Pending);
        Assert.NotNull(note);
        Assert.Equal(prompt.StartUtc, note.StartUtc);
        Assert.Equal(Fx.Mon(9, 47), note.EndUtc);
        Assert.Null(await _sut.CheckAsync()); // cooldown
    }

    [Fact]
    public async Task Not_today_stops_the_questions()
    {
        _sut.PromptRaised += _raised.Add;
        var prompt = await _sut.CheckAsync();

        _sut.SkipToday(prompt!);

        Assert.Null(_sut.Pending);
        Assert.Empty(await _host.Get<WorkNoteStore>().GetRangeAsync(Fx.Mon(0), Fx.Mon(23)));
    }
}
