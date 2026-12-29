namespace TradeMind.MarketHistory.Application.Quality;

/// <summary>
/// Converts MT5 broker server time (a wall-clock time encoded as a UTC epoch) to real UTC.
/// Most MT5 brokers, VT Markets included, run their server at New York time plus 7 hours, so that
/// the server day starts at the 17:00 New York close: UTC+2 in winter and UTC+3 during US summer time.
/// </summary>
public sealed class BrokerServerClock
{
    private readonly TimeZoneInfo zone;
    private readonly TimeSpan shift;

    public BrokerServerClock(string name, TimeZoneInfo zone, TimeSpan shift)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(zone);
        Name = name;
        this.zone = zone;
        this.shift = shift;
    }

    public string Name { get; }

    public static BrokerServerClock NewYorkPlusSeven { get; } = new("new-york+7", FindNewYork(), TimeSpan.FromHours(7));

    public static BrokerServerClock Fixed(TimeSpan offset) =>
        new($"fixed{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}", TimeZoneInfo.Utc, offset);

    public static BrokerServerClock FromName(string name) => name switch
    {
        "new-york+7" => NewYorkPlusSeven,
        _ => throw new ArgumentException($"Unknown server clock '{name}'.", nameof(name))
    };

    /// <summary>Offset between server time and UTC at the given server time.</summary>
    public TimeSpan OffsetAt(long serverEpochSeconds)
    {
        var local = DateTime.SpecifyKind(DateTime.UnixEpoch.AddSeconds(serverEpochSeconds), DateTimeKind.Unspecified) - shift;
        TimeSpan zoneOffset;
        if (zone.IsAmbiguousTime(local))
        {
            // During the repeated hour, take the later (standard time) offset.
            zoneOffset = zone.GetAmbiguousTimeOffsets(local).Min();
        }
        else if (zone.IsInvalidTime(local))
        {
            // Inside the skipped hour, keep the offset in force just before it.
            zoneOffset = zone.GetUtcOffset(local.AddHours(-1));
        }
        else
        {
            zoneOffset = zone.GetUtcOffset(local);
        }

        return zoneOffset + shift;
    }

    public DateTimeOffset ToUtc(long serverEpochSeconds) =>
        DateTimeOffset.FromUnixTimeSeconds(serverEpochSeconds).Subtract(OffsetAt(serverEpochSeconds));

    /// <summary>Server time (epoch seconds) of a real UTC instant.</summary>
    public long FromUtc(DateTimeOffset utc) => utc.ToUnixTimeSeconds() + (long)(zone.GetUtcOffset(utc) + shift).TotalSeconds;

    private static TimeZoneInfo FindNewYork()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        }
    }
}
