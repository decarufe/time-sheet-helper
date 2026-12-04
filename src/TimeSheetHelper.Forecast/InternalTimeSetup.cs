using Microsoft.EntityFrameworkCore;
using TimeSheetHelper.Storage;

namespace TimeSheetHelper.Forecast;

/// <summary>Where the REST API for internal time stands: the key, the categories Forecast offers and the internal tasks matched to one.</summary>
public sealed record InternalTimeStatus(ForecastRestOutcome Outcome, int Categories, int Linked, IReadOnlyList<string> NotLinked, string? Message);

/// <summary>
/// The REST API key for internal time: saved only once Forecast accepted it, and each save or refresh matches every internal task to its
/// category of non-project time by name (<see cref="InternalTime.CategoryOf"/>). Removing the key unlinks them: internal time is entered by hand.
/// </summary>
public sealed class InternalTimeSetup(
    ForecastRestClient rest, IForecastApiKeyStore keys, IInternalTimeRegistrar registrar, IDbContextFactory<TimeSheetDbContext> dbFactory)
{
    public bool HasKey => keys.Get() is not null;

    public async Task<InternalTimeStatus> SaveKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        var previous = keys.Get();
        keys.Set(key);
        var status = await RefreshAsync(cancellationToken);
        if (status.Outcome != ForecastRestOutcome.Ok)
        {
            if (previous is null)
                keys.Clear();
            else
                keys.Set(previous);
            return status;
        }
        registrar.Reset();
        return status;
    }

    public async Task RemoveKeyAsync(CancellationToken cancellationToken = default)
    {
        keys.Clear();
        await LinkAsync([], cancellationToken);
    }

    /// <summary>Reads the categories again and matches the internal tasks (a task added since is linked too).</summary>
    public async Task<InternalTimeStatus> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!HasKey)
            return new InternalTimeStatus(ForecastRestOutcome.NotConfigured, 0, 0, [], "Aucune clé d'API Forecast : le temps interne se saisit à la main.");
        var list = await rest.ListNonProjectTimeAsync(cancellationToken);
        if (list.Outcome != ForecastRestOutcome.Ok)
            return new InternalTimeStatus(list.Outcome, 0, 0, [], list.Message);
        var (linked, notLinked) = await LinkAsync(list.Categories, cancellationToken);
        return new InternalTimeStatus(ForecastRestOutcome.Ok, list.Categories.Count, linked, notLinked, null);
    }

    private async Task<(int Linked, IReadOnlyList<string> NotLinked)> LinkAsync(IReadOnlyList<ForecastNonProjectTime> categories, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var tasks = await db.ForecastTasks.ToListAsync(cancellationToken);
        var notLinked = new List<string>();
        var linked = 0;
        foreach (var task in tasks)
        {
            var category = InternalTime.CategoryOf(task, categories);
            task.NonProjectTimeId = category;
            if (category is not null)
                linked++;
            else if (categories.Count > 0 && InternalTime.Is(task) && task.IsActive)
                notLinked.Add(task.DisplayName);
        }
        await db.SaveChangesAsync(cancellationToken);
        return (linked, notLinked.Order(StringComparer.CurrentCultureIgnoreCase).ToList());
    }
}
