using TradeMind.Backtesting.Application.ExternalData;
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

public sealed record StrategyVariant(string Label, Func<IReadOnlyList<HistoricalBar>, IBarStrategy> Factory);

public static class ReferenceStrategies
{
    public static Func<IReadOnlyList<HistoricalBar>, IBarStrategy> Create(string name, int seed = 1) => name switch
    {
        "donchian" => _ => new DonchianBreakoutStrategy(),
        "random" => _ => new RandomEntryStrategy(seed),
        "opening-range" => _ => new OpeningRangeBreakoutStrategy(10),
        "ema-pullback" => _ => new EmaPullbackStrategy(),
        "squeeze-breakout" => _ => new BollingerSqueezeBreakoutStrategy(),
        "rsi2-pullback" => _ => new RsiPullbackStrategy(),
        "time-of-day" => _ => new TimeOfDayMomentumStrategy(16),
        "rsi2-calm" => _ => new CalmRsiPullbackStrategy(),
        _ => throw new ArgumentException($"Unknown strategy '{name}'. Use donchian, opening-range, ema-pullback, squeeze-breakout, rsi2-pullback, time-of-day, rsi2-calm or random.", nameof(name))
    };

    /// <summary>Names of the families that need external data (spec 012).</summary>
    public static IReadOnlySet<string> DataFamilies { get; } = new HashSet<string>(StringComparer.Ordinal) { "funding-contrarian", "oi-flush", "retail-crowding", "macro-reaction", "intraday-momentum" };

    /// <summary>Parameter grids of the families that read external data (spec 012).</summary>
    public static IReadOnlyList<StrategyVariant> Variants(string name, ExternalMarketData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!DataFamilies.Contains(name)) return Variants(name);
        static T Need<T>(T? value, string what) where T : class => value ?? throw new ArgumentException($"This strategy needs {what}.");
        return name switch
        {
            "funding-contrarian" =>
                [.. from z in new[] { 1.5m, 2m, 2.5m }
                    from target in new[] { 1.5m, 2m }
                    select new StrategyVariant($"z={z}, target={target}R", _ => new FundingContrarianStrategy(Need(data.FundingRate, "funding rates (--binance)"), 90, z, 1.5m, target))],
            "oi-flush" =>
                [.. from drop in new[] { 0.01m, 0.02m }
                    from move in new[] { 1m, 2m }
                    from target in new[] { 1m, 2m }
                    select new StrategyVariant($"oi drop={drop:P0}, move={move}xATR, target={target}R", _ => new OpenInterestFlushStrategy(Need(data.OpenInterest, "open interest (--binance)"), drop, move, 1.5m, target))],
            "retail-crowding" =>
                [.. from z in new[] { 2m, 3m }
                    from target in new[] { 1.5m, 2m }
                    select new StrategyVariant($"z={z}, target={target}R", _ => new RetailCrowdingStrategy(Need(data.RetailLongShortRatio, "the long/short ratio (--binance)"), 2016, z, 1.5m, target))],
            "intraday-momentum" =>
                [.. from first in new[] { 30, 60 }
                    from hold in new[] { 30, 60 }
                    from stop in new[] { 1m, 2m }
                    select new StrategyVariant($"first={first} min, hold={hold} min, stop={stop}xATR", _ => new IntradayMomentumStrategy(TradeMind.MarketHistory.Application.Quality.BrokerServerClock.NewYorkPlusSeven, first, hold, stop))],
            _ =>
                [.. from only in new[] { (string?)null, "US CPI" }
                    from follow in new[] { true, false }
                    from hold in new long?[] { 3600, null }
                    select new StrategyVariant($"{only ?? "all"}, {(follow ? "follow" : "fade")}, {(hold is null ? "stop/target" : "exit 60 min")}", _ => new MacroReactionStrategy(Need(data.MacroEvents, "the macro calendar (--events)"), follow, 1m, 2m, only, hold))],
        };
    }

    /// <summary>The parameter grid explored on the in-sample part of the data (spec 010).</summary>
    public static IReadOnlyList<StrategyVariant> Variants(string name) => name switch
    {
        "donchian" =>
            [.. from lookback in new[] { 10, 20, 40 }
                from target in new[] { 1.5m, 2m, 3m }
                select new StrategyVariant($"lookback={lookback}, target={target}R", _ => new DonchianBreakoutStrategy(lookback, 14, 1.5m, target))],
        "opening-range" =>
            [.. from start in new[] { 10, 16 }
                from range in new[] { 2, 4 }
                from target in new[] { 1.5m, 2m, 3m }
                select new StrategyVariant($"start={start}h, range={range} bars, target={target}R", _ => new OpeningRangeBreakoutStrategy(start, range, target))],
        "ema-pullback" =>
            [.. from stop in new[] { 0.75m, 1m, 1.5m }
                from target in new[] { 1.5m, 2m, 3m }
                select new StrategyVariant($"stop={stop}xATR, target={target}R", _ => new EmaPullbackStrategy(20, 50, 14, stop, target))],
        "squeeze-breakout" =>
            [.. from share in new[] { 0.1m, 0.2m, 0.3m }
                from target in new[] { 1.5m, 2m, 3m }
                select new StrategyVariant($"squeeze={share:0.0}, target={target}R", _ => new BollingerSqueezeBreakoutStrategy(20, 2m, 100, share, target))],
        "rsi2-pullback" =>
            [.. from threshold in new[] { 5m, 10m }
                from stop in new[] { 1m, 1.5m }
                from target in new[] { 1m, 1.5m, 2m }
                select new StrategyVariant($"rsi={threshold}, stop={stop}xATR, target={target}R", _ => new RsiPullbackStrategy(200, threshold, 14, stop, target))],
        "time-of-day" =>
            [.. from hour in new[] { 3, 10, 16 }
                from lookback in new[] { 4, 16 }
                from target in new[] { 1m, 2m }
                select new StrategyVariant($"entry={hour:00}h, lookback={lookback} bars, target={target}R", _ => new TimeOfDayMomentumStrategy(hour, lookback, 14, 1m, target))],
        "rsi2-calm" =>
            [.. from ratio in new[] { 0.8m, 1m }
                from threshold in new[] { 5m, 10m }
                from target in new[] { 1m, 1.5m }
                select new StrategyVariant($"ratio<{ratio}, rsi={threshold}, target={target}R", _ => new CalmRsiPullbackStrategy(ratio, threshold, 1.5m, target))],
        _ => throw new ArgumentException($"No parameter grid for '{name}'.", nameof(name))
    };
}
