using Microsoft.EntityFrameworkCore;
using Npgsql;
using TradeMind.MarketHistory.Domain;
using TradeMind.MarketHistory.Tests;
using static TradeMind.MarketHistory.Tests.TestDatasets;

namespace TradeMind.MarketHistory.Infrastructure.Tests;

public sealed class PostgreSqlMarketHistoryStoreTests(PostgreSqlMarketHistoryFixture fixture) : IClassFixture<PostgreSqlMarketHistoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    // Each test uses its own time range so that tests sharing the database do not interfere.
    private static long Day(int offset) => Start + (offset * 86400L);

    [Fact]
    public async Task ImportsBarsAndReadsThemBackInOrder()
    {
        var bars = Series(500, Day(10));
        await using var context = fixture.CreateContext();
        var store = new PostgreSqlMarketHistoryStore(context);

        var result = await store.SaveBarsAsync(Dataset(bars), Now, CancellationToken.None);
        var read = await store.GetBarsAsync("XAUUSD", "M1", Day(10), Day(11), CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Imported, result.Status);
        Assert.Equal(500, result.BarsInserted);
        Assert.Equal(bars, read);
        var dataset = await context.Datasets.AsNoTracking().SingleAsync(item => item.Sha256 == result.Sha256);
        Assert.Equal(500, dataset.BarsInserted);
        Assert.Equal("Broker-Demo", dataset.SourceServer);
    }

    [Fact]
    public async Task DoesNotImportTheSameFileTwice()
    {
        var dataset = Dataset(Series(5, Day(20)));
        await using var context = fixture.CreateContext();
        var store = new PostgreSqlMarketHistoryStore(context);
        await store.SaveBarsAsync(dataset, Now, CancellationToken.None);

        var second = await store.SaveBarsAsync(dataset, Now, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.AlreadyImported, second.Status);
        Assert.Equal(5, (await store.GetBarsAsync("XAUUSD", "M1", Day(20), Day(21), CancellationToken.None)).Count);
    }

    [Fact]
    public async Task OverlappingExportsWithIdenticalBarsOnlyAddTheNewBars()
    {
        await using var context = fixture.CreateContext();
        var store = new PostgreSqlMarketHistoryStore(context);
        await store.SaveBarsAsync(Dataset(Series(5, Day(30))), Now, CancellationToken.None);

        var result = await store.SaveBarsAsync(Dataset(Series(8, Day(30))), Now, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Imported, result.Status);
        Assert.Equal(3, result.BarsInserted);
        Assert.Equal(5, result.BarsAlreadyPresent);
        Assert.Equal(8, (await store.GetBarsAsync("XAUUSD", "M1", Day(30), Day(31), CancellationToken.None)).Count);
    }

    [Fact]
    public async Task ABarThatChangedBetweenExportsIsAConflictAndNothingIsWritten()
    {
        await using var context = fixture.CreateContext();
        var store = new PostgreSqlMarketHistoryStore(context);
        await store.SaveBarsAsync(Dataset(Series(5, Day(40))), Now, CancellationToken.None);
        var changed = Series(8, Day(40));
        changed[2] = changed[2] with { Spread = 99 };

        var result = await store.SaveBarsAsync(Dataset(changed), Now, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Conflict, result.Status);
        Assert.Equal(1, result.ConflictingBars);
        Assert.Equal(4, result.BarsAlreadyPresent);
        Assert.Equal(5, (await store.GetBarsAsync("XAUUSD", "M1", Day(40), Day(41), CancellationToken.None)).Count);
        Assert.False(await context.Datasets.AnyAsync(item => item.Sha256 == result.Sha256));
    }

    [Fact]
    public async Task ImportsTheFilesWrittenByThePythonExporter()
    {
        await using var context = fixture.CreateContext();
        var importer = new Application.MarketHistoryImporter(new PostgreSqlMarketHistoryStore(context), TimeProvider.System);

        var result = await importer.ImportBarsAsync(FixturePath("XAUUSD_M1_20260105_20260106.manifest.json"), CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Imported, result.Status);
        var bars = await new PostgreSqlMarketHistoryStore(context).GetBarsAsync("XAUUSD", "M1", Start, Start + 300, CancellationToken.None);
        Assert.Equal(265037, bars[0].Close);
    }

    [Fact]
    public async Task TheDatabaseRefusesAnInconsistentBarEvenWithoutTheReader()
    {
        await using var context = fixture.CreateContext();
        var exception = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlRawAsync("""
            INSERT INTO market_history_datasets (sha256, instrument, timeframe, broker_symbol, source_server, requested_from, requested_to, rows, bars_inserted, point, imported_at)
            VALUES (repeat('a', 64), 'XAUUSD', 'M1', 'XAUUSD', 'Demo', now(), now(), 1, 1, 0.01, now());
            INSERT INTO market_history_bars (instrument, timeframe, time, open, high, low, close, tick_volume, spread, real_volume, dataset_sha256)
            VALUES ('XAUUSD', 'M1', 1, 10, 5, 8, 9, 0, 0, 0, repeat('a', 64));
            """));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }
}
