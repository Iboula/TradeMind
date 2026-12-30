using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>Fail-closed research input boundary for MT5 schema v1 (server epoch, end exclusive).</summary>
public static class ResearchDataBoundary
{
    public const string ReservedFromDay = "2026-09-01";
    public static readonly long ReservedFrom = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    public static HistoricalBarDataset ReadBars(string manifestPath, Action<byte[], byte[]>? captureVerifiedBytes = null) =>
        ValidateRows(Mt5DatasetReader.ReadBars(manifestPath, ValidateManifest, captureVerifiedBytes));

    public static HistoricalBarDataset ValidateRows(HistoricalBarDataset dataset)
    {
        ValidateManifest(dataset.Manifest);
        // Metadata alone is not proof. Reject inconsistent payloads before providing any bar to a strategy.
        if (dataset.Bars.Any(bar => bar.Time < dataset.Manifest.RequestedFrom.ToUnixTimeSeconds()
            || bar.Time >= dataset.Manifest.RequestedTo.ToUnixTimeSeconds()))
            throw new MarketDatasetException("RESEARCH_RANGE_MISMATCH", "Bar times are outside the manifest's requested interval.");
        return dataset;
    }

    public static void ValidateManifest(MarketDatasetManifest manifest)
    {
        if (manifest.RequestedFrom >= manifest.RequestedTo || manifest.RequestedTo.ToUnixTimeSeconds() > ReservedFrom)
            throw new MarketDatasetException("RESERVED_PERIOD", $"Research needs a separate export ending no later than {ReservedFromDay} (exclusive); the payload was not opened.");
    }

    public static void ValidateExternalTimes(IEnumerable<long> availableAt)
    {
        if (availableAt.Any(time => time >= ReservedFrom))
            throw new MarketDatasetException("RESERVED_PERIOD", "External research data contains reserved-period timestamps; supply a separate research-only file.");
    }
}
