using Microsoft.EntityFrameworkCore;
using TimeSheetHelper.Core.Timesheets;
using TimeSheetHelper.Storage;

namespace TimeSheetHelper.Engine;

/// <summary>Saves and reads the user's work notes ("Sur quoi travaillez-vous ?").</summary>
public sealed class WorkNoteStore(IDbContextFactory<TimeSheetDbContext> dbFactory, TimeProvider time)
{
    /// <summary>Saves a note over [startUtc, endUtc); blank text saves nothing and returns null.</summary>
    public async Task<WorkNote?> AddAsync(DateTime startUtc, DateTime endUtc, string? text, CancellationToken cancellationToken = default)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        if (endUtc <= startUtc)
            throw new ArgumentException("The note must cover a period.", nameof(endUtc));

        var note = new WorkNote
        {
            StartUtc = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc),
            EndUtc = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc),
            Text = trimmed.Length <= WorkNote.TextMaxLength ? trimmed : trimmed[..WorkNote.TextMaxLength],
            CreatedUtc = time.GetUtcNow().UtcDateTime,
        };

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.WorkNotes.Add(note);
        await db.SaveChangesAsync(cancellationToken);
        return note;
    }

    /// <summary>Notes overlapping [startUtc, endUtc), in start order.</summary>
    public async Task<IReadOnlyList<WorkNote>> GetRangeAsync(DateTime startUtc, DateTime endUtc, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.WorkNotes.AsNoTracking()
            .Where(n => n.StartUtc < endUtc && n.EndUtc > startUtc)
            .OrderBy(n => n.StartUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.WorkNotes.Where(n => n.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }
}
