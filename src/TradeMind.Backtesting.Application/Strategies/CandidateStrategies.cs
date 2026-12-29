using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Strategies;

/// <summary>
/// Opening-range breakout: records the high and low of the first <c>rangeBars</c> decision bars after a
/// session start (server time), then trades the first close outside that range, with the stop at the other
/// side of the range. Tight ranges keep the stop small, which matters with a 300 EUR account.
/// </summary>
public sealed class OpeningRangeBreakoutStrategy(int sessionStartServerHour, int rangeBars = 2, decimal targetR = 2m, int maximumTradesPerSession = 1) : IBarStrategy
{
    private long sessionDay = long.MinValue;
    private long rangeHigh;
    private long rangeLow;
    private int barsInRange;
    private int tradesToday;

    public string Name => $"opening-range(start={sessionStartServerHour:00}h server, range={rangeBars} bars, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        var bar = history[^1];
        var day = bar.Time / 86400;
        var secondsIntoDay = bar.Time % 86400;
        var sessionStart = sessionStartServerHour * 3600L;
        if (secondsIntoDay < sessionStart) return null;
        if (day != sessionDay)
        {
            // The range only starts on the session's first bar; a later first bar (data gap) skips the day.
            if (secondsIntoDay != sessionStart) return null;
            sessionDay = day;
            rangeHigh = bar.High;
            rangeLow = bar.Low;
            barsInRange = 1;
            tradesToday = 0;
            return null;
        }

        if (barsInRange < rangeBars)
        {
            rangeHigh = Math.Max(rangeHigh, bar.High);
            rangeLow = Math.Min(rangeLow, bar.Low);
            barsInRange++;
            return null;
        }

        if (context.PositionOpen || tradesToday >= maximumTradesPerSession) return null;
        var width = rangeHigh - rangeLow;
        if (width <= 0) return null;
        // Distances from the next open are approximated from this close.
        if (bar.Close > rangeHigh)
        {
            tradesToday++;
            var stop = Math.Max(1, bar.Close - rangeLow);
            return new StrategySignal(TradeSide.Long, stop, (long)Math.Ceiling(stop * targetR), "close above the opening range");
        }

        if (bar.Close < rangeLow)
        {
            tradesToday++;
            var stop = Math.Max(1, rangeHigh - bar.Close);
            return new StrategySignal(TradeSide.Short, stop, (long)Math.Ceiling(stop * targetR), "close below the opening range");
        }

        return null;
    }
}

/// <summary>
/// Trend pullback: trades in the direction of a slow EMA when price pulls back to a fast EMA and closes
/// back beyond it. Stop at a multiple of the ATR, target at a multiple of the stop.
/// </summary>
public sealed class EmaPullbackStrategy(int fastPeriod = 20, int slowPeriod = 50, int atrPeriod = 14, decimal stopAtr = 1m, decimal targetR = 2m) : IBarStrategy
{
    private decimal? fast;
    private decimal? slow;
    private int seen;

    public string Name => $"ema-pullback(fast={fastPeriod}, slow={slowPeriod}, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        var bar = history[^1];
        var previousFast = fast;
        fast = Next(fast, bar.Close, fastPeriod);
        slow = Next(slow, bar.Close, slowPeriod);
        seen++;
        if (seen < slowPeriod * 2 || context.PositionOpen || previousFast is null || history.Count < 2) return null;
        var atr = Indicators.AverageTrueRange(history, atrPeriod);
        if (atr is not > 0) return null;
        var stop = (long)Math.Ceiling(atr.Value * stopAtr);
        var target = (long)Math.Ceiling(stop * targetR);
        var previous = history[^2];
        if (fast > slow && previous.Low <= previousFast && bar.Close > fast && bar.Close > bar.Open)
            return new StrategySignal(TradeSide.Long, stop, target, "pullback to the fast EMA in an uptrend");
        if (fast < slow && previous.High >= previousFast && bar.Close < fast && bar.Close < bar.Open)
            return new StrategySignal(TradeSide.Short, stop, target, "pullback to the fast EMA in a downtrend");
        return null;
    }

    private static decimal Next(decimal? current, long close, int period) =>
        current is { } value ? value + ((2m / (period + 1)) * (close - value)) : close;
}
