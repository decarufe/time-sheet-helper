using Microsoft.EntityFrameworkCore;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Storage;

namespace TimeSheetHelper.Engine.Proposals;

/// <summary>
/// One-time data migration for the switch to "only confirmed time is sent". Before it, predicted hours went to Forecast without a
/// confirmation: the days already sent hold predicted slots that the draft would now drop (and the submission would remove from
/// Forecast). Their predicted slots on a task are confirmed once, as they were sent, without teaching the prediction.
/// Unclassified slots stay to review: they were never sent.
/// </summary>
public sealed class SentDaysConfirmation(IDbContextFactory<TimeSheetDbContext> dbFactory, WeekProposalBuilder builder, TimeProvider timeProvider)
{
    public const string Key = "confirm-sent-days";

    /// <returns>Slots confirmed (0 when the migration had already run).</returns>
    public async Task<int> ApplyAsync(CancellationToken cancellationToken = default)
    {
        List<DateOnly> days;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            if (await db.DataMigrations.AnyAsync(m => m.Key == Key, cancellationToken))
                return 0;

            var sentDays = await db.DaySubmissions.AsNoTracking()
                .Where(d => d.SentUtc != null || d.Status == DayStatus.SentUnknownFingerprint || d.Cells.Any())
                .Select(d => d.Date)
                .ToListAsync(cancellationToken);
            var submittedWeeks = await db.TimesheetDrafts.AsNoTracking()
                .Where(d => d.SubmittedUtc != null)
                .Select(d => d.WeekStart)
                .ToListAsync(cancellationToken);
            days = sentDays
                .Concat(submittedWeeks.SelectMany(week => Enumerable.Range(0, 7).Select(week.AddDays)))
                .Distinct()
                .Order()
                .ToList();
        }

        var confirmed = new List<SlotOverride>();
        foreach (var day in days)
        {
            var timeline = await builder.BuildDayAsync(day, cancellationToken);
            confirmed.AddRange(timeline.Slots
                .Where(s => s.IsPending && s.TaskId is { } id && timeline.Tasks.TryGetValue(id, out var task) && !task.IsIgnored)
                .Select(s => new SlotOverride { SlotStartUtc = s.SlotStartUtc, ForecastTaskId = s.TaskId }));
        }

        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            // Pending slots have no override by definition; one written meanwhile (another window) wins.
            var starts = confirmed.Select(o => o.SlotStartUtc).ToList();
            var existing = (await db.SlotOverrides.AsNoTracking()
                .Where(o => starts.Contains(o.SlotStartUtc))
                .Select(o => o.SlotStartUtc)
                .ToListAsync(cancellationToken)).ToHashSet();
            var added = confirmed.Where(o => !existing.Contains(o.SlotStartUtc)).ToList();
            db.SlotOverrides.AddRange(added);
            db.DataMigrations.Add(new DataMigration { Key = Key, AppliedUtc = timeProvider.GetUtcNow().UtcDateTime });
            await db.SaveChangesAsync(cancellationToken);
            return added.Count;
        }
    }
}
