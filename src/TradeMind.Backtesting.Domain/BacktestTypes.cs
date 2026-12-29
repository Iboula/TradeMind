namespace TradeMind.Backtesting.Domain;

public enum TradeSide
{
    Long,
    Short
}

/// <summary>
/// What a strategy asks for at the close of a bar. Distances are in points from the chart (bid) price at
/// entry, so the loss at the stop is the stop distance plus the spread, exactly as the risk engine sizes it.
/// </summary>
public sealed record StrategySignal(TradeSide Side, long StopPoints, long TargetPoints, string Reason)
{
    public void Validate()
    {
        if (StopPoints <= 0) throw new ArgumentOutOfRangeException(nameof(StopPoints), "The stop distance must be positive.");
        if (TargetPoints <= 0) throw new ArgumentOutOfRangeException(nameof(TargetPoints), "The target distance must be positive.");
        ArgumentException.ThrowIfNullOrWhiteSpace(Reason);
    }
}

public enum ExitReason
{
    Stop,
    Target,
    EndOfData
}

/// <summary>A closed simulated trade. Prices are in points; money is in the account currency.</summary>
public sealed record BacktestTrade(
    int Number,
    TradeSide Side,
    decimal Quantity,
    long SignalTime,
    long EntryTime,
    DateTimeOffset EntryTimeUtc,
    long EntryPrice,
    long StopPrice,
    long TargetPrice,
    long ExitTime,
    DateTimeOffset ExitTimeUtc,
    long ExitPrice,
    ExitReason ExitReason,
    decimal RiskAtEntry,
    decimal GrossProfit,
    decimal SpreadCost,
    decimal Commission,
    decimal Swap,
    decimal NetProfit,
    decimal RMultiple,
    decimal EquityAfter,
    string Reason);

/// <summary>A signal that the risk engine or the discipline rules did not let through.</summary>
public sealed record RejectedSignal(long Time, DateTimeOffset TimeUtc, TradeSide Side, string Code, string Message);

public sealed record EquityPoint(long Time, DateTimeOffset TimeUtc, decimal Equity);

public sealed record BacktestStatistics(
    int Trades,
    int Wins,
    int Losses,
    decimal WinRate,
    decimal NetProfit,
    decimal GrossProfit,
    decimal GrossLoss,
    decimal? ProfitFactor,
    decimal ExpectancyPerTrade,
    decimal AverageR,
    decimal AverageWin,
    decimal AverageLoss,
    decimal MaximumDrawdown,
    decimal MaximumDrawdownPercent,
    int MaximumConsecutiveLosses,
    decimal TotalSpreadCost,
    decimal TotalCommission,
    decimal TotalSwap,
    decimal StartingCapital,
    decimal FinalEquity,
    decimal ReturnPercent,
    int Signals,
    int RejectedSignals,
    int SignalsSkippedAfterGap);

public sealed record BacktestResult(
    string Strategy,
    string Instrument,
    string Currency,
    string DecisionTimeframe,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    IReadOnlyList<BacktestTrade> Trades,
    IReadOnlyList<RejectedSignal> Rejections,
    IReadOnlyList<EquityPoint> Equity,
    BacktestStatistics Statistics,
    IReadOnlyList<string> Assumptions);
