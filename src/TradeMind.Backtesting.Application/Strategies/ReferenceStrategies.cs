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

/// <param name="Scaled">The same variant with its numeric settings multiplied by a factor (robustness check, spec 013).</param>
public sealed record StrategyVariant(string Label, Func<IReadOnlyList<HistoricalBar>, IBarStrategy> Factory, Func<decimal, Func<IReadOnlyList<HistoricalBar>, IBarStrategy>>? Scaled = null);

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
        "ict-liquidity" => _ => new IctLiquiditySweepStrategy(),
        _ => throw new ArgumentException($"Unknown strategy '{name}'. Use donchian, opening-range, ema-pullback, squeeze-breakout, rsi2-pullback, time-of-day, rsi2-calm or random.", nameof(name))
    };

    private static StrategyVariant V(string label, Func<decimal, Func<IReadOnlyList<HistoricalBar>, IBarStrategy>> scaled) => new(label, scaled(1m), scaled);

    private static int I(int value, decimal factor) => Math.Max(1, (int)Math.Round(value * factor, MidpointRounding.AwayFromZero));

    /// <summary>Scales a duration in minutes and keeps it a multiple of 15 (the decision timeframe).</summary>
    private static int Quarter(int minutes, decimal factor) => Math.Max(15, (int)Math.Round(minutes * factor / 15m, MidpointRounding.AwayFromZero) * 15);

    /// <summary>Names of the families that need external data (spec 012).</summary>
    public static IReadOnlySet<string> DataFamilies { get; } = new HashSet<string>(StringComparer.Ordinal) { "funding-contrarian", "oi-flush", "retail-crowding", "macro-reaction", "intraday-momentum", "session-momentum", "kronos", "smt-divergence" };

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
                    select V($"z={z}, target={target}R", k => _ => new FundingContrarianStrategy(Need(data.FundingRate, "funding rates (--binance)"), I(90, k), z * k, 1.5m * k, target * k))],
            "oi-flush" =>
                [.. from drop in new[] { 0.01m, 0.02m }
                    from move in new[] { 1m, 2m }
                    from target in new[] { 1m, 2m }
                    select V($"oi drop={drop:P0}, move={move}xATR, target={target}R", k => _ => new OpenInterestFlushStrategy(Need(data.OpenInterest, "open interest (--binance)"), drop * k, move * k, 1.5m * k, target * k))],
            "retail-crowding" =>
                [.. from z in new[] { 2m, 3m }
                    from target in new[] { 1.5m, 2m }
                    select V($"z={z}, target={target}R", k => _ => new RetailCrowdingStrategy(Need(data.RetailLongShortRatio, "the long/short ratio (--binance)"), I(2016, k), z * k, 1.5m * k, target * k))],
            "kronos" =>
                [.. from threshold in new[] { 0.25m, 0.5m, 1m }
                    from stop in new[] { 1m, 1.5m }
                    from target in new[] { 1.5m, 10m }
                    select V($"move>{threshold}xATR, stop={stop}xATR, {(target == 10m ? "exit 60 min" : $"target={target}R or 60 min")}", k => _ => new KronosForecastStrategy(Need(data.KronosReturn, "Kronos forecasts (--kronos)"), threshold * k, stop * k, target == 10m ? 10m : target * k, 3600))],
            "intraday-momentum" =>
                [.. from first in new[] { 30, 60 }
                    from hold in new[] { 30, 60 }
                    from stop in new[] { 1m, 2m }
                    select V($"first={first} min, hold={hold} min, stop={stop}xATR", k => _ => new IntradayMomentumStrategy(TradeMind.MarketHistory.Application.Quality.BrokerServerClock.NewYorkPlusSeven, Quarter(first, k), Quarter(hold, k), stop * k))],
            "smt-divergence" =>
                [.. from lookback in new[] { 20, 40 }
                    from window in new[] { 2, 4 }
                    from target in new[] { 1.5m, 2m, 3m }
                    select V($"lookback={lookback}, window={window}, target={target}R", k => _ => new SmtDivergenceStrategy(Need(data.ReferenceBars, "the bars of the correlated market (--reference)"), false, I(lookback, k), I(window, k), target * k))],
            "session-momentum" =>
                [.. from first in new[] { 30, 60 }
                    from hold in new[] { 30, 60 }
                    from stop in new[] { 1m, 2m }
                    select V($"first={first} min, hold={hold} min, stop={stop}xATR", k => _ => new SessionMomentumStrategy(TradeMind.MarketHistory.Application.Quality.BrokerServerClock.NewYorkPlusSeven, Quarter(first, k), Quarter(hold, k), stop * k))],
            _ =>
                [.. from only in new[] { (string?)null, "US CPI" }
                    from follow in new[] { true, false }
                    from hold in new long?[] { 3600, null }
                    select V($"{only ?? "all"}, {(follow ? "follow" : "fade")}, {(hold is null ? "stop/target" : "exit 60 min")}", k => _ => new MacroReactionStrategy(Need(data.MacroEvents, "the macro calendar (--events)"), follow, 1m * k, 2m * k, only, hold is { } h ? Quarter((int)(h / 60), k) * 60L : null))],
        };
    }

    /// <summary>The parameter grid explored on the in-sample part of the data (spec 010).</summary>
    public static IReadOnlyList<StrategyVariant> Variants(string name) => name switch
    {
        "donchian" =>
            [.. from lookback in new[] { 10, 20, 40 }
                from target in new[] { 1.5m, 2m, 3m }
                select V($"lookback={lookback}, target={target}R", k => _ => new DonchianBreakoutStrategy(I(lookback, k), 14, 1.5m * k, target * k))],
        "opening-range" =>
            [.. from start in new[] { 10, 16 }
                from range in new[] { 2, 4 }
                from target in new[] { 1.5m, 2m, 3m }
                select V($"start={start}h, range={range} bars, target={target}R", k => _ => new OpeningRangeBreakoutStrategy(start, I(range, k), target * k))],
        "ema-pullback" =>
            [.. from stop in new[] { 0.75m, 1m, 1.5m }
                from target in new[] { 1.5m, 2m, 3m }
                select V($"stop={stop}xATR, target={target}R", k => _ => new EmaPullbackStrategy(I(20, k), I(50, k), 14, stop * k, target * k))],
        "squeeze-breakout" =>
            [.. from share in new[] { 0.1m, 0.2m, 0.3m }
                from target in new[] { 1.5m, 2m, 3m }
                select V($"squeeze={share:0.0}, target={target}R", k => _ => new BollingerSqueezeBreakoutStrategy(I(20, k), 2m * k, I(100, k), Math.Min(0.9m, share * k), target * k))],
        "rsi2-pullback" =>
            [.. from threshold in new[] { 5m, 10m }
                from stop in new[] { 1m, 1.5m }
                from target in new[] { 1m, 1.5m, 2m }
                select V($"rsi={threshold}, stop={stop}xATR, target={target}R", k => _ => new RsiPullbackStrategy(I(200, k), threshold * k, 14, stop * k, target * k))],
        "time-of-day" =>
            [.. from hour in new[] { 3, 10, 16 }
                from lookback in new[] { 4, 16 }
                from target in new[] { 1m, 2m }
                select V($"entry={hour:00}h, lookback={lookback} bars, target={target}R", k => _ => new TimeOfDayMomentumStrategy(hour, I(lookback, k), 14, 1m * k, target * k))],
        "ict-liquidity" =>
            [.. from displacement in new[] { 1m, 1.5m }
                from expiry in new[] { 8, 16 }
                from target in new decimal?[] { null, 2m }
                select V($"injection>={displacement}xATR, expiry={expiry} bars, target={(target is { } r ? $"{r}R" : "opposite liquidity")}", k => _ => new IctLiquiditySweepStrategy(displacement * k, I(expiry, k), target is { } t ? t * k : null))],
        "rsi2-calm" =>
            [.. from ratio in new[] { 0.8m, 1m }
                from threshold in new[] { 5m, 10m }
                from target in new[] { 1m, 1.5m }
                select V($"ratio<{ratio}, rsi={threshold}, target={target}R", k => _ => new CalmRsiPullbackStrategy(ratio * k, threshold * k, 1.5m * k, target * k))],
        _ => throw new ArgumentException($"No parameter grid for '{name}'.", nameof(name))
    };
}
