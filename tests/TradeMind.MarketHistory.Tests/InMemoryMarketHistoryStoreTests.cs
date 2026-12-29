using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Domain;
using static TradeMind.MarketHistory.Tests.TestDatasets;

namespace TradeMind.MarketHistory.Tests;

/// <summary>Store contract; the PostgreSQL store runs the same scenarios in its integration tests.</summary>
public sealed class InMemoryMarketHistoryStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    private readonly InMemoryMarketHistoryStore store = new();

    [Fact]
    public async Task ImportsBarsAndReadsThemBackInOrder()
    {
        var result = await store.SaveBarsAsync(Dataset(Series(5)), Now, CancellationToken.None);
        var bars = await store.GetBarsAsync("XAUUSD", "M1", Start + 60, Start + 240, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Imported, result.Status);
        Assert.Equal(5, result.BarsInserted);
        Assert.Equal([Start + 60, Start + 120, Start + 180], bars.Select(bar => bar.Time));
    }

    [Fact]
    public async Task DoesNotImportTheSameFileTwice()
    {
        var dataset = Dataset(Series(5));
        await store.SaveBarsAsync(dataset, Now, CancellationToken.None);

        var second = await store.SaveBarsAsync(dataset, Now, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.AlreadyImported, second.Status);
        Assert.Equal(0, second.BarsInserted);
    }

    [Fact]
    public async Task OverlappingExportsWithIdenticalBarsOnlyAddTheNewBars()
    {
        await store.SaveBarsAsync(Dataset(Series(5)), Now, CancellationToken.None);

        var result = await store.SaveBarsAsync(Dataset(Series(8)), Now, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Imported, result.Status);
        Assert.Equal(3, result.BarsInserted);
        Assert.Equal(5, result.BarsAlreadyPresent);
        Assert.Equal(8, (await store.GetBarsAsync("XAUUSD", "M1", 0, long.MaxValue, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task ABarThatChangedBetweenExportsIsAConflictAndNothingIsWritten()
    {
        await store.SaveBarsAsync(Dataset(Series(5)), Now, CancellationToken.None);
        var changed = Series(8);
        changed[2] = changed[2] with { Close = changed[2].Close + 1 };

        var result = await store.SaveBarsAsync(Dataset(changed), Now, CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Conflict, result.Status);
        Assert.Equal(1, result.ConflictingBars);
        Assert.Equal(0, result.BarsInserted);
        Assert.Equal(5, (await store.GetBarsAsync("XAUUSD", "M1", 0, long.MaxValue, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task TheImporterVerifiesTheFileBeforeSaving()
    {
        var importer = new MarketHistoryImporter(store, TimeProvider.System);

        var result = await importer.ImportBarsAsync(FixturePath("XAUUSD_M1_20260105_20260106.manifest.json"), CancellationToken.None);

        Assert.Equal(MarketDatasetImportStatus.Imported, result.Status);
        Assert.Equal(5, (await store.GetBarsAsync("XAUUSD", "M1", 0, long.MaxValue, CancellationToken.None)).Count);
    }
}
