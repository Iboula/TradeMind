using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>Historical feasibility replay only; deliberately has no validation verdict.</summary>
public sealed record CapitalDiagnosticReport(
    string Strategy, string Variant, string Instrument, string Currency, string DatasetSha256,
    DateTimeOffset OutOfSampleFromUtc, DateTimeOffset ToUtc, string DecisionTimeframe,
    long SpreadPoints, decimal CommissionPerLot, BacktestStatistics OutOfSample,
    IReadOnlyDictionary<string, int> RejectionCounts)
{
    public string Protocol => "capital-diagnostic-v1";
    public bool ResearchOnly => true;
    public string CapitalMode => CapitalReplayMode.Continuous;
}

public static class CapitalDiagnostic
{
    public static async Task<CapitalDiagnosticReport> RunAsync(
        HistoricalBarDataset dataset, string strategy, string variant,
        Func<IReadOnlyList<HistoricalBar>, IBarStrategy> factory, BacktestSettings settings,
        CancellationToken cancellationToken)
    {
        // Same temporal split and cold start as ValidateAsync; never use the training rows to replay.
        var (_, window) = StrategyValidator.Split(dataset, 0.6m);
        var replay = await new BacktestEngine().RunAsync(window, factory(window.Bars), settings, cancellationToken).ConfigureAwait(false);
        var counts = replay.Rejections.GroupBy(item => item.Code, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        return new CapitalDiagnosticReport(strategy, variant, replay.Instrument, replay.Currency, dataset.Manifest.Sha256,
            replay.FromUtc, replay.ToUtc, replay.DecisionTimeframe, settings.Costs.SpreadPoints, settings.Costs.RoundTripCommissionPerLot,
            replay.Statistics, counts);
    }
}
