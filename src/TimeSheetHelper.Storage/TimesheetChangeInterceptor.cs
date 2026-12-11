using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TimeSheetHelper.Core.Activities;
using TimeSheetHelper.Core.Forecast;
using TimeSheetHelper.Core.Rules;
using TimeSheetHelper.Core.Timesheets;

namespace TimeSheetHelper.Storage;

/// <summary>
/// Publishes a <see cref="TimesheetChangeNotifier"/> change for every SQL write to a table that changes observed or confirmed time.
/// It watches the commands rather than <c>SaveChanges</c> so that bulk <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> calls are seen too.
/// The draft, the classification cache, the submission state and the journal are left out: pages rebuild the draft when they refresh.
/// </summary>
public sealed partial class TimesheetChangeInterceptor(TimesheetChangeNotifier notifier) : DbCommandInterceptor
{
    /// <summary>Entities whose writes change what the screens show as observed or confirmed time.</summary>
    public static readonly IReadOnlyList<Type> WatchedEntities =
    [
        typeof(ActivityEvent),
        typeof(SlotOverride),
        typeof(RemovedSlot),
        typeof(Rule),
        typeof(WorkNote),
        typeof(ForecastTask),
        typeof(WeekTaskChoice),
        typeof(AssignmentFeedback),
    ];

    private IReadOnlySet<string>? watchedTables;

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Inspect(command, eventData.Context);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Inspect(command, eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Inspect(command, eventData.Context);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Inspect(command, eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Inspect(DbCommand command, DbContext? context)
    {
        if (context is null || !Writes(command.CommandText, TablesOf(context)))
            return;
        notifier.Publish();
    }

    /// <summary>Whether the SQL inserts, updates or deletes rows of one of <paramref name="tables"/> (a batch may hold several statements).</summary>
    public static bool Writes(string sql, IReadOnlySet<string> tables)
    {
        foreach (Match match in WriteStatement().Matches(sql))
        {
            if (tables.Contains(match.Groups["table"].Value))
                return true;
        }
        return false;
    }

    private IReadOnlySet<string> TablesOf(DbContext context) =>
        watchedTables ??= WatchedEntities
            .Select(type => context.Model.FindEntityType(type)?.GetTableName())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"\b(?:INSERT\s+INTO|UPDATE|DELETE\s+FROM)\s+""(?<table>[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex WriteStatement();
}
