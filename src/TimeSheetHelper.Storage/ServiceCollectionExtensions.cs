using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeSheetHelper.Core.Activities;

namespace TimeSheetHelper.Storage;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddTimeSheetStorage(this IServiceCollection services, string connectionString)
    {
        services.AddSingleton<TimesheetChangeNotifier>();
        services.AddSingleton<TimesheetChangeInterceptor>();
        services.AddDbContextFactory<TimeSheetDbContext>((sp, o) => o
            .UseSqlite(connectionString)
            .AddInterceptors(sp.GetRequiredService<TimesheetChangeInterceptor>()));
        services.AddSingleton<ActivityStore>();
        services.AddSingleton<IActivitySink>(sp => sp.GetRequiredService<ActivityStore>());
        services.AddSingleton<IActivityHistory, ActivityStoreHistory>();
        return services;
    }
}
