using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Strategies;

public static class Indicators
{
    /// <summary>Average true range in points over the last <paramref name="period"/> completed bars, or null if too few.</summary>
    public static decimal? AverageTrueRange(IReadOnlyList<HistoricalBar> history, int period)
    {
        if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
        if (history.Count < period + 1) return null;
        decimal sum = 0;
        for (var index = history.Count - period; index < history.Count; index++)
        {
            var bar = history[index];
            var previousClose = history[index - 1].Close;
            sum += Math.Max(bar.High - bar.Low, Math.Max(Math.Abs(bar.High - previousClose), Math.Abs(bar.Low - previousClose)));
        }

        return sum / period;
    }
}

/// <summary>
/// Reference strategy, not a recommendation: buys a close above the highest high of the previous
/// <c>lookback</c> bars, sells a close below the lowest low. Stop at a multiple of the ATR, target at a
/// multiple of the stop. It exists to exercise the backtest engine and as a baseline for comparison.
/// </summary>
public sealed class DonchianBreakoutStrategy(int lookback = 20, int atrPeriod = 14, decimal stopAtr = 1.5m, decimal targetR = 2m) : IBarStrategy
{
    public string Name => $"donchian-breakout(lookback={lookback}, atr={atrPeriod}, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < Math.Max(lookback, atrPeriod) + 1) return null;
        var atr = Indicators.AverageTrueRange(history, atrPeriod);
        if (atr is not > 0) return null;
        var last = history[^1];
        long highest = long.MinValue, lowest = long.MaxValue;
        for (var index = history.Count - 1 - lookback; index < history.Count - 1; index++)
        {
            highest = Math.Max(highest, history[index].High);
            lowest = Math.Min(lowest, history[index].Low);
        }

        var stop = (long)Math.Ceiling(atr.Value * stopAtr);
        var target = (long)Math.Ceiling(stop * targetR);
        if (last.Close > highest) return new StrategySignal(TradeSide.Long, stop, target, $"close above the {lookback}-bar high");
        if (last.Close < lowest) return new StrategySignal(TradeSide.Short, stop, target, $"close below the {lookback}-bar low");
        return null;
    }
}

/// <summary>
/// Null benchmark: enters at random with a fixed seed, same stop and target rules as the breakout.
/// A strategy that does not beat it after costs has no demonstrated edge.
/// </summary>
public sealed class RandomEntryStrategy(int seed, decimal probability = 0.05m, int atrPeriod = 14, decimal stopAtr = 1.5m, decimal targetR = 2m) : IBarStrategy
{
    private readonly Random random = new(seed);

    public string Name => $"random-entry(seed={seed}, p={probability}, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        // Draw on every bar so the sequence does not depend on whether a position is open.
        var draw = (decimal)random.NextDouble();
        var side = random.Next(2) == 0 ? TradeSide.Long : TradeSide.Short;
        if (context.PositionOpen || draw >= probability) return null;
        var atr = Indicators.AverageTrueRange(history, atrPeriod);
        if (atr is not > 0) return null;
        var stop = (long)Math.Ceiling(atr.Value * stopAtr);
        return new StrategySignal(side, stop, (long)Math.Ceiling(stop * targetR), "random entry");
    }
}

public static class ReferenceStrategies
{
    public static Func<IReadOnlyList<HistoricalBar>, IBarStrategy> Create(string name, int seed = 1) => name switch
    {
        "donchian" => _ => new DonchianBreakoutStrategy(),
        "random" => _ => new RandomEntryStrategy(seed),
        _ => throw new ArgumentException($"Unknown strategy '{name}'. Use donchian or random.", nameof(name))
    };
}
