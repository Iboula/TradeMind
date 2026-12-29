namespace TradeMind.MarketHistory.Domain;

public enum DataQualityVerdict
{
    /// <summary>No finding needs a decision; the data can feed a backtest.</summary>
    Pass,

    /// <summary>Findings that the operator must look at before the data feeds a backtest.</summary>
    Review,

    /// <summary>The data cannot be trusted (for example, the server clock does not match its rule).</summary>
    Fail
}

public enum GapKind
{
    /// <summary>A few missing minutes inside a session (no trade in that minute).</summary>
    Short,

    /// <summary>The instrument's daily break.</summary>
    DailyBreak,

    /// <summary>From the Friday close to the Monday open.</summary>
    Weekend,

    /// <summary>A longer closure, such as a holiday or an early close; to be confirmed.</summary>
    Closure,

    /// <summary>Missing data that no session rule explains.</summary>
    Unexpected
}

public sealed record DataGap(GapKind Kind, long LastBarBefore, long FirstBarAfter, DateTimeOffset LastBarBeforeUtc, DateTimeOffset FirstBarAfterUtc)
{
    public int MissingBars(int stepSeconds) => (int)((FirstBarAfter - LastBarBefore) / stepSeconds) - 1;
}

public enum PriceAnomalyKind
{
    /// <summary>A large move that reverses at once, typical of a bad price.</summary>
    Spike,

    /// <summary>A large move that holds, typical of news; informational.</summary>
    LargeMove,

    /// <summary>Several bars in a row with no price change.</summary>
    StalePrices,

    /// <summary>A spread far above its usual level.</summary>
    SpreadSpike
}

public sealed record PriceAnomaly(PriceAnomalyKind Kind, long Time, DateTimeOffset TimeUtc, decimal Value, string Detail);

public sealed record SpreadStatistics(int Median, int Percentile95, int Percentile99, int Maximum);

public sealed record DataQualityFinding(string Code, string Message);

public sealed record DataQualityReport(
    string Instrument,
    string Timeframe,
    int Bars,
    DateTimeOffset FirstBarUtc,
    DateTimeOffset LastBarUtc,
    string ServerClock,
    decimal ClockAgreement,
    int MissingBarsInSession,
    IReadOnlyList<DataGap> Gaps,
    IReadOnlyList<PriceAnomaly> Anomalies,
    SpreadStatistics Spread,
    decimal ReturnSigma,
    IReadOnlyList<DataQualityFinding> Findings,
    DataQualityVerdict Verdict);
