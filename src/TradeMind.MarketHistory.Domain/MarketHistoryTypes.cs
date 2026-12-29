namespace TradeMind.MarketHistory.Domain;

/// <summary>Timeframes accepted for historical bars, with their length in seconds.</summary>
public static class HistoricalTimeframes
{
    public static readonly IReadOnlyDictionary<string, int> Seconds = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["M1"] = 60,
        ["M5"] = 300
    };
}

/// <summary>
/// One OHLC bar. Prices are integer points (price / point) and <see cref="Time"/> is the broker
/// server time in epoch seconds, exactly as exported by the MT5 data service (spec 007).
/// </summary>
public readonly record struct HistoricalBar(long Time, long Open, long High, long Low, long Close, long TickVolume, int Spread, long RealVolume)
{
    /// <summary>Returns why the bar is inconsistent, or null when it is valid.</summary>
    public string? Validate()
    {
        if (Low <= 0) return "low must be positive";
        if (High < Low) return "high is below low";
        if (Open < Low || Open > High) return "open is outside [low, high]";
        if (Close < Low || Close > High) return "close is outside [low, high]";
        if (Spread < 0) return "spread is negative";
        if (TickVolume < 0 || RealVolume < 0) return "volume is negative";
        return null;
    }
}

/// <summary>Metadata of one exported dataset, read from its manifest.</summary>
public sealed record MarketDatasetManifest(
    int SchemaVersion,
    string Dataset,
    string Instrument,
    string BrokerSymbol,
    string? Timeframe,
    DateTimeOffset RequestedFrom,
    DateTimeOffset RequestedTo,
    int Rows,
    IReadOnlyList<string> Columns,
    string File,
    string Sha256,
    decimal Point,
    string PriceUnit,
    string TimeBasis,
    string SourceServer,
    string SourceAccount);

/// <summary>A verified bar dataset: its manifest and its bars in time order.</summary>
public sealed record HistoricalBarDataset(MarketDatasetManifest Manifest, IReadOnlyList<HistoricalBar> Bars);

/// <summary>Real contract specification read from the account (FR-04).</summary>
public sealed record ContractSpecification(
    string Instrument,
    string BrokerSymbol,
    int Digits,
    decimal Point,
    decimal TickSize,
    decimal TickValue,
    decimal ContractSize,
    decimal VolumeMin,
    decimal VolumeStep,
    decimal VolumeMax,
    int StopsLevelPoints,
    int FreezeLevelPoints,
    IReadOnlyList<string> FillingModes,
    string ProfitCurrency,
    string MarginCurrency,
    string AccountCurrency,
    int CurrentSpreadPoints,
    bool SpreadIsFloating,
    decimal SwapLong,
    decimal SwapShort);

public enum MarketDatasetImportStatus
{
    Imported,
    AlreadyImported,
    Conflict
}

public sealed record MarketDatasetImportResult(
    MarketDatasetImportStatus Status,
    string Sha256,
    int RowsInFile,
    int BarsInserted,
    int BarsAlreadyPresent,
    int ConflictingBars);

/// <summary>A dataset or specification file that cannot be trusted; nothing is imported.</summary>
public sealed class MarketDatasetException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
