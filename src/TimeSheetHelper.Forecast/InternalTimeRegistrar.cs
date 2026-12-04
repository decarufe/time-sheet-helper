using Microsoft.Extensions.Logging;

namespace TimeSheetHelper.Forecast;

/// <summary>
/// Registers internal time in Forecast through its REST API (the MCP server cannot). Available only when an API key is configured and
/// Forecast did not refuse it during this session: otherwise internal time is entered by hand.
/// </summary>
public interface IInternalTimeRegistrar
{
    /// <summary>A key is configured and Forecast did not refuse it (nor internal time) since the application started.</summary>
    bool IsAvailable { get; }

    /// <summary>Why the REST API is not used any more in this session (key rejected, internal time refused), or null.</summary>
    string? RefusedReason { get; }

    Task<ForecastRestResult> CreateAsync(int nonProjectTimeId, DateOnly date, decimal hours, string? notes, CancellationToken cancellationToken = default);

    Task<ForecastRestResult> UpdateAsync(string entryId, decimal hours, CancellationToken cancellationToken = default);

    Task<ForecastRestResult> DeleteAsync(string entryId, CancellationToken cancellationToken = default);

    /// <summary>Forgets a refusal (a new key was saved).</summary>
    void Reset();
}

/// <summary>
/// The REST registrar: the person is the one the MCP server signs in (<see cref="ForecastTimesheetWriter.GetCurrentPersonIdAsync"/>),
/// so the registrations are read back by the MCP server like the others. A rejected key or a refusal of internal time by the company's
/// settings turns it off for the session.
/// </summary>
public sealed class InternalTimeRegistrar(ForecastRestClient rest, ForecastTimesheetWriter writer, ILogger<InternalTimeRegistrar> logger) : IInternalTimeRegistrar
{
    private string? _refused;
    private string? _personId;

    public bool IsAvailable => _refused is null && rest.IsConfigured;

    public string? RefusedReason => _refused;

    public void Reset() => _refused = null;

    public async Task<ForecastRestResult> CreateAsync(int nonProjectTimeId, DateOnly date, decimal hours, string? notes, CancellationToken cancellationToken = default)
    {
        _personId ??= await writer.GetCurrentPersonIdAsync(cancellationToken);
        if (_personId is null)
            return new ForecastRestResult(ForecastRestOutcome.Failed, null, "Forecast ne dit pas qui est connecté : le temps interne ne peut pas être saisi par l'API.");
        return Watch(await rest.CreateAsync(_personId, nonProjectTimeId, date, hours, notes, cancellationToken));
    }

    public async Task<ForecastRestResult> UpdateAsync(string entryId, decimal hours, CancellationToken cancellationToken = default) =>
        Watch(await rest.UpdateAsync(entryId, hours, cancellationToken));

    public async Task<ForecastRestResult> DeleteAsync(string entryId, CancellationToken cancellationToken = default) =>
        Watch(await rest.DeleteAsync(entryId, cancellationToken));

    private ForecastRestResult Watch(ForecastRestResult result)
    {
        if (result.Outcome is ForecastRestOutcome.Unauthorized or ForecastRestOutcome.Refused)
        {
            _refused = result.Outcome == ForecastRestOutcome.Unauthorized
                ? "La clé d'API Forecast est refusée : le temps interne se saisit à la main."
                : $"Forecast refuse le temps interne par l'API ({result.Message}) : il se saisit à la main.";
            logger.LogWarning("API REST de Forecast désactivée pour la session : {Reason}", _refused);
        }
        return result;
    }
}
