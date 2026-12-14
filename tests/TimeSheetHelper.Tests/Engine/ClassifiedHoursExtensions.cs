using TimeSheetHelper.Engine.Proposals;

namespace TimeSheetHelper.Tests.Engine;

/// <summary>
/// Hours on a task, confirmed or still predicted: what the engine allocated, whatever the review. The allocation tests read these;
/// the draft and Forecast only get the confirmed part (<see cref="DayTaskHours.ConfirmedHours"/>).
/// </summary>
internal static class ClassifiedHoursExtensions
{
    extension(DayTaskHours task)
    {
        public decimal ClassifiedHours => task.ConfirmedHours + task.PendingHours;
    }

    extension(DayProposal day)
    {
        public decimal ClassifiedHours => day.Tasks.Sum(t => t.ClassifiedHours);
    }

    extension(WeekProposal week)
    {
        public decimal ClassifiedHours => week.Days.Sum(d => d.ClassifiedHours);
    }
}
