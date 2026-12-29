using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Application;

public interface IMarketHistoryStore
{
    /// <summary>
    /// Saves a verified dataset atomically. A dataset already imported (same SHA-256) is not written again.
    /// A bar that already exists with different values is a conflict: nothing is written.
    /// </summary>
    Task<MarketDatasetImportResult> SaveBarsAsync(HistoricalBarDataset dataset, DateTimeOffset importedAt, CancellationToken cancellationToken);

    Task<IReadOnlyList<HistoricalBar>> GetBarsAsync(string instrument, string timeframe, long fromInclusive, long toExclusive, CancellationToken cancellationToken);
}

public sealed class MarketHistoryImporter(IMarketHistoryStore store, TimeProvider timeProvider)
{
    public Task<MarketDatasetImportResult> ImportBarsAsync(string manifestPath, CancellationToken cancellationToken)
    {
        var dataset = Mt5DatasetReader.ReadBars(manifestPath);
        return store.SaveBarsAsync(dataset, timeProvider.GetUtcNow(), cancellationToken);
    }
}

public sealed class InMemoryMarketHistoryStore : IMarketHistoryStore
{
    private readonly object gate = new();
    private readonly HashSet<string> datasets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Instrument, string Timeframe, long Time), HistoricalBar> bars = [];

    public Task<MarketDatasetImportResult> SaveBarsAsync(HistoricalBarDataset dataset, DateTimeOffset importedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        cancellationToken.ThrowIfCancellationRequested();
        var manifest = dataset.Manifest;
        lock (gate)
        {
            if (datasets.Contains(manifest.Sha256))
                return Task.FromResult(new MarketDatasetImportResult(MarketDatasetImportStatus.AlreadyImported, manifest.Sha256, manifest.Rows, 0, manifest.Rows, 0));
            int present = 0, conflicts = 0;
            foreach (var bar in dataset.Bars)
            {
                if (bars.TryGetValue((manifest.Instrument, manifest.Timeframe!, bar.Time), out var existing))
                {
                    if (existing == bar) present++;
                    else conflicts++;
                }
            }

            if (conflicts > 0)
                return Task.FromResult(new MarketDatasetImportResult(MarketDatasetImportStatus.Conflict, manifest.Sha256, manifest.Rows, 0, present, conflicts));
            foreach (var bar in dataset.Bars)
                bars.TryAdd((manifest.Instrument, manifest.Timeframe!, bar.Time), bar);
            datasets.Add(manifest.Sha256);
            return Task.FromResult(new MarketDatasetImportResult(MarketDatasetImportStatus.Imported, manifest.Sha256, manifest.Rows, manifest.Rows - present, present, 0));
        }
    }

    public Task<IReadOnlyList<HistoricalBar>> GetBarsAsync(string instrument, string timeframe, long fromInclusive, long toExclusive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            IReadOnlyList<HistoricalBar> result = bars
                .Where(item => item.Key.Instrument == instrument && item.Key.Timeframe == timeframe && item.Key.Time >= fromInclusive && item.Key.Time < toExclusive)
                .Select(item => item.Value)
                .OrderBy(item => item.Time)
                .ToArray();
            return Task.FromResult(result);
        }
    }
}
