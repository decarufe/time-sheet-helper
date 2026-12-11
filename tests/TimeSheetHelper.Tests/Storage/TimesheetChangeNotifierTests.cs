using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TimeSheetHelper.Core.Activities;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Storage;
using TimeSheetHelper.Tests.Engine;

namespace TimeSheetHelper.Tests.Storage;

/// <summary>The screens refresh as soon as the timesheet changes, once per burst of writes, and never because they rebuilt the draft.</summary>
public sealed class TimesheetChangeNotifierTests
{
    private readonly ManualClock _clock = new();

    [Fact]
    public void A_burst_of_changes_is_announced_once_after_a_quiet_second()
    {
        using var notifier = new TimesheetChangeNotifier(_clock);
        var raised = 0;
        notifier.Changed += () => raised++;

        notifier.Publish();
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        notifier.Publish();
        _clock.Advance(TimeSpan.FromMilliseconds(900));
        Assert.Equal(0, raised);

        _clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, raised);

        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Changes_that_keep_coming_are_still_announced_every_five_seconds()
    {
        using var notifier = new TimesheetChangeNotifier(_clock);
        var raised = 0;
        notifier.Changed += () => raised++;

        for (var i = 0; i < 12; i++)
        {
            notifier.Publish();
            _clock.Advance(TimeSpan.FromMilliseconds(500));
        }

        Assert.Equal(1, raised);
    }

    [Fact]
    public void A_failing_subscriber_does_not_keep_the_others_from_refreshing_and_a_disposed_notifier_is_silent()
    {
        var notifier = new TimesheetChangeNotifier(_clock);
        var raised = 0;
        notifier.Changed += () => throw new InvalidOperationException("closed circuit");
        notifier.Changed += () => raised++;

        notifier.Publish();
        _clock.Advance(TimesheetChangeNotifier.QuietPeriod);
        Assert.Equal(1, raised);

        notifier.Dispose();
        notifier.Publish();
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(1, raised);
    }

    [Theory]
    [InlineData("INSERT INTO \"SlotOverrides\" (\"SlotStartUtc\") VALUES (@p0)", true)]
    [InlineData("UPDATE \"Activities\" SET \"EndUtc\" = @p0 WHERE \"Id\" = @p1", true)]
    [InlineData("DELETE FROM \"RemovedSlots\" WHERE \"Id\" = @p0", true)]
    [InlineData("INSERT INTO \"TimesheetEntries\" (\"Hours\") VALUES (@p0)", false)]
    [InlineData("SELECT \"s\".\"Id\" FROM \"SlotOverrides\" AS \"s\"", false)]
    public void Only_writes_to_a_watched_table_count(string sql, bool expected)
    {
        var watched = new HashSet<string>(StringComparer.Ordinal) { "SlotOverrides", "Activities", "RemovedSlots" };

        Assert.Equal(expected, TimesheetChangeInterceptor.Writes(sql, watched));
    }

    [Fact]
    public async Task A_slot_confirmed_through_the_database_is_announced_but_a_rebuilt_draft_is_not()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var notifier = new TimesheetChangeNotifier(_clock);
        var options = new DbContextOptionsBuilder<TimeSheetDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(new TimesheetChangeInterceptor(notifier))
            .Options;
        int taskId;
        await using (var db = new TimeSheetDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            var task = new TimeSheetHelper.Core.Forecast.ForecastTask { ExternalId = "T1", ProjectName = "Contoso", TaskName = "Dev" };
            db.ForecastTasks.Add(task);
            await db.SaveChangesAsync();
            taskId = task.Id;
        }
        _clock.Advance(TimeSpan.FromSeconds(10)); // the task written above, announced before anyone listens
        var raised = 0;
        notifier.Changed += () => raised++;

        await using (var db = new TimeSheetDbContext(options))
        {
            db.TimesheetDrafts.Add(new TimesheetDraft { WeekStart = Fx.Monday, Entries = [new TimesheetEntry { Date = Fx.Monday, ForecastTaskId = taskId, Hours = 1m }] });
            await db.SaveChangesAsync();
            _ = await db.SlotOverrides.ToListAsync();
        }
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, raised);

        await using (var db = new TimeSheetDbContext(options))
        {
            db.SlotOverrides.Add(new SlotOverride { SlotStartUtc = Fx.Mon(9), ForecastTaskId = null });
            db.Activities.Add(Fx.Act(ActivitySource.Focus, Fx.Mon(9), Fx.Mon(10)));
            await db.SaveChangesAsync();
        }
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(1, raised);
    }
}
