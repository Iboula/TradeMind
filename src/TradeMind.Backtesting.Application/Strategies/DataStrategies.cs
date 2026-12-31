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

/// <summary>Diagnostic forecast replay: compare the predicted expiry price to the current known bid.</summary>
public sealed class KronosForecastStrategy(KronosForecastSeries forecasts, decimal thresholdAtr = 0.5m, decimal stopAtr = 1m, decimal targetR = 10m) : IBarStrategy
{
    public string Name => $"kronos(move>{thresholdAtr}xATR, stop={stopAtr}xATR, target={targetR}R, exit at forecast expiry)";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < 20 || context.DecisionTimeframeSeconds != 900 || context.Point <= 0) return null;
        var now = DataStrategy.CloseTime(history[^1], context);
        var forecast = forecasts.At(now);
        if (forecast is not { } value || value.ExpiresAt <= now) return null;
        var atr = Indicators.AverageTrueRange(history, 14);
        if (atr is not > 0) return null;
        var targetPoints = value.PredictedClose / context.Point;
        var expectedPoints = targetPoints - history[^1].Close;
        var threshold = thresholdAtr * atr.Value;
        if (expectedPoints == 0 || Math.Abs(expectedPoints) < threshold) return null;
        var side = expectedPoints > 0 ? TradeSide.Long : TradeSide.Short;
        var signal = DataStrategy.Signal(history, side, stopAtr, targetR, "Kronos diagnostic forecast to fixed expiry", value.ExpiresAt - now);
        return signal is null ? null : signal with
        {
            RequiredEntryTime = now,
            EntryPriceLimit = side == TradeSide.Long ? targetPoints - threshold : targetPoints + threshold
        };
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
    private int referenceTimeframe;

    public string Name => $"smt-divergence(lookback={lookback}, window={window}, target={targetR}R{(inverse ? ", inverse correlation" : "")})";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        if (context.PositionOpen || history.Count < lookback + window + 15) return null;
        if (reference is null || referenceTimeframe != context.DecisionTimeframeSeconds)
        {
            reference = Aggregate(referenceMinuteBars, context.DecisionTimeframeSeconds);
            referenceTimeframe = context.DecisionTimeframeSeconds;
        }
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
            return stop > 0 ? new StrategySignal(TradeSide.Short, stop, (long)Math.Ceiling(stop * targetR), "bearish SMT: high swept without the reference, then rejected")
            {
                AbsoluteStopPrice = sweepHigh + buffer,
                AbsoluteTargetPrice = current.Close - (long)Math.Ceiling(stop * targetR)
            } : null;
        }

        if (sweepLow < priorLow && !refMadeLow && current.Close > priorLow && current.Close > previous.High)
        {
            var stop = current.Close - sweepLow + buffer;
            return stop > 0 ? new StrategySignal(TradeSide.Long, stop, (long)Math.Ceiling(stop * targetR), "bullish SMT: low swept without the reference, then rejected")
            {
                AbsoluteStopPrice = sweepLow - buffer,
                AbsoluteTargetPrice = current.Close + (long)Math.Ceiling(stop * targetR)
            } : null;
        }

        return null;
    }

    private static Dictionary<long, (long High, long Low)> Aggregate(IReadOnlyList<HistoricalBar> bars, int seconds)
    {
        if (seconds < 60 || seconds % 60 != 0)
            throw new ArgumentOutOfRangeException(nameof(seconds), "SMT requires a whole-minute decision timeframe.");

        var result = new Dictionary<long, (long High, long Low)>();
        // A single M1 observation is not a complete M15 candle. Missing or duplicate minutes
        // could otherwise hide a reference sweep and manufacture a divergence.
        long? bucket = null;
        long previous = long.MinValue, high = long.MinValue, low = long.MaxValue;
        var count = 0;
        var valid = true;
        void Finish()
        {
            if (bucket is { } start && valid && count == seconds / 60)
                result.Add(start, (high, low));
        }

        foreach (var bar in bars)
        {
            if (bar.Time < previous)
                throw new ArgumentException("SMT reference minutes must be chronological.", nameof(bars));
            var start = bar.Time - (bar.Time % seconds);
            if (bucket != start)
            {
                Finish();
                bucket = start;
                count = 0;
                valid = true;
                high = long.MinValue;
                low = long.MaxValue;
            }

            if (bar.Time % 60 != 0 || bar.Time == previous) valid = false;
            count++;
            high = Math.Max(high, bar.High);
            low = Math.Min(low, bar.Low);
            previous = bar.Time;
        }

        Finish();
        return result;
    }
}

/// <summary>
/// ICT liquidity setup as described by Ibrahima (spec 018), with fixed rules:
/// 1. trend: close below (above) the average close of the last <c>trendHours</c> hours (the higher timeframe) for a sell (buy);
/// 2. liquidity sweep: the first move of the day above the previous server day's high or the Asian range high
///    (20:00 to 00:00 New York = 03:00 to 07:00 server), or below the matching low;
/// 3. "bank injection": within <c>expiryBars</c>, a strong bar against the sweep (body at least
///    <c>displacementAtr</c> x ATR) closes beyond the structure of the 6 bars before the sweep;
/// 4. entry when price comes back into the 61.8 % to 78.6 % Fibonacci zone of the leg, which must overlap the
///    order block (last opposite bar before the injection), within <c>expiryBars</c>;
/// 5. stop behind the sweep extreme plus 0.1 ATR; target at the opposite liquidity (previous day's or Asian
///    opposite extreme, at least 1R) or at a fixed R.
/// Server days start at 17:00 New York (server = New York + 7 h). Only completed bars are read.
/// </summary>
public sealed class IctLiquiditySweepStrategy(decimal displacementAtr = 1m, int expiryBars = 16, decimal? fixedTargetR = null, int trendHours = 50) : IBarStrategy
{
    private const long Day = 86400;
    private const int StructureBars = 6;
    private readonly Side sell = new(true), buy = new(false);

    public string Name => $"ict-liquidity(injection>={displacementAtr}xATR, expiry {expiryBars} bars, target={(fixedTargetR is { } r ? $"{r}R" : "opposite liquidity")})";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        var trendBars = trendHours * 3600 / context.DecisionTimeframeSeconds;
        if (history.Count < Math.Max(trendBars, 120))
            return null;
        if (context.PositionOpen)
        {
            sell.Reset();
            buy.Reset();
            return null;
        }

        var atr = Indicators.AverageTrueRange(history, 14);
        if (atr is not > 0) return null;
        decimal sum = 0;
        for (var index = history.Count - trendBars; index < history.Count; index++) sum += history[index].Close;
        var average = sum / trendBars;
        var levels = Levels(history, context.DecisionTimeframeSeconds);
        return sell.Step(history, levels, average, atr.Value, displacementAtr, expiryBars, fixedTargetR)
            ?? buy.Step(history, levels, average, atr.Value, displacementAtr, expiryBars, fixedTargetR);
    }

    private sealed record DayLevels(long Today, long? PreviousHigh, long? PreviousLow, long? AsianHigh, long? AsianLow, long TodayHighBefore, long TodayLowBefore, long AfterAsiaHighBefore, long AfterAsiaLowBefore);

    /// <summary>Levels known at the close of the last bar; today's extremes exclude the last bar.</summary>
    private static DayLevels Levels(IReadOnlyList<HistoricalBar> history, int step)
    {
        var last = history[^1];
        var today = last.Time / Day;
        long? previousHigh = null, previousLow = null, asianHigh = null, asianLow = null;
        long todayHigh = long.MinValue, todayLow = long.MaxValue, afterAsiaHigh = long.MinValue, afterAsiaLow = long.MaxValue;
        var asianComplete = last.Time % Day >= 7 * 3600;
        for (var index = history.Count - 1; index >= 0; index--)
        {
            var bar = history[index];
            var day = bar.Time / Day;
            if (day < today - 1) break;
            if (day == today - 1)
            {
                previousHigh = Math.Max(previousHigh ?? long.MinValue, bar.High);
                previousLow = Math.Min(previousLow ?? long.MaxValue, bar.Low);
                continue;
            }

            if (index != history.Count - 1)
            {
                todayHigh = Math.Max(todayHigh, bar.High);
                todayLow = Math.Min(todayLow, bar.Low);
                if (bar.Time % Day >= 7 * 3600)
                {
                    afterAsiaHigh = Math.Max(afterAsiaHigh, bar.High);
                    afterAsiaLow = Math.Min(afterAsiaLow, bar.Low);
                }
            }

            var secondOfDay = bar.Time % Day;
            if (asianComplete && secondOfDay >= 3 * 3600 && secondOfDay + step <= 7 * 3600)
            {
                asianHigh = Math.Max(asianHigh ?? long.MinValue, bar.High);
                asianLow = Math.Min(asianLow ?? long.MaxValue, bar.Low);
            }
        }

        return new DayLevels(today, previousHigh, previousLow, asianHigh, asianLow, todayHigh, todayLow, afterAsiaHigh, afterAsiaLow);
    }

    /// <summary>One direction. Prices are mirrored for buys (x -> -x, high <-> low), so the logic is written once for sells.</summary>
    private sealed class Side(bool selling)
    {
        private int stage; // 0 waiting for a sweep, 1 swept, 2 injected (waiting for the retracement)
        private long day, extreme, structure, legEnd, zoneLow, zoneHigh, target;
        private int barsInStage;

        public void Reset() => stage = 0;

        private long H(HistoricalBar bar) => selling ? bar.High : -bar.Low;
        private long L(HistoricalBar bar) => selling ? bar.Low : -bar.High;
        private long O(HistoricalBar bar) => selling ? bar.Open : -bar.Open;
        private long C(HistoricalBar bar) => selling ? bar.Close : -bar.Close;

        public StrategySignal? Step(IReadOnlyList<HistoricalBar> history, DayLevels levels, decimal average, decimal atr, decimal displacementAtr, int expiryBars, decimal? fixedTargetR)
        {
            var bar = history[^1];
            if (stage != 0 && levels.Today != day) stage = 0;
            var trend = selling ? bar.Close < average : bar.Close > average;
            // Liquidity above (for a sell) and its opposite target, in mirrored prices.
            // "Already swept" compares with today's earlier bars; for the Asian range, only the bars after it.
            static long Mirror(long low) => low == long.MaxValue ? long.MinValue : -low;
            (long Level, long? Opposite, long Before)[] pools = selling
                ? [(levels.PreviousHigh ?? long.MaxValue, levels.PreviousLow, levels.TodayHighBefore), (levels.AsianHigh ?? long.MaxValue, levels.AsianLow, levels.AfterAsiaHighBefore)]
                : [(levels.PreviousLow is { } pl ? -pl : long.MaxValue, levels.PreviousHigh is { } ph ? -ph : null, Mirror(levels.TodayLowBefore)),
                   (levels.AsianLow is { } al ? -al : long.MaxValue, levels.AsianHigh is { } ah ? -ah : null, Mirror(levels.AfterAsiaLowBefore))];

            switch (stage)
            {
                case 0:
                    if (!trend || history.Count < StructureBars + 2) return null;
                    foreach (var (level, opposite, before) in pools)
                    {
                        if (level == long.MaxValue || opposite is null || H(bar) <= level || before > level) continue;
                        stage = 1;
                        day = levels.Today;
                        extreme = H(bar);
                        target = opposite.Value; // already mirrored
                        structure = long.MaxValue;
                        for (var index = history.Count - 1 - StructureBars; index < history.Count - 1; index++) structure = Math.Min(structure, L(history[index]));
                        barsInStage = 0;
                        return null;
                    }

                    return null;
                case 1:
                    extreme = Math.Max(extreme, H(bar));
                    if (++barsInStage > expiryBars) { stage = 0; return null; }
                    if (C(bar) < structure && O(bar) - C(bar) >= displacementAtr * atr)
                    {
                        legEnd = L(bar);
                        var range = extreme - legEnd;
                        if (range <= 0) { stage = 0; return null; }
                        zoneLow = legEnd + (long)Math.Round(range * 0.618m);
                        zoneHigh = legEnd + (long)Math.Round(range * 0.786m);
                        // Order block: the last bar that moved with the sweep (up for a sell) before the injection.
                        HistoricalBar? block = null;
                        for (var index = history.Count - 2; index >= Math.Max(0, history.Count - 2 - expiryBars); index--)
                            if (C(history[index]) > O(history[index])) { block = history[index]; break; }
                        if (block is null || H(block.Value) < zoneLow || L(block.Value) > zoneHigh || C(bar) <= target) { stage = 0; return null; }
                        // Require a real touch of the intersection, not just any price above 61.8%.
                        zoneLow = Math.Max(zoneLow, L(block.Value));
                        zoneHigh = Math.Min(zoneHigh, H(block.Value));
                        stage = 2;
                        barsInStage = 0;
                    }

                    return null;
                default:
                    if (++barsInStage > expiryBars || H(bar) > extreme) { stage = 0; return null; }
                    if (H(bar) < zoneLow || L(bar) > zoneHigh || C(bar) >= extreme) return null;
                    stage = 0;
                    var buffer = (long)Math.Ceiling(atr * 0.1m);
                    var stop = extreme - C(bar) + buffer;
                    var reward = fixedTargetR is { } r ? (long)Math.Ceiling(stop * r) : C(bar) - target;
                    if (stop <= 0 || reward < stop) return null;
                    return new StrategySignal(selling ? TradeSide.Short : TradeSide.Long, stop, reward,
                        selling ? "liquidity taken above, bank injection down, retracement into the order block" : "liquidity taken below, bank injection up, retracement into the order block")
                    {
                        AbsoluteStopPrice = selling ? extreme + buffer : -extreme - buffer,
                        AbsoluteTargetPrice = selling ? C(bar) - reward : -C(bar) + reward
                    };
            }
        }
    }
}
