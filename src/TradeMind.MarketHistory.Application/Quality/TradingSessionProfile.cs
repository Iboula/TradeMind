namespace TradeMind.MarketHistory.Application.Quality;

/// <summary>
/// When an instrument trades, used to tell normal closures from missing data. Times are New York
/// wall-clock times, which stay fixed through daylight saving changes for CME-style sessions.
/// </summary>
public sealed record TradingSessionProfile(string Name, bool TradesAroundTheClock, TimeOnly DailyCloseNewYork, TimeOnly DailyOpenNewYork)
{
    /// <summary>Gold and silver CFDs: CME hours, daily break 17:00 to 18:00 New York, closed Friday 17:00 to Sunday 18:00.</summary>
    public static TradingSessionProfile CmeMetals { get; } = new("cme-metals", false, new TimeOnly(17, 0), new TimeOnly(18, 0));

    /// <summary>Crypto CFDs: no scheduled closure.</summary>
    public static TradingSessionProfile AroundTheClock { get; } = new("around-the-clock", true, default, default);

    private static readonly Dictionary<string, TradingSessionProfile> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["XAUUSD"] = CmeMetals,
        ["XAGUSD"] = CmeMetals,
        ["BTCUSD"] = AroundTheClock,
        ["ETHUSD"] = AroundTheClock
    };

    public static TradingSessionProfile? ForInstrument(string instrument) =>
        Known.TryGetValue(instrument, out var profile) ? profile : null;
}
