using TimeSheetHelper.Core.Activities;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Rules;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Engine;
using TimeSheetHelper.Engine.Allocation;

namespace TimeSheetHelper.Tests.Engine;

public class WorkNotesApplyTests
{
    private static SlotAssignment Slot(DateTime start, SlotKind kind = SlotKind.Activity, string? notes = null) =>
        new(start, kind, null, "repo:contoso/a", 0.5, [], [], TimeSpan.FromMinutes(10), notes);

    private static WorkNote Note(DateTime start, DateTime end, string text, int id = 1, DateTime? created = null) =>
        new() { Id = id, StartUtc = start, EndUtc = end, Text = text, CreatedUtc = created ?? end };

    [Fact]
    public void Note_becomes_the_comment_of_the_slots_it_covers_only()
    {
        var slots = WorkNotes.Apply(
            [Slot(Fx.Mon(9)), Slot(Fx.Mon(9, 15)), Slot(Fx.Mon(9, 30))],
            [Note(Fx.Mon(9, 10), Fx.Mon(9, 30), "  Revue du PR 12  ")]);

        Assert.Equal(["Revue du PR 12", "Revue du PR 12", null], slots.Select(s => s.Notes));
    }

    [Fact]
    public void Typed_comment_and_meeting_title_win_over_the_note()
    {
        var slots = WorkNotes.Apply(
            [Slot(Fx.Mon(9), SlotKind.Override, "Mon commentaire"), Slot(Fx.Mon(9, 15), SlotKind.Meeting, "Daily"), Slot(Fx.Mon(9, 30), SlotKind.Override)],
            [Note(Fx.Mon(9), Fx.Mon(10), "Note")]);

        Assert.Equal(["Mon commentaire", "Daily", "Note"], slots.Select(s => s.Notes));
    }

    [Theory]
    [InlineData(SlotKind.Empty)]
    [InlineData(SlotKind.ExcludedByOverride)]
    [InlineData(SlotKind.Ignored)]
    [InlineData(SlotKind.Removed)]
    public void Slots_that_are_not_work_get_no_note(SlotKind kind)
    {
        var slots = WorkNotes.Apply([Slot(Fx.Mon(9), kind)], [Note(Fx.Mon(8, 50), Fx.Mon(9, 2), "Note")]);

        Assert.Null(slots[0].Notes);
    }

    [Fact]
    public void The_note_overlapping_the_slot_the_most_wins_then_the_most_recent()
    {
        var slot = Slot(Fx.Mon(9));

        var byOverlap = WorkNotes.Apply([slot], [Note(Fx.Mon(8), Fx.Mon(9, 5), "Avant", 1), Note(Fx.Mon(9, 5), Fx.Mon(10), "Pendant", 2)]);
        Assert.Equal("Pendant", byOverlap[0].Notes);

        var byDate = WorkNotes.Apply([slot],
        [
            Note(Fx.Mon(9), Fx.Mon(9, 15), "Ancienne", 1, Fx.Mon(9, 20)),
            Note(Fx.Mon(9), Fx.Mon(9, 15), "Récente", 2, Fx.Mon(9, 40)),
        ]);
        Assert.Equal("Récente", byDate[0].Notes);
    }
}

public sealed class WorkNoteStoreTests : IAsyncLifetime
{
    private EngineTestHost _host = null!;
    private ForecastTask _dev = null!;

    public async Task InitializeAsync()
    {
        _host = new EngineTestHost();
        _dev = await _host.AddTaskAsync("Contoso", "Dev", "Contoso Inc.");
        await _host.AddRuleAsync(RuleField.Repo, RuleOperator.Equals, "contoso/api", _dev.Id);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Saved_note_is_read_back_by_range_and_blank_text_saves_nothing()
    {
        var store = _host.Get<WorkNoteStore>();

        Assert.Null(await store.AddAsync(Fx.Mon(9), Fx.Mon(10), "   "));
        var note = await store.AddAsync(Fx.Mon(9), Fx.Mon(10), " Analyse du bogue 42 ");

        Assert.NotNull(note);
        Assert.Equal("Analyse du bogue 42", note.Text);
        Assert.Equal(Fx.Clock.GetUtcNow().UtcDateTime, note.CreatedUtc);
        var read = Assert.Single(await store.GetRangeAsync(Fx.Mon(9, 30), Fx.Mon(11)));
        Assert.Equal(DateTimeKind.Utc, read.StartUtc.Kind);
        Assert.Empty(await store.GetRangeAsync(Fx.Mon(10), Fx.Mon(11)));

        Assert.True(await store.DeleteAsync(note.Id));
        Assert.Empty(await store.GetRangeAsync(Fx.Mon(0), Fx.Mon(23)));
    }

    [Fact]
    public async Task Too_long_text_is_cut_and_an_empty_period_is_refused()
    {
        var store = _host.Get<WorkNoteStore>();

        var note = await store.AddAsync(Fx.Mon(9), Fx.Mon(10), new string('a', WorkNote.TextMaxLength + 20));
        Assert.Equal(WorkNote.TextMaxLength, note!.Text.Length);
        await Assert.ThrowsAsync<ArgumentException>(() => store.AddAsync(Fx.Mon(10), Fx.Mon(10), "x"));
    }

    [Fact]
    public async Task Day_timeline_carries_the_notes_and_uses_them_as_comment_of_the_slots_without_one()
    {
        await _host.AddActivitiesAsync(
            Fx.Act(ActivitySource.Focus, Fx.Mon(9), Fx.Mon(9, 30), a => { a.ProcessName = "msedge"; a.Title = "Recherche"; }),
            Fx.Act(ActivitySource.VsCode, Fx.Mon(10), Fx.Mon(10, 15), a => { a.Repo = "contoso/api"; a.ProcessName = "Code"; }));
        await _host.Get<WorkNoteStore>().AddAsync(Fx.Mon(9), Fx.Mon(9, 30), "Lecture de la doc Graph");

        var timeline = await _host.Get<WeekService>().GetDayTimelineAsync(Fx.Monday);

        Assert.Single(timeline.WorkNotes);
        Assert.Equal("Lecture de la doc Graph", timeline.Slots.Single(s => s.SlotStartUtc == Fx.Mon(9)).Notes);
        Assert.Equal("Lecture de la doc Graph", timeline.Slots.Single(s => s.SlotStartUtc == Fx.Mon(9, 15)).Notes);
        Assert.Null(timeline.Slots.Single(s => s.SlotStartUtc == Fx.Mon(10)).Notes);
    }
}
