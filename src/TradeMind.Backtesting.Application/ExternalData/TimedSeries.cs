using System.Globalization;
using TradeMind.MarketHistory.Application.Quality;

namespace TradeMind.Backtesting.Application.ExternalData;

/// <summary>A value that becomes known at <see cref="AvailableAt"/> (broker server time, seconds).</summary>
public readonly record struct TimedValue(long AvailableAt, decimal Value);

/// <summary>
/// A series of external values indexed by the time they become known, not the time they describe.
/// Strategies may only ask for what was known at a decision time, which is how future data is kept out
/// (the bar lookahead check cannot see external data).
/// </summary>
public sealed class TimedSeries
{
    private readonly TimedValue[] points;

    public TimedSeries(IEnumerable<TimedValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        points = values.OrderBy(point => point.AvailableAt).ToArray();
    }

    public int Count => points.Length;

    /// <summary>Index of the last point known at <paramref name="serverTime"/>, or -1.</summary>
    public int IndexAsOf(long serverTime)
    {
        int low = 0, high = points.Length - 1, found = -1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (points[middle].AvailableAt <= serverTime) { found = middle; low = middle + 1; }
            else high = middle - 1;
        }

        return found;
    }

    public TimedValue? AsOf(long serverTime)
    {
        var index = IndexAsOf(serverTime);
        return index < 0 ? null : points[index];
    }

    /// <summary>Up to <paramref name="count"/> values known at <paramref name="serverTime"/>, oldest first.</summary>
    public IReadOnlyList<decimal> LastValues(long serverTime, int count)
    {
        var index = IndexAsOf(serverTime);
        if (index < 0) return [];
        var start = Math.Max(0, index - count + 1);
        return points[start..(index + 1)].Select(point => point.Value).ToArray();
    }
}

/// <summary>Diagnostic replay forecast; prices are in quote units, times in broker-server seconds.</summary>
public readonly record struct KronosForecast(long Origin, long AvailableAt, long ExpiresAt, decimal PredictedClose);

/// <summary>Only the exact preregistered availability instant may be used; never carry a stale forecast forward.</summary>
public sealed class KronosForecastSeries
{
    private readonly Dictionary<long, KronosForecast> forecasts = new();

    public KronosForecastSeries(IEnumerable<KronosForecast> values)
    {
        int? delay = null;
        foreach (var value in values)
        {
            var seconds = value.AvailableAt - value.Origin;
            if (seconds is not (900 or 1800 or 2700) || value.ExpiresAt - value.Origin != 3600
                || value.PredictedClose <= 0 || (delay is not null && delay != seconds)
                || !forecasts.TryAdd(value.AvailableAt, value))
                throw new ArgumentException("Invalid, duplicate or mixed-delay Kronos forecast.");
            delay = (int)seconds;
        }
        if (forecasts.Count == 0) throw new ArgumentException("No Kronos forecasts.");
    }

    public KronosForecast? At(long serverTime) => forecasts.TryGetValue(serverTime, out var value) ? value : null;
}

/// <summary>A scheduled macro release at a server time.</summary>
public sealed record MacroEvent(long ServerTime, string Name);

/// <summary>External data for research strategies (spec 012). Any member may be missing.</summary>
public sealed record ExternalMarketData(
    TimedSeries? FundingRate,
    TimedSeries? OpenInterest,
    TimedSeries? RetailLongShortRatio,
    IReadOnlyList<MacroEvent>? MacroEvents,
    KronosForecastSeries? Kronos = null,
    IReadOnlyList<TradeMind.MarketHistory.Domain.HistoricalBar>? ReferenceBars = null)
{
    public static ExternalMarketData None { get; } = new(null, null, null, null);
}

/// <summary>Readers for the Binance Vision CSV files and the macro calendar; times are converted to server time.</summary>
public static class ExternalDataReaders
{
    /// <summary>Metrics are snapshots; they are used 10 minutes after their timestamp to allow for publication delay.</summary>
    public const int MetricsDelaySeconds = 600;

    /// <summary>fundingRate CSV: calc_time (ms UTC), funding_interval_hours, last_funding_rate. Known at settlement.</summary>
    public static IEnumerable<TimedValue> FundingRates(IEnumerable<string> lines, BrokerServerClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        foreach (var line in DataLines(lines))
        {
            var parts = line.Split(',');
            var utc = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(parts[0], CultureInfo.InvariantCulture));
            yield return new TimedValue(ServerSeconds(utc, clock), decimal.Parse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture));
        }
    }

    /// <summary>metrics CSV: create_time (UTC), symbol, sum_open_interest, ..., count_long_short_ratio (column 6).</summary>
    public static IEnumerable<(TimedValue OpenInterest, TimedValue RetailRatio)> Metrics(IEnumerable<string> lines, BrokerServerClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        foreach (var line in DataLines(lines))
        {
            var parts = line.Split(',');
            var utc = new DateTimeOffset(DateTime.ParseExact(parts[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), TimeSpan.Zero);
            var available = ServerSeconds(utc, clock) + MetricsDelaySeconds;
            if (!decimal.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var openInterest)) continue;
            decimal.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio);
            yield return (new TimedValue(available, openInterest), new TimedValue(available, ratio));
        }
    }

    public const string KronosHeader = "origin_utc,available_utc,expires_utc,last_close,predicted_close_1h";

    /// <summary>Version 2 diagnostic replay only. Legacy instantaneous forecasts are refused.</summary>
    public static IEnumerable<KronosForecast> KronosForecasts(IEnumerable<string> lines, BrokerServerClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        using var rows = lines.GetEnumerator();
        if (!rows.MoveNext() || rows.Current.Trim() != KronosHeader)
            throw new ArgumentException("Expected Kronos v2 origin/availability/expiry CSV.");
        DateTimeOffset Parse(string value) => DateTimeOffset.ParseExact(value, "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        long Server(DateTimeOffset utc)
        {
            var time = clock.FromUtc(utc);
            if (clock.ToUtc(time) != utc) throw new ArgumentException("Ambiguous Kronos server time.");
            return time;
        }
        DateTimeOffset? previous = null;
        while (rows.MoveNext())
        {
            var parts = rows.Current.Split(',');
            if (parts.Length != 5) throw new ArgumentException("Invalid Kronos v2 row.");
            var origin = Parse(parts[0]);
            var available = Parse(parts[1]);
            var expiry = Parse(parts[2]);
            var delay = (available - origin).TotalMinutes;
            var last = decimal.Parse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture);
            var predicted = decimal.Parse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture);
            if (origin.Minute != 0 || origin.Second != 0 || (previous is { } prior && origin <= prior)
                || delay is not (15 or 30 or 45) || expiry != origin.AddHours(1) || last <= 0 || predicted <= 0)
                throw new ArgumentException("Invalid Kronos forecast chronology or price.");
            var start = Server(origin);
            var ready = Server(available);
            var end = Server(expiry);
            if (end - start != 3600 || ready - start != delay * 60)
                throw new ArgumentException("Kronos horizon crosses a server clock transition.");
            previous = origin;
            yield return new KronosForecast(start, ready, end, predicted);
        }
    }

    /// <summary>Macro calendar CSV: release_utc (ISO 8601), event, scheduled_local.</summary>
    public static IReadOnlyList<MacroEvent> MacroEvents(IEnumerable<string> lines, BrokerServerClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return DataLines(lines)
            .Select(line => line.Split(','))
            .Select(parts => new MacroEvent(ServerSeconds(DateTimeOffset.Parse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal), clock), parts[1]))
            .OrderBy(item => item.ServerTime)
            .ToArray();
    }

    private static long ServerSeconds(DateTimeOffset utc, BrokerServerClock clock) => clock.FromUtc(utc);

    private static IEnumerable<string> DataLines(IEnumerable<string> lines) =>
        lines.Where(line => !string.IsNullOrWhiteSpace(line) && char.IsDigit(line.TrimStart()[0]));
}
