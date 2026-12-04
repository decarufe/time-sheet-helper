using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TimeSheetHelper.Forecast;

/// <summary>A category of Forecast's non-project time (« Sport », « Formation »…).</summary>
public sealed record ForecastNonProjectTime(int Id, string Name, bool IsInternalTime);

public enum ForecastRestOutcome
{
    Ok,

    /// <summary>No API key is configured: nothing was called.</summary>
    NotConfigured,

    /// <summary>The key was rejected (401/403): nothing was changed.</summary>
    Unauthorized,

    /// <summary>Forecast declined the request (400, e.g. « Time Registration is not allowed on Internal Time »): nothing was changed.</summary>
    Refused,

    /// <summary>The request could not be sent or Forecast says it failed: nothing was changed.</summary>
    Failed,

    /// <summary>A write whose outcome is not established (server error, timeout): read Forecast again before concluding.</summary>
    Unknown,
}

public sealed record ForecastRestResult(ForecastRestOutcome Outcome, string? EntryId = null, string? Message = null)
{
    public bool IsOk => Outcome == ForecastRestOutcome.Ok;
}

public sealed record ForecastNonProjectTimeList(ForecastRestOutcome Outcome, IReadOnlyList<ForecastNonProjectTime> Categories, string? Message = null);

/// <summary>
/// Forecast's REST API (v1, https://github.com/Forecast-it/API), used only for internal time: <c>POST time_registrations</c> takes a
/// <c>non_project_time</c> in place of a project or a task, which the MCP server cannot do. A read or a throttled call (429) is retried;
/// a write that failed on the server's side is never replayed (it may have been applied): its outcome is <see cref="ForecastRestOutcome.Unknown"/>.
/// </summary>
public sealed class ForecastRestClient(HttpClient http, IForecastApiKeyStore keys, IOptions<ForecastOptions> options, ILogger<ForecastRestClient> logger)
{
    private ForecastOptions Options => options.Value;

    /// <summary>An API key is configured (it may still be rejected by Forecast).</summary>
    public bool IsConfigured => keys.Get() is not null;

    public async Task<ForecastNonProjectTimeList> ListNonProjectTimeAsync(CancellationToken cancellationToken = default)
    {
        var (outcome, body, message) = await SendAsync(HttpMethod.Get, "non_project_time", null, write: false, cancellationToken);
        if (outcome != ForecastRestOutcome.Ok)
            return new ForecastNonProjectTimeList(outcome, [], message);
        try
        {
            using var doc = JsonDocument.Parse(body);
            var items = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement
                : doc.RootElement.TryGetProperty("pageContents", out var page) ? page : default;
            if (items.ValueKind != JsonValueKind.Array)
                return new ForecastNonProjectTimeList(ForecastRestOutcome.Failed, [], "Réponse inattendue de Forecast (liste du temps non-projet).");
            var list = items.EnumerateArray()
                .Where(e => e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number)
                .Select(e => new ForecastNonProjectTime(
                    e.GetProperty("id").GetInt32(),
                    e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "",
                    !e.TryGetProperty("is_internal_time", out var i) || i.ValueKind != JsonValueKind.False))
                .ToList();
            return new ForecastNonProjectTimeList(ForecastRestOutcome.Ok, list);
        }
        catch (JsonException)
        {
            return new ForecastNonProjectTimeList(ForecastRestOutcome.Failed, [], "Réponse illisible de Forecast (liste du temps non-projet).");
        }
    }

    public async Task<ForecastRestResult> CreateAsync(
        string personId, int nonProjectTimeId, DateOnly date, decimal hours, string? notes, CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, object?>
        {
            ["person"] = long.TryParse(personId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var person) ? person : personId,
            ["non_project_time"] = nonProjectTimeId,
            ["time_registered"] = Minutes(hours),
            ["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrWhiteSpace(notes))
            body["notes"] = notes.Trim();

        var (outcome, reply, message) = await SendAsync(HttpMethod.Post, "time_registrations", body, write: true, cancellationToken);
        if (outcome != ForecastRestOutcome.Ok)
            return new ForecastRestResult(outcome, null, message);
        var id = IdOf(reply);
        return id is null
            ? new ForecastRestResult(ForecastRestOutcome.Unknown, null, "Forecast n'a pas renvoyé l'identifiant de la saisie : relisez Forecast.")
            : new ForecastRestResult(ForecastRestOutcome.Ok, id);
    }

    public async Task<ForecastRestResult> UpdateAsync(string entryId, decimal hours, CancellationToken cancellationToken = default)
    {
        var (outcome, _, message) = await SendAsync(HttpMethod.Put, $"time_registrations/{Uri.EscapeDataString(entryId)}",
            new Dictionary<string, object?> { ["time_registered"] = Minutes(hours) }, write: true, cancellationToken);
        return new ForecastRestResult(outcome, entryId, message);
    }

    public async Task<ForecastRestResult> DeleteAsync(string entryId, CancellationToken cancellationToken = default)
    {
        var (outcome, _, message) = await SendAsync(HttpMethod.Delete, $"time_registrations/{Uri.EscapeDataString(entryId)}", null, write: true, cancellationToken);
        return new ForecastRestResult(outcome, entryId, message);
    }

    private static int Minutes(decimal hours) => (int)Math.Round(hours * 60m, MidpointRounding.AwayFromZero);

    private async Task<(ForecastRestOutcome Outcome, string Body, string? Message)> SendAsync(
        HttpMethod method, string path, object? body, bool write, CancellationToken cancellationToken)
    {
        if (keys.Get() is not { } key)
            return (ForecastRestOutcome.NotConfigured, "", "Aucune clé d'API Forecast n'est configurée.");

        var uri = new Uri(new Uri(Options.RestApiUrl.EndsWith('/') ? Options.RestApiUrl : Options.RestApiUrl + "/"), path);
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Add("X-FORECAST-API-KEY", key);
            if (body is not null)
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            HttpResponseMessage response;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(Options.RequestTimeout);
                response = await http.SendAsync(request, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return (write ? ForecastRestOutcome.Unknown : ForecastRestOutcome.Failed, "", "Forecast n'a pas répondu à temps.");
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "Appel de l'API REST de Forecast impossible ({Method} {Path}).", method, path);
                // Nothing reached Forecast when the connection could not be made; otherwise the write may have been applied.
                return (write && ex.HttpRequestError != HttpRequestError.ConnectionError ? ForecastRestOutcome.Unknown : ForecastRestOutcome.Failed,
                    "", "Forecast est injoignable.");
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                var status = response.StatusCode;
                var retryable = status == HttpStatusCode.TooManyRequests || (!write && (int)status >= 500);
                if (retryable && attempt < Options.RetryCount)
                {
                    var delay = TimeSpan.FromTicks(Math.Min(Options.RetryBaseDelay.Ticks * (1L << attempt), TimeSpan.FromSeconds(30).Ticks));
                    logger.LogInformation("API REST de Forecast : {Status} sur {Method} {Path}, nouvel essai {Attempt}/{Count} dans {Delay} s.",
                        (int)status, method, path, attempt + 1, Options.RetryCount, delay.TotalSeconds);
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }

                if (response.IsSuccessStatusCode)
                    return (ForecastRestOutcome.Ok, text, null);

                var message = MessageOf(text) ?? $"Forecast a répondu {(int)status} ({response.ReasonPhrase}).";
                logger.LogWarning("API REST de Forecast : {Status} sur {Method} {Path}.", (int)status, method, path);
                return status switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => (ForecastRestOutcome.Unauthorized, text, message),
                    HttpStatusCode.TooManyRequests => (ForecastRestOutcome.Failed, text, message),
                    _ when (int)status >= 500 => (write ? ForecastRestOutcome.Unknown : ForecastRestOutcome.Failed, text, message),
                    _ => (ForecastRestOutcome.Refused, text, message),
                };
            }
        }
    }

    private static string? IdOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id", out var id)
                ? id.ValueKind switch
                {
                    JsonValueKind.Number => id.GetRawText(),
                    JsonValueKind.String => id.GetString(),
                    _ => null,
                }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? MessageOf(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var name in new[] { "message", "error", "errorMessage" })
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString();
        }
        catch (JsonException)
        {
            // Not JSON: the text itself, shortened.
        }
        var text = json.Trim();
        return text.Length > 300 ? text[..300] : text;
    }
}
