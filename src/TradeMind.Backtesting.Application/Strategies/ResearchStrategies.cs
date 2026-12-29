using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Strategies;

/// <summary>
/// Volatility squeeze breakout: when the Bollinger band width has been among the narrowest of the recent
/// bars, a close outside the band is traded in its direction. Stop at the middle band (the moving average),
/// target at a multiple of the stop. Calm periods give small stops, which suits a small account.
/// </summary>
public sealed class BollingerSqueezeBreakoutStrategy(int period = 20, decimal width = 2m, int squeezeLookback = 100, decimal squeezeShare = 0.2m, decimal targetR = 2m) : IBarStrategy
{
    private readonly Queue<decimal> widths = new();

    public string Name => $"squeeze-breakout(period={period}, bands={width}sd, squeeze=lowest {squeezeShare:P0} of {squeezeLookback}, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (history.Count < period) return null;
        decimal sum = 0;
        for (var index = history.Count - period; index < history.Count; index++) sum += history[index].Close;
        var mean = sum / period;
        decimal squares = 0;
        for (var index = history.Count - period; index < history.Count; index++)
        {
            var difference = history[index].Close - mean;
            squares += difference * difference;
        }

        var deviation = (decimal)Math.Sqrt((double)(squares / period));
        var bandWidth = 2 * width * deviation;
        // Squeeze is judged on the widths before this bar, so the breakout bar itself does not hide it.
        var squeezed = widths.Count == squeezeLookback && widths.Count(item => item < widths.Last()) <= (int)(squeezeLookback * squeezeShare);
        widths.Enqueue(bandWidth);
        if (widths.Count > squeezeLookback) widths.Dequeue();
        if (!squeezed || context.PositionOpen || deviation <= 0) return null;

        var close = history[^1].Close;
        var upper = mean + (width * deviation);
        var lower = mean - (width * deviation);
        if (close > upper)
        {
            var stop = (long)Math.Ceiling(close - mean);
            return new StrategySignal(TradeSide.Long, stop, (long)Math.Ceiling(stop * targetR), "close above the upper band after a squeeze");
        }

        if (close < lower)
        {
            var stop = (long)Math.Ceiling(mean - close);
            return new StrategySignal(TradeSide.Short, stop, (long)Math.Ceiling(stop * targetR), "close below the lower band after a squeeze");
        }

        return null;
    }
}

/// <summary>
/// Short-term pullback in a trend: with price above (below) a slow moving average, buys (sells) when a
/// 2-period RSI is very low (high), betting on a quick rebound. Stop at a multiple of the ATR.
/// </summary>
public sealed class RsiPullbackStrategy(int trendPeriod = 200, decimal threshold = 10m, int atrPeriod = 14, decimal stopAtr = 1m, decimal targetR = 1m) : IBarStrategy
{
    private decimal? averageGain;
    private decimal? averageLoss;

    public string Name => $"rsi2-pullback(trend={trendPeriod}, rsi<{threshold}/>{100 - threshold}, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (history.Count < 2) return null;
        var change = history[^1].Close - history[^2].Close;
        const decimal period = 2m;
        averageGain = averageGain is { } gain ? ((gain * (period - 1)) + Math.Max(change, 0)) / period : Math.Max(change, 0);
        averageLoss = averageLoss is { } loss ? ((loss * (period - 1)) + Math.Max(-change, 0)) / period : Math.Max(-change, 0);
        if (history.Count < trendPeriod || context.PositionOpen) return null;
        var rsi = averageLoss == 0 ? 100m : 100m - (100m / (1 + (averageGain!.Value / averageLoss!.Value)));

        decimal sum = 0;
        for (var index = history.Count - trendPeriod; index < history.Count; index++) sum += history[index].Close;
        var trend = sum / trendPeriod;
        var atr = Indicators.AverageTrueRange(history, atrPeriod);
        if (atr is not > 0) return null;
        var stop = (long)Math.Ceiling(atr.Value * stopAtr);
        var target = (long)Math.Ceiling(stop * targetR);
        var close = history[^1].Close;
        if (close > trend && rsi < threshold) return new StrategySignal(TradeSide.Long, stop, target, "oversold pullback in an uptrend");
        if (close < trend && rsi > 100 - threshold) return new StrategySignal(TradeSide.Short, stop, target, "overbought pullback in a downtrend");
        return null;
    }
}
