using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace TradeMind.MarketHistory.Infrastructure.Tests;

public sealed class PostgreSqlMarketHistoryFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("pgvector/pgvector:pg16")
        .WithDatabase("trademind_market_history")
        .WithUsername("trademind")
        .WithPassword("trademind")
        .Build();

    public async Task InitializeAsync()
    {
        await container.StartAsync();
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => container.DisposeAsync().AsTask();

    public MarketHistoryDbContext CreateContext() => new(new DbContextOptionsBuilder<MarketHistoryDbContext>()
        .UseNpgsql(container.GetConnectionString(), options => options.MigrationsAssembly(typeof(MarketHistoryDbContext).Assembly.FullName))
        .Options);
}
