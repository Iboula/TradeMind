using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TradeMind.MarketHistory.Application;

namespace TradeMind.MarketHistory.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "MarketHistory";

    public static IServiceCollection AddMarketHistory(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is required.");
        services.AddDbContext<MarketHistoryDbContext>(options => options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(MarketHistoryDbContext).Assembly.FullName)));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IMarketHistoryStore, PostgreSqlMarketHistoryStore>();
        services.AddScoped<MarketHistoryImporter>();
        return services;
    }
}
