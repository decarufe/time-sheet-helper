using TimeSheetHelper.Core.Timesheets;

namespace TimeSheetHelper.Engine.Allocation;

/// <summary>Turns the user's work notes into slot comments.</summary>
public static class WorkNotes
{
    /// <summary>
    /// Gives each work slot without a comment (no comment typed with an assignment, no meeting title) the note covering
    /// it: the one overlapping the slot the most, the most recent on ties. Slots that are not work (empty, "Pas du
    /// travail", "Ignoré", deleted) are left alone: a note reaching a few minutes past the work must not comment them.
    /// </summary>
    public static IReadOnlyList<SlotAssignment> Apply(IReadOnlyList<SlotAssignment> slots, IReadOnlyList<WorkNote> notes)
    {
        if (notes.Count == 0)
            return slots;

        return slots.Select(slot =>
        {
            if (!slot.IsWork || !string.IsNullOrWhiteSpace(slot.Notes))
                return slot;

            var note = Covering(notes, slot.SlotStartUtc, slot.SlotEndUtc).FirstOrDefault();
            return note is null ? slot : slot with { Notes = note.Text.Trim() };
        }).ToList();
    }

    /// <summary>Notes overlapping [startUtc, endUtc), the most overlapping first, then the most recent.</summary>
    public static IEnumerable<WorkNote> Covering(IEnumerable<WorkNote> notes, DateTime startUtc, DateTime endUtc) =>
        notes
            .Where(n => n.StartUtc < endUtc && startUtc < n.EndUtc && !string.IsNullOrWhiteSpace(n.Text))
            .OrderByDescending(n => Overlap(n, startUtc, endUtc))
            .ThenByDescending(n => n.CreatedUtc)
            .ThenByDescending(n => n.Id);

    private static TimeSpan Overlap(WorkNote note, DateTime startUtc, DateTime endUtc) =>
        (note.EndUtc < endUtc ? note.EndUtc : endUtc) - (note.StartUtc > startUtc ? note.StartUtc : startUtc);
}
