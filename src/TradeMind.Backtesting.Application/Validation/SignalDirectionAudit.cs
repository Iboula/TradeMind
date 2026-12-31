using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>Greedy disjoint signal observations grouped by broker server day, in price points.</summary>
public sealed record SignalAuditDay(long ServerDay, int Observations, decimal SignedPointsSum, decimal CostPointsSum);

/// <summary>Descriptive, capital-independent observations, not simulated trades or independent statistical trials.</summary>
public sealed record SignalHorizonAudit(
    int Minutes, int Evaluated, int InsufficientWindow, int Gap, int CrossServerDay,
    int LongSignals, int ShortSignals, int CorrectDirection, int FlatPrice, int PositiveAfterCosts,
    decimal? MeanSignedPoints, decimal? MeanNetPoints, decimal? MeanInvertedNetPoints,
    decimal? MeanSymmetricDirectionNetPoints, int ActiveServerDays,
    int NonOverlappingEvaluated, decimal? NonOverlappingMeanNetPoints)
{
    public IReadOnlyList<SignalAuditDay> NonOverlappingDays { get; init; } = [];
}

public sealed record SignalDirectionAuditReport(
    string Strategy, string Variant, string Instrument, string Currency, string DatasetSha256,
    DateTimeOffset OutOfSampleFromUtc, DateTimeOffset ToUtc, long SpreadPoints, decimal CommissionPerLot,
    int Signals, int SkippedAfterGap, int StaleSignals, IReadOnlyList<SignalHorizonAudit> Horizons)
{
    public string Protocol => "signal-direction-audit-v2";
    public bool ResearchOnly => true;
    public bool DiagnosticOnly => true;
}

public static class SignalDirectionAudit
{
    private static readonly int[] Horizons = [15, 60, 240];
    private const int Minute = 60;
    private const int ServerDay = 86400;

    public static SignalDirectionAuditReport Run(HistoricalBarDataset dataset, string strategyName, string variant,
        Func<IReadOnlyList<HistoricalBar>, IBarStrategy> factory, BacktestSettings settings)
    {
        if (dataset.Manifest.Timeframe != "M1" || settings.DecisionTimeframeSeconds != 900)
            throw new ArgumentException("The fixed audit requires M1 observations and M15 decisions.");
        if (settings.Point <= 0 || settings.Instrument.TickSize <= 0 || settings.Instrument.TickValue.Amount <= 0
            || settings.Costs.SpreadPoints <= 0 || settings.Costs.RoundTripCommissionPerLot < 0)
            throw new ArgumentException("The audit requires positive point/tick/spread and nonnegative commission.");
        var (_, window) = StrategyValidator.Split(dataset, 0.6m);
        var bars = window.Bars;
        var pointValue = settings.Instrument.TickValue.Amount * settings.Point / settings.Instrument.TickSize;
        var commissionPoints = settings.Costs.RoundTripCommissionPerLot / pointValue;

        // Pass one: only completed history is visible to the frozen strategy; no positions or future outcomes.
        var strategy = factory(bars);
        var aggregator = new DecisionBarAggregator(900, Minute);
        var opportunities = new List<(int Index, TradeSide Side)>();
        int signals = 0, skipped = 0, stale = 0;
        for (var index = 0; index < bars.Count; index++)
        {
            var bar = bars[index];
            if (!aggregator.Add(bar)) continue;
            var signal = strategy.OnBarClose(aggregator.Completed, new StrategyContext(settings.Point, 900, false));
            if (signal is null) continue;
            signal.Validate();
            signals++;
            if (index > 0 && bar.Time - bars[index - 1].Time != Minute) { skipped++; continue; }
            if ((signal.RequiredEntryTime is { } required && bar.Time != required) ||
                (signal.EntryPriceLimit is { } limit && (signal.Side == TradeSide.Long ? bar.Open > limit : bar.Open < limit)))
            {
                stale++;
                continue;
            }
            opportunities.Add((index, signal.Side));
        }

        // Pass two: fixed wall-clock horizons; exact next-open to future-open, no stops/targets or account simulation.
        var reports = new List<SignalHorizonAudit>();
        foreach (var minutes in Horizons)
        {
            int evaluated = 0, tail = 0, gap = 0, crossDay = 0, longs = 0, shorts = 0, correct = 0, flat = 0, positive = 0;
            int nonOverlapping = 0;
            long lastNonOverlappingExit = long.MinValue;
            decimal grossSum = 0, netSum = 0, invertedSum = 0, nonOverlappingSum = 0;
            var days = new HashSet<long>();
            var disjointDays = new Dictionary<long, (int Count, decimal Gross, decimal Cost)>();
            foreach (var (index, side) in opportunities)
            {
                var entry = bars[index];
                if (entry.Time + minutes * Minute > bars[^1].Time) { tail++; continue; }
                if (index + minutes >= bars.Count) { gap++; continue; }
                var exit = bars[index + minutes];
                // Sorted, unique aligned M1 timestamps and exact index/time delta imply no missing intermediate minute.
                if (exit.Time - entry.Time != minutes * Minute) { gap++; continue; }
                if (entry.Time / ServerDay != exit.Time / ServerDay) { crossDay++; continue; }
                var move = (decimal)exit.Open - entry.Open;
                var entrySpread = Math.Max(entry.Spread, settings.Costs.SpreadPoints);
                var exitSpread = Math.Max(exit.Spread, settings.Costs.SpreadPoints);
                var isLong = side == TradeSide.Long;
                var signed = isLong ? move : -move;
                var cost = (isLong ? entrySpread : exitSpread) + commissionPoints;
                var net = signed - (isLong ? entrySpread : exitSpread) - commissionPoints;
                var inverse = -signed - (isLong ? exitSpread : entrySpread) - commissionPoints;
                evaluated++;
                if (isLong) longs++; else shorts++;
                if (signed > 0) correct++;
                if (signed == 0) flat++;
                if (net > 0) positive++;
                grossSum += signed;
                netSum += net;
                invertedSum += inverse;
                days.Add(entry.Time / ServerDay);
                if (entry.Time >= lastNonOverlappingExit)
                {
                    nonOverlapping++;
                    nonOverlappingSum += net;
                    lastNonOverlappingExit = exit.Time;
                    var serverDay = entry.Time / ServerDay;
                    var previous = disjointDays.GetValueOrDefault(serverDay);
                    disjointDays[serverDay] = (previous.Count + 1, previous.Gross + signed, previous.Cost + cost);
                }
            }

            decimal? Mean(decimal sum, int count) => count == 0 ? null : sum / count;
            reports.Add(new SignalHorizonAudit(minutes, evaluated, tail, gap, crossDay, longs, shorts, correct, flat, positive,
                Mean(grossSum, evaluated), Mean(netSum, evaluated), Mean(invertedSum, evaluated),
                Mean((netSum + invertedSum) / 2, evaluated), days.Count,
                nonOverlapping, Mean(nonOverlappingSum, nonOverlapping))
            {
                NonOverlappingDays = disjointDays.OrderBy(pair => pair.Key)
                    .Select(pair => new SignalAuditDay(pair.Key, pair.Value.Count, pair.Value.Gross, pair.Value.Cost)).ToArray()
            });
        }
        return new SignalDirectionAuditReport(strategyName, variant, dataset.Manifest.Instrument,
            settings.Instrument.TickValue.Currency.Value, dataset.Manifest.Sha256,
            settings.Clock.ToUtc(bars[0].Time), settings.Clock.ToUtc(bars[^1].Time),
            settings.Costs.SpreadPoints, settings.Costs.RoundTripCommissionPerLot,
            signals, skipped, stale, reports);
    }
}
