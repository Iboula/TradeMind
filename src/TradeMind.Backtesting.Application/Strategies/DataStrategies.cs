using TradeMind.Backtesting.Application.ExternalData;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Strategies;

/// <summary>Shared helpers for strategies that read external data at the close of a decision bar.</summary>
internal static class DataStrategy
{
    public static long CloseTime(HistoricalBar bar, StrategyContext context) => bar.Time + context.DecisionTimeframeSeconds;

    public static (decimal Mean, decimal Deviation) MeanAndDeviation(IReadOnlyList<decimal> values)
    {
        if (values.Count < 2) return (0, 0);
        var mean = values.Average();
        var variance = values.Sum(value => (value - mean) * (value - mean)) / (values.Count - 1);
        return (mean, (decimal)Math.Sqrt((double)variance));
    }

    public static StrategySignal? Signal(IReadOnlyList<HistoricalBar> history, TradeSide side, decimal stopAtr, decimal targetR, string reason, long? maxHoldingSeconds = null)
    {
        var atr = Indicators.AverageTrueRange(history, 14);
        if (atr is not > 0) return null;
        var stop = (long)Math.Ceiling(atr.Value * stopAtr);
        return new StrategySignal(side, stop, (long)Math.Ceiling(stop * targetR), reason, maxHoldingSeconds);
    }
}

/// <summary>
/// Crowded funding: when the latest settled perpetual funding rate is far above (below) its recent average,
/// longs (shorts) are paying a lot to hold, and the trade goes against them. At most one signal per settlement.
/// </summary>
public sealed class FundingContrarianStrategy(TimedSeries funding, int lookbackSettlements = 90, decimal zThreshold = 2m, decimal stopAtr = 1.5m, decimal targetR = 2m) : IBarStrategy
{
    private int lastIndex = -1;

    public string Name => $"funding-contrarian(z>{zThreshold} over {lookbackSettlements} settlements, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        var now = DataStrategy.CloseTime(history[^1], context);
        var index = funding.IndexAsOf(now);
        if (index < 0 || index == lastIndex) return null;
        lastIndex = index;
        if (context.PositionOpen || history.Count < 15) return null;
        var values = funding.LastValues(now, lookbackSettlements + 1);
        if (values.Count <= lookbackSettlements) return null;
        var (mean, deviation) = DataStrategy.MeanAndDeviation(values.Take(lookbackSettlements).ToArray());
        if (deviation <= 0) return null;
        var z = (values[^1] - mean) / deviation;
        if (z >= zThreshold) return DataStrategy.Signal(history, TradeSide.Short, stopAtr, targetR, $"funding z-score {z:0.0}: longs crowded");
        if (z <= -zThreshold) return DataStrategy.Signal(history, TradeSide.Long, stopAtr, targetR, $"funding z-score {z:0.0}: shorts crowded");
        return null;
    }
}

/// <summary>
/// Liquidation flush: open interest falls sharply within an hour while price moves hard, a sign of forced
/// closing rather than new conviction; the trade fades the move.
/// </summary>
public sealed class OpenInterestFlushStrategy(TimedSeries openInterest, decimal oiDropShare = 0.01m, decimal moveAtr = 1.5m, decimal stopAtr = 1.5m, decimal targetR = 1.5m) : IBarStrategy
{
    public string Name => $"oi-flush(oi drop>{oiDropShare:P0} in 1h, move>{moveAtr}xATR, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < 20) return null;
        var now = DataStrategy.CloseTime(history[^1], context);
        var current = openInterest.AsOf(now);
        var hourAgo = openInterest.AsOf(now - 3600);
        // Stale or missing data: skip rather than guess.
        if (current is null || hourAgo is null || now - current.Value.AvailableAt > 1800 || hourAgo.Value.Value <= 0) return null;
        var change = (current.Value.Value - hourAgo.Value.Value) / hourAgo.Value.Value;
        if (change > -oiDropShare) return null;
        var atr = Indicators.AverageTrueRange(history, 14);
        if (atr is not > 0) return null;
        var barsPerHour = Math.Max(1, 3600 / context.DecisionTimeframeSeconds);
        if (history.Count <= barsPerHour) return null;
        var move = history[^1].Close - history[^(barsPerHour + 1)].Close;
        if (move <= -moveAtr * atr.Value) return DataStrategy.Signal(history, TradeSide.Long, stopAtr, targetR, $"long liquidation flush: OI {change:P1}");
        if (move >= moveAtr * atr.Value) return DataStrategy.Signal(history, TradeSide.Short, stopAtr, targetR, $"short squeeze: OI {change:P1}");
        return null;
    }
}

/// <summary>
/// Retail crowding: when the share of accounts positioned long (Binance long/short account ratio) jumps far
/// above (below) its weekly average, the trade goes against the crowd. Triggers when the z-score crosses the threshold.
/// </summary>
public sealed class RetailCrowdingStrategy(TimedSeries ratio, int lookbackPoints = 2016, decimal zThreshold = 2m, decimal stopAtr = 1.5m, decimal targetR = 2m) : IBarStrategy
{
    private decimal previousZ;

    public string Name => $"retail-crowding(z>{zThreshold} over {lookbackPoints} points, stop={stopAtr}xATR, target={targetR}R)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        var now = DataStrategy.CloseTime(history[^1], context);
        var latest = ratio.AsOf(now);
        if (latest is null || now - latest.Value.AvailableAt > 1800) return null;
        var values = ratio.LastValues(now, lookbackPoints + 1);
        if (values.Count <= lookbackPoints / 2) return null;
        var (mean, deviation) = DataStrategy.MeanAndDeviation(values.Take(values.Count - 1).ToArray());
        if (deviation <= 0) return null;
        var z = (values[^1] - mean) / deviation;
        var crossedUp = previousZ < zThreshold && z >= zThreshold;
        var crossedDown = previousZ > -zThreshold && z <= -zThreshold;
        previousZ = z;
        if (context.PositionOpen || history.Count < 15) return null;
        if (crossedUp) return DataStrategy.Signal(history, TradeSide.Short, stopAtr, targetR, $"retail long crowding z {z:0.0}");
        if (crossedDown) return DataStrategy.Signal(history, TradeSide.Long, stopAtr, targetR, $"retail short crowding z {z:0.0}");
        return null;
    }
}

/// <summary>
/// Scheduled US macro releases (CPI, jobs report, FOMC statement): after the first decision bar following
/// the release, follows (or fades) the direction of that bar's reaction, optionally closing after a set time.
/// </summary>
public sealed class MacroReactionStrategy(IReadOnlyList<MacroEvent> events, bool follow = true, decimal stopAtr = 1m, decimal targetR = 2m, string? onlyEvent = null, long? maxHoldingSeconds = null) : IBarStrategy
{
    private readonly long[] times = events.Where(item => onlyEvent is null || item.Name == onlyEvent).Select(item => item.ServerTime).ToArray();

    public string Name => $"macro-reaction({onlyEvent ?? "all releases"}, {(follow ? "follow" : "fade")}, stop={stopAtr}xATR, target={targetR}R{(maxHoldingSeconds is { } hold ? $", exit after {hold / 60} min" : "")})";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < 16) return null;
        var bar = history[^1];
        // This bar opens at or just after the release and has closed: its body is the first reaction.
        var close = bar.Time + context.DecisionTimeframeSeconds;
        var index = Array.BinarySearch(times, bar.Time);
        if (index < 0) index = ~index;
        if (index >= times.Length || times[index] >= close || bar.Close == bar.Open) return null;
        var up = bar.Close > bar.Open;
        var side = up == follow ? TradeSide.Long : TradeSide.Short;
        return DataStrategy.Signal(history, side, stopAtr, targetR, $"{(follow ? "follow" : "fade")} the {(up ? "up" : "down")} reaction to a macro release", maxHoldingSeconds);
    }
}

/// <summary>
/// Intraday time-series momentum (hypothesis from the literature on Bitcoin): the return of the first part of
/// the UTC day predicts the return of its last part. Enters <c>holdMinutes</c> before 24:00 UTC in the direction
/// of the first <c>firstMinutes</c>, and closes at the end of the day.
/// </summary>
public sealed class IntradayMomentumStrategy(TradeMind.MarketHistory.Application.Quality.BrokerServerClock clock, int firstMinutes = 30, int holdMinutes = 30, decimal stopAtr = 2m) : IBarStrategy
{
    public string Name => $"intraday-momentum(first {firstMinutes} min of the UTC day, last {holdMinutes} min, stop={stopAtr}xATR)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < 20) return null;
        var bar = history[^1];
        var closeServer = bar.Time + context.DecisionTimeframeSeconds;
        var closeUtc = clock.ToUtc(closeServer);
        if (closeUtc.TimeOfDay != TimeSpan.FromHours(24) - TimeSpan.FromMinutes(holdMinutes)) return null;
        var dayStartServer = clock.FromUtc(new DateTimeOffset(closeUtc.UtcDateTime.Date, TimeSpan.Zero));
        HistoricalBar? first = null, endOfFirst = null;
        for (var index = history.Count - 1; index >= 0; index--)
        {
            var candidate = history[index];
            if (candidate.Time < dayStartServer) break;
            if (candidate.Time == dayStartServer) first = candidate;
            if (candidate.Time + context.DecisionTimeframeSeconds == dayStartServer + (firstMinutes * 60L)) endOfFirst = candidate;
        }

        if (first is null || endOfFirst is null) return null;
        var move = endOfFirst.Value.Close - first.Value.Open;
        if (move == 0) return null;
        // Wide stop and far target: the time exit at the end of the day is the normal exit.
        return DataStrategy.Signal(history, move > 0 ? TradeSide.Long : TradeSide.Short, stopAtr, 10m, "first part of the UTC day predicts its end", holdMinutes * 60L);
    }
}

/// <summary>
/// Market intraday momentum on US stock indices (Gao, Han, Li and Zhou, 2018): the return of the first part of
/// the New York cash session (from 09:30) predicts its last part. Enters <c>holdMinutes</c> before 16:00 New York
/// in the direction of the first <c>firstMinutes</c>, and closes at 16:00 at the latest.
/// </summary>
public sealed class SessionMomentumStrategy(TradeMind.MarketHistory.Application.Quality.BrokerServerClock clock, int firstMinutes = 30, int holdMinutes = 30, decimal stopAtr = 2m) : IBarStrategy
{
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly TimeSpan SessionOpen = new(9, 30, 0);
    private static readonly TimeSpan SessionClose = new(16, 0, 0);

    public string Name => $"session-momentum(first {firstMinutes} min after 09:30 New York, last {holdMinutes} min before 16:00, stop={stopAtr}xATR)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < 20) return null;
        var closeServer = history[^1].Time + context.DecisionTimeframeSeconds;
        var closeNewYork = TimeZoneInfo.ConvertTime(clock.ToUtc(closeServer), NewYork);
        if (closeNewYork.TimeOfDay != SessionClose - TimeSpan.FromMinutes(holdMinutes)) return null;
        if (closeNewYork.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return null;
        // Server times of 09:30 and of the end of the first part, on the same New York day.
        var day = closeNewYork.Date;
        long ServerAt(TimeSpan time) => clock.FromUtc(new DateTimeOffset(day + time, NewYork.GetUtcOffset(day + time)).ToUniversalTime());
        var openServer = ServerAt(SessionOpen);
        var endOfFirstServer = ServerAt(SessionOpen + TimeSpan.FromMinutes(firstMinutes));
        HistoricalBar? first = null, endOfFirst = null;
        for (var index = history.Count - 1; index >= 0; index--)
        {
            var candidate = history[index];
            if (candidate.Time < openServer) break;
            if (candidate.Time == openServer) first = candidate;
            if (candidate.Time + context.DecisionTimeframeSeconds == endOfFirstServer) endOfFirst = candidate;
        }

        if (first is null || endOfFirst is null) return null;
        var move = endOfFirst.Value.Close - first.Value.Open;
        if (move == 0) return null;
        return DataStrategy.Signal(history, move > 0 ? TradeSide.Long : TradeSide.Short, stopAtr, 10m, "first part of the New York session predicts its end", holdMinutes * 60L);
    }
}

/// <summary>
/// Kronos foundation-model forecast (spec 014): at the hour, if the predicted one-hour move is larger than
/// <c>thresholdAtr</c> times the ATR, trades in its direction; closes after one hour or at the stop/target.
/// </summary>
public sealed class KronosForecastStrategy(TimedSeries forecasts, decimal thresholdAtr = 0.5m, decimal stopAtr = 1m, decimal targetR = 10m, long holdSeconds = 3600) : IBarStrategy
{
    public string Name => $"kronos(move>{thresholdAtr}xATR, stop={stopAtr}xATR, target={targetR}R, exit {holdSeconds / 60} min)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < 20) return null;
        var now = DataStrategy.CloseTime(history[^1], context);
        var forecast = forecasts.AsOf(now);
        // Only a forecast made exactly at this bar's close.
        if (forecast is null || forecast.Value.AvailableAt != now) return null;
        var atr = Indicators.AverageTrueRange(history, 14);
        if (atr is not > 0) return null;
        var expectedPoints = forecast.Value.Value * history[^1].Close;
        if (Math.Abs(expectedPoints) < thresholdAtr * atr.Value) return null;
        return DataStrategy.Signal(history, expectedPoints > 0 ? TradeSide.Long : TradeSide.Short, stopAtr, targetR, $"Kronos predicts {forecast.Value.Value:P2} in one hour", holdSeconds);
    }
}

/// <summary>
/// SMT divergence (ICT), simple version (spec 017). Two correlated markets: the traded one takes out the
/// extreme of the previous <c>lookback</c> decision bars within the last <c>window</c> bars, the reference market
/// does not. When the traded market then closes back inside that range and below (above) the previous bar's low
/// (high), the sweep has failed: trade against it, stop behind the sweep extreme, target in R.
/// Only completed bars of both markets are read; the reference bars are aggregated to the same decision bars
/// and a decision bar without reference data gives no signal.
/// </summary>
public sealed class SmtDivergenceStrategy(IReadOnlyList<HistoricalBar> referenceMinuteBars, bool inverse = false, int lookback = 20, int window = 3, decimal targetR = 2m, decimal bufferAtr = 0.1m) : IBarStrategy
{
    private Dictionary<long, (long High, long Low)>? reference;

    public string Name => $"smt-divergence(lookback={lookback}, window={window}, target={targetR}R{(inverse ? ", inverse correlation" : "")})";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < lookback + window + 15) return null;
        reference ??= Aggregate(referenceMinuteBars, context.DecisionTimeframeSeconds);
        var count = history.Count;
        var current = history[^1];

        // Prior range: the lookback bars before the window. The window ends with the current bar.
        long priorHigh = long.MinValue, priorLow = long.MaxValue, refPriorHigh = long.MinValue, refPriorLow = long.MaxValue;
        for (var index = count - window - lookback; index < count - window; index++)
        {
            if (!reference.TryGetValue(history[index].Time, out var r)) return null;
            priorHigh = Math.Max(priorHigh, history[index].High);
            priorLow = Math.Min(priorLow, history[index].Low);
            refPriorHigh = Math.Max(refPriorHigh, r.High);
            refPriorLow = Math.Min(refPriorLow, r.Low);
        }

        long sweepHigh = long.MinValue, sweepLow = long.MaxValue, refHigh = long.MinValue, refLow = long.MaxValue;
        for (var index = count - window; index < count; index++)
        {
            if (!reference.TryGetValue(history[index].Time, out var r)) return null;
            sweepHigh = Math.Max(sweepHigh, history[index].High);
            sweepLow = Math.Min(sweepLow, history[index].Low);
            refHigh = Math.Max(refHigh, r.High);
            refLow = Math.Min(refLow, r.Low);
        }

        // With an inverse correlation, a new high of the traded market pairs with a new low of the reference.
        var refMadeHigh = inverse ? refLow < refPriorLow : refHigh > refPriorHigh;
        var refMadeLow = inverse ? refHigh > refPriorHigh : refLow < refPriorLow;
        var atr = Indicators.AverageTrueRange(history, 14);
        if (atr is not > 0) return null;
        var buffer = (long)Math.Ceiling(atr.Value * bufferAtr);
        var previous = history[^2];

        if (sweepHigh > priorHigh && !refMadeHigh && current.Close < priorHigh && current.Close < previous.Low)
        {
            var stop = sweepHigh - current.Close + buffer;
            return stop > 0 ? new StrategySignal(TradeSide.Short, stop, (long)Math.Ceiling(stop * targetR), "bearish SMT: high swept without the reference, then rejected") : null;
        }

        if (sweepLow < priorLow && !refMadeLow && current.Close > priorLow && current.Close > previous.High)
        {
            var stop = current.Close - sweepLow + buffer;
            return stop > 0 ? new StrategySignal(TradeSide.Long, stop, (long)Math.Ceiling(stop * targetR), "bullish SMT: low swept without the reference, then rejected") : null;
        }

        return null;
    }

    private static Dictionary<long, (long High, long Low)> Aggregate(IReadOnlyList<HistoricalBar> bars, int seconds)
    {
        var result = new Dictionary<long, (long High, long Low)>();
        foreach (var bar in bars)
        {
            var start = bar.Time - (bar.Time % seconds);
            result[start] = result.TryGetValue(start, out var range) ? (Math.Max(range.High, bar.High), Math.Min(range.Low, bar.Low)) : (bar.High, bar.Low);
        }

        return result;
    }
}
