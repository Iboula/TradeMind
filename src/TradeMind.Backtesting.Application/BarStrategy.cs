using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application;

public sealed record StrategyContext(decimal Point, int DecisionTimeframeSeconds, bool PositionOpen);

/// <summary>
/// A strategy decides at the close of a decision bar. It only ever receives completed bars: the bar that
/// opens after the decision is not in the history, so a strategy cannot read the future.
/// </summary>
public interface IBarStrategy
{
    string Name { get; }

    StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context);
}

/// <summary>Builds completed decision bars (for example M15) from base bars (M1), aligned on server time.</summary>
public sealed class DecisionBarAggregator(int timeframeSeconds)
{
    private readonly List<HistoricalBar> completed = [];
    private HistoricalBar? current;

    public int TimeframeSeconds { get; } = timeframeSeconds > 0 ? timeframeSeconds : throw new ArgumentOutOfRangeException(nameof(timeframeSeconds));

    public IReadOnlyList<HistoricalBar> Completed => completed.AsReadOnly();

    /// <summary>
    /// Adds a base bar. Returns true when this bar starts a new decision bar, which means the previous one
    /// has just closed and the strategy can decide before this bar's open is traded.
    /// </summary>
    public bool Add(HistoricalBar bar)
    {
        var bucket = bar.Time - (bar.Time % TimeframeSeconds);
        if (current is { } open && open.Time == bucket)
        {
            current = open with
            {
                High = Math.Max(open.High, bar.High),
                Low = Math.Min(open.Low, bar.Low),
                Close = bar.Close,
                TickVolume = open.TickVolume + bar.TickVolume,
                Spread = Math.Max(open.Spread, bar.Spread),
                RealVolume = open.RealVolume + bar.RealVolume
            };
            return false;
        }

        var closedOne = current is not null;
        if (current is { } previous) completed.Add(previous);
        current = bar with { Time = bucket };
        return closedOne;
    }
}

public sealed record RecordedSignal(long DecisionTime, long ExecutionTime, StrategySignal Signal);

public static class LookaheadCheck
{
    /// <summary>Every signal the strategy gives over the bars, assuming it is always flat.</summary>
    public static IReadOnlyList<RecordedSignal> CollectSignals(Func<IReadOnlyList<HistoricalBar>, IBarStrategy> strategyFactory, IReadOnlyList<HistoricalBar> bars, decimal point, int decisionTimeframeSeconds)
    {
        return CollectSignalsUntil(strategyFactory, bars, point, decisionTimeframeSeconds, long.MaxValue);
    }

    private static IReadOnlyList<RecordedSignal> CollectSignalsUntil(Func<IReadOnlyList<HistoricalBar>, IBarStrategy> strategyFactory, IReadOnlyList<HistoricalBar> bars, decimal point, int decisionTimeframeSeconds, long cutoff)
    {
        ArgumentNullException.ThrowIfNull(strategyFactory);
        ArgumentNullException.ThrowIfNull(bars);
        var strategy = strategyFactory(bars);
        var aggregator = new DecisionBarAggregator(decisionTimeframeSeconds);
        var signals = new List<RecordedSignal>();
        var context = new StrategyContext(point, decisionTimeframeSeconds, PositionOpen: false);
        foreach (var bar in bars)
        {
            if (bar.Time > cutoff) break;
            if (!aggregator.Add(bar)) continue;
            var history = aggregator.Completed;
            var signal = strategy.OnBarClose(history, context);
            if (signal is not null) signals.Add(new RecordedSignal(history[^1].Time, bar.Time, signal));
        }

        return signals;
    }

    /// <summary>
    /// Diagnostic (not a proof of causality): compare past signals with a truncated dataset and
    /// with a changed suffix, including the execution bar which the decision must not observe.
    /// </summary>
    public static IReadOnlyList<string> FindLookahead(Func<IReadOnlyList<HistoricalBar>, IBarStrategy> strategyFactory, IReadOnlyList<HistoricalBar> bars, decimal point, int decisionTimeframeSeconds, long cutTime)
    {
        var real = CollectSignals(strategyFactory, bars, point, decisionTimeframeSeconds);
        return CompareCut(strategyFactory, bars, point, decisionTimeframeSeconds, cutTime, real);
    }

    /// <summary>Check three deterministic cuts, stopping at the first detected violation.</summary>
    public static IReadOnlyList<string> FindLookaheadAcrossCuts(Func<IReadOnlyList<HistoricalBar>, IBarStrategy> strategyFactory, IReadOnlyList<HistoricalBar> bars, decimal point, int decisionTimeframeSeconds)
    {
        ArgumentNullException.ThrowIfNull(bars);
        if (bars.Count < 2) return [];
        var real = CollectSignals(strategyFactory, bars, point, decisionTimeframeSeconds);
        foreach (var index in new[] { bars.Count / 4, bars.Count / 2, (int)(3L * bars.Count / 4) }.Distinct().Where(i => i > 0 && i < bars.Count))
        {
            var differences = CompareCut(strategyFactory, bars, point, decisionTimeframeSeconds, bars[index].Time, real);
            if (differences.Count != 0) return differences;
        }
        return [];
    }

    private static IReadOnlyList<string> CompareCut(Func<IReadOnlyList<HistoricalBar>, IBarStrategy> factory, IReadOnlyList<HistoricalBar> bars, decimal point, int timeframe, long cutTime, IReadOnlyList<RecordedSignal> real)
    {
        var expected = real.Where(item => item.ExecutionTime <= cutTime).ToArray();
        var prefix = bars.TakeWhile(bar => bar.Time <= cutTime).ToArray();
        var altered = bars.Select(bar => bar.Time < cutTime ? bar : bar with
        {
            Open = bar.Open * 105 / 100,
            High = bar.High * 105 / 100,
            Low = bar.Low * 105 / 100,
            Close = bar.Close * 105 / 100,
            TickVolume = bar.TickVolume / 2 + 1,
            RealVolume = bar.RealVolume / 2 + 1,
            Spread = bar.Spread / 2 + 1
        }).ToArray();
        var differences = new List<string>();
        Compare("truncated suffix", prefix);
        Compare("perturbed suffix", altered);
        return differences;

        void Compare(string caseName, IReadOnlyList<HistoricalBar> replay)
        {
            // The factory still sees the full replay, but decisions after the cut are unnecessary.
            var actual = CollectSignalsUntil(factory, replay, point, timeframe, cutTime);
            var count = Math.Max(expected.Length, actual.Count);
            for (var index = 0; index < count; index++)
            {
                var left = index < expected.Length ? expected[index] : null;
                var right = index < actual.Count ? actual[index] : null;
                if (left != right) differences.Add($"cut {cutTime}, {caseName}, signal {index + 1}: {Describe(left)} became {Describe(right)}");
            }
        }
    }

    private static string Describe(RecordedSignal? signal) =>
        signal is null ? "nothing" : $"{signal.Signal.Side} at {signal.ExecutionTime} (stop {signal.Signal.StopPoints}, target {signal.Signal.TargetPoints})";
}
