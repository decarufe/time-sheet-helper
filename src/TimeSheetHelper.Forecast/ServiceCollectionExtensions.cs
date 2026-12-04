using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace TimeSheetHelper.Forecast;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers the connection to Forecast through its MCP server. Requires <c>AddTimeSheetStorage</c>.</summary>
    public static IServiceCollection AddForecast(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ForecastOptions>(configuration.GetSection(ForecastOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ForecastAuthStore>();
        services.AddSingleton<IForecastConnector, ForecastMcpConnector>();
        services.AddSingleton<ForecastApi>();
        services.AddSingleton<ForecastTaskReader>();
        services.AddSingleton<ForecastTaskLinker>();
        services.AddSingleton<ForecastTaskImporter>();
        services.AddSingleton<ForecastTaskCatalog>();
        services.AddSingleton<SubmissionTaskChoices>();
        services.AddSingleton<IForecastLookup, ForecastLookup>();
        services.AddSingleton<ForecastTimesheetWriter>();
        services.AddSingleton<Submission.ISubmissionGapService, Submission.SubmissionGapService>();
        services.AddSingleton<ForecastCommands>();

        // Internal time through Forecast's REST API: only used when an API key is saved (the MCP server cannot register it).
        services.AddSingleton<IForecastApiKeyStore, ForecastApiKeyStore>();
        services.AddSingleton(sp => new ForecastRestClient(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) }),
            sp.GetRequiredService<IForecastApiKeyStore>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ForecastOptions>>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ForecastRestClient>>()));
        services.AddSingleton<IInternalTimeRegistrar, InternalTimeRegistrar>();
        services.AddSingleton<InternalTimeSetup>();
        return services;
    }
}
