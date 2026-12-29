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
        ArgumentNullException.ThrowIfNull(strategyFactory);
        ArgumentNullException.ThrowIfNull(bars);
        var strategy = strategyFactory(bars);
        var aggregator = new DecisionBarAggregator(decisionTimeframeSeconds);
        var signals = new List<RecordedSignal>();
        var context = new StrategyContext(point, decisionTimeframeSeconds, PositionOpen: false);
        foreach (var bar in bars)
        {
            if (!aggregator.Add(bar)) continue;
            var history = aggregator.Completed;
            var signal = strategy.OnBarClose(history, context);
            if (signal is not null) signals.Add(new RecordedSignal(history[^1].Time, bar.Time, signal));
        }

        return signals;
    }

    /// <summary>
    /// The factory receives the series being replayed, so a strategy may precompute features over it for
    /// speed; this check is what proves that such features never use bars after the decision.
    /// Runs the strategy twice: on the real bars, then with every bar from <paramref name="cutTime"/> on
    /// shifted 5% up. Signals decided with bars before the cut (executed at the cut at the latest) must not change; any difference means the strategy
    /// used data it could not have had. Returns the differing signals (empty when the strategy is clean).
    /// </summary>
    public static IReadOnlyList<string> FindLookahead(Func<IReadOnlyList<HistoricalBar>, IBarStrategy> strategyFactory, IReadOnlyList<HistoricalBar> bars, decimal point, int decisionTimeframeSeconds, long cutTime)
    {
        var real = CollectSignals(strategyFactory, bars, point, decisionTimeframeSeconds).Where(item => item.ExecutionTime <= cutTime).ToArray();
        var altered = bars.Select(bar => bar.Time < cutTime ? bar : bar with
        {
            Open = bar.Open * 105 / 100,
            High = bar.High * 105 / 100,
            Low = bar.Low * 105 / 100,
            Close = bar.Close * 105 / 100
        }).ToArray();
        var shifted = CollectSignals(strategyFactory, altered, point, decisionTimeframeSeconds).Where(item => item.ExecutionTime <= cutTime).ToArray();
        var differences = new List<string>();
        var count = Math.Max(real.Length, shifted.Length);
        for (var index = 0; index < count; index++)
        {
            var left = index < real.Length ? real[index] : null;
            var right = index < shifted.Length ? shifted[index] : null;
            if (left != right) differences.Add($"signal {index + 1}: {Describe(left)} became {Describe(right)}");
        }

        return differences;
    }

    private static string Describe(RecordedSignal? signal) =>
        signal is null ? "nothing" : $"{signal.Signal.Side} at {signal.ExecutionTime} (stop {signal.Signal.StopPoints}, target {signal.Signal.TargetPoints})";
}
