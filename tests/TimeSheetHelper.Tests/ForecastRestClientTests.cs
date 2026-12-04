using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TimeSheetHelper.Forecast;

namespace TimeSheetHelper.Tests;

/// <summary>
/// The REST API of Forecast, only used for internal time (the MCP server cannot register time without a project):
/// https://github.com/Forecast-it/API — sections non_project_time and time_registrations.
/// </summary>
public sealed class ForecastRestClientTests
{
    private sealed class Handler : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Key, string? Body)> Requests { get; } = [];

        public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!.AbsolutePath,
                request.Headers.TryGetValues("X-FORECAST-API-KEY", out var keys) ? keys.Single() : null, body));
            var (status, reply) = Replies.Count > 0 ? Replies.Dequeue() : (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Keys(string? key) : IForecastApiKeyStore
    {
        public string? Key { get; private set; } = key;

        public string? Get() => Key;

        public void Set(string key) => Key = key;

        public void Clear() => Key = null;
    }

    private readonly Handler _handler = new();

    private ForecastRestClient Client(string? key = "secret-key") =>
        new(new HttpClient(_handler), new Keys(key),
            Options.Create(new ForecastOptions { RetryBaseDelay = TimeSpan.Zero }), NullLogger<ForecastRestClient>.Instance);

    [Fact]
    public async Task Lists_the_categories_of_non_project_time_with_the_api_key()
    {
        _handler.Replies.Enqueue((HttpStatusCode.OK,
            """[{"id":11,"name":"Sport","is_internal_time":true},{"id":12,"name":"Vacances","is_internal_time":false}]"""));

        var result = await Client().ListNonProjectTimeAsync();

        Assert.Equal(ForecastRestOutcome.Ok, result.Outcome);
        Assert.Equal([new ForecastNonProjectTime(11, "Sport", true), new ForecastNonProjectTime(12, "Vacances", false)], result.Categories);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal((HttpMethod.Get, "/api/v1/non_project_time", "secret-key"), (request.Method, request.Path, request.Key));
    }

    [Fact]
    public async Task Creates_a_registration_on_a_non_project_time_in_minutes()
    {
        _handler.Replies.Enqueue((HttpStatusCode.Created, """{"id":55380151,"person":707510,"non_project_time":11,"time_registered":90}"""));

        var result = await Client().CreateAsync("707510", 11, new DateOnly(2026, 12, 2), 1.5m, "Course");

        Assert.Equal((ForecastRestOutcome.Ok, "55380151"), (result.Outcome, result.EntryId));
        var request = Assert.Single(_handler.Requests);
        Assert.Equal((HttpMethod.Post, "/api/v1/time_registrations"), (request.Method, request.Path));
        using var body = JsonDocument.Parse(request.Body!);
        var root = body.RootElement;
        Assert.Equal(707510, root.GetProperty("person").GetInt64());
        Assert.Equal(11, root.GetProperty("non_project_time").GetInt32());
        Assert.Equal(90, root.GetProperty("time_registered").GetInt32());
        Assert.Equal("2026-12-02", root.GetProperty("date").GetString());
        Assert.Equal("Course", root.GetProperty("notes").GetString());
        Assert.False(root.TryGetProperty("project", out _));
        Assert.False(root.TryGetProperty("task", out _));
    }

    [Fact]
    public async Task Changes_the_duration_of_a_registration()
    {
        var result = await Client().UpdateAsync("55380151", 2m);

        Assert.Equal(ForecastRestOutcome.Ok, result.Outcome);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal((HttpMethod.Put, "/api/v1/time_registrations/55380151"), (request.Method, request.Path));
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal(120, body.RootElement.GetProperty("time_registered").GetInt32());
    }

    [Fact]
    public async Task Removes_a_registration()
    {
        var result = await Client().DeleteAsync("55380151");

        Assert.Equal(ForecastRestOutcome.Ok, result.Outcome);
        Assert.Equal((HttpMethod.Delete, "/api/v1/time_registrations/55380151"), (_handler.Requests[0].Method, _handler.Requests[0].Path));
    }

    [Fact]
    public async Task Without_a_key_nothing_is_called()
    {
        var result = await Client(key: null).CreateAsync("1", 11, new DateOnly(2026, 12, 2), 1m, null);

        Assert.Equal(ForecastRestOutcome.NotConfigured, result.Outcome);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task A_rejected_key_is_told_apart()
    {
        _handler.Replies.Enqueue((HttpStatusCode.Unauthorized, """{"message":"Invalid API key"}"""));

        var result = await Client().ListNonProjectTimeAsync();

        Assert.Equal(ForecastRestOutcome.Unauthorized, result.Outcome);
    }

    [Fact]
    public async Task A_company_that_refuses_internal_time_through_the_API_is_a_refusal_with_its_message()
    {
        _handler.Replies.Enqueue((HttpStatusCode.BadRequest, """{"message":"Time Registration is not allowed on Internal Time"}"""));

        var result = await Client().CreateAsync("1", 11, new DateOnly(2026, 12, 2), 1m, null);

        Assert.Equal(ForecastRestOutcome.Refused, result.Outcome);
        Assert.Contains("not allowed on Internal Time", result.Message);
    }

    [Fact]
    public async Task A_throttled_call_is_retried()
    {
        _handler.Replies.Enqueue((HttpStatusCode.TooManyRequests, ""));
        _handler.Replies.Enqueue((HttpStatusCode.Created, """{"id":7}"""));

        var result = await Client().CreateAsync("1", 11, new DateOnly(2026, 12, 2), 1m, null);

        Assert.Equal((ForecastRestOutcome.Ok, "7"), (result.Outcome, result.EntryId));
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task A_server_error_on_a_write_is_unknown_and_never_replayed()
    {
        _handler.Replies.Enqueue((HttpStatusCode.BadGateway, ""));

        var result = await Client().CreateAsync("1", 11, new DateOnly(2026, 12, 2), 1m, null);

        Assert.Equal(ForecastRestOutcome.Unknown, result.Outcome);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public void The_key_is_kept_encrypted_and_survives_a_restart()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tsh-key-{Guid.NewGuid():N}.bin");
        try
        {
            var options = Options.Create(new ForecastOptions { ApiKeyFile = file });
            new ForecastApiKeyStore(options).Set("  my-secret-key  ");

            Assert.Equal("my-secret-key", new ForecastApiKeyStore(options).Get());
            Assert.DoesNotContain("my-secret-key", Encoding.UTF8.GetString(File.ReadAllBytes(file)));

            new ForecastApiKeyStore(options).Clear();
            Assert.Null(new ForecastApiKeyStore(options).Get());
        }
        finally
        {
            File.Delete(file);
        }
    }
}
