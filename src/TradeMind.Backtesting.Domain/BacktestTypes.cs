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
/// <param name="MaxHoldingSeconds">Optional time exit: the position closes at the open of the first M1 bar at or after entry + this many seconds.</param>
public sealed record StrategySignal(TradeSide Side, long StopPoints, long TargetPoints, string Reason, long? MaxHoldingSeconds = null)
{
    /// <summary>Optional fixed bid-chart stop in points. For a short it is translated to an ask trigger using the entry spread.</summary>
    public long? AbsoluteStopPrice { get; init; }

    /// <summary>Optional fixed bid-chart target in points, following the same convention as the stop.</summary>
    public long? AbsoluteTargetPrice { get; init; }

    /// <summary>Optional exact prospective entry time in broker seconds (no late fill).</summary>
    public long? RequiredEntryTime { get; init; }

    /// <summary>Optional bid-chart entry limit: upper bound for long, lower bound for short.</summary>
    public decimal? EntryPriceLimit { get; init; }

    public void Validate()
    {
        if (EntryPriceLimit is <= 0) throw new ArgumentOutOfRangeException(nameof(EntryPriceLimit));
        if (AbsoluteStopPrice is <= 0) throw new ArgumentOutOfRangeException(nameof(AbsoluteStopPrice));
        if (AbsoluteTargetPrice is <= 0) throw new ArgumentOutOfRangeException(nameof(AbsoluteTargetPrice));
        if (MaxHoldingSeconds is <= 0) throw new ArgumentOutOfRangeException(nameof(MaxHoldingSeconds), "The holding time must be positive.");
        if (StopPoints <= 0) throw new ArgumentOutOfRangeException(nameof(StopPoints), "The stop distance must be positive.");
        if (TargetPoints <= 0) throw new ArgumentOutOfRangeException(nameof(TargetPoints), "The target distance must be positive.");
        ArgumentException.ThrowIfNullOrWhiteSpace(Reason);
    }
}

public enum ExitReason
{
    Stop,
    Target,
    EndOfData,
    Time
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
    int SignalsSkippedAfterGap)
{
    /// <summary>Drawdown including open P/L at observed bar closes, not intrabar extremes.</summary>
    public decimal MarkToMarketDrawdown { get; init; }
    public decimal MarkToMarketDrawdownPercent { get; init; }
    /// <summary>Observed nonterminal decision buckets discarded for missing base bars.</summary>
    public int IncompleteDecisionBars { get; init; }
}

/// <summary>A valid chart-level opportunity before position sizing, conditional on the original run being flat.</summary>
public sealed record BacktestOpportunity(long DecisionTime, long ExecutionTime, TradeSide Side, long StopPoints, long TargetPoints, long? MaxHoldingSeconds);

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
    IReadOnlyList<string> Assumptions)
{
    public IReadOnlyList<BacktestOpportunity> Opportunities { get; init; } = [];
}

public sealed record ConfidenceInterval(decimal Mean, decimal Lower95, decimal Upper95, decimal ProbabilityMeanAtOrBelowZero);

public sealed record RandomBenchmark(int Runs, decimal Probability, decimal MedianNetProfit, decimal MedianAverageR, decimal PValueNetProfit, decimal PValueAverageR);

/// <summary>Descriptive conditional replay, not a calibrated p-value or a substitute for the holdout protocol.</summary>
public sealed record MatchedDirectionReport(
    int Opportunities, int Runs, int RunsWithTrades, decimal MedianTrades,
    decimal MedianNetProfit, decimal? MedianAverageR, decimal? FractionAsGoodOrBetterR,
    int InvertedTrades, decimal InvertedNetProfit, decimal? InvertedAverageR);

public sealed record BlockBootstrapReport(int BlockDays, int ActiveBlocks, ConfidenceInterval Interval);

public sealed record VariantResult(string Label, BacktestStatistics InSample);

public enum ValidationVerdict
{
    /// <summary>Out of sample, the strategy is profitable after costs, its expectancy is positive with 95% confidence, and it beats random entries.</summary>
    Edge,

    /// <summary>Enough out-of-sample trades, but at least one condition fails.</summary>
    NoEdge,

    /// <summary>Too few out-of-sample trades to decide.</summary>
    Inconclusive
}

public static class CapitalReplayMode
{
    public const string Continuous = "continuous";
    public const string IndependentMonthly = "independent-monthly";
    public const string IndependentWalkForward = "independent-walk-forward";
    public const string Unspecified = "unspecified-legacy";
}

public sealed record ValidationReport(
    string Strategy,
    string Instrument,
    DateTimeOffset InSampleFromUtc,
    DateTimeOffset OutOfSampleFromUtc,
    DateTimeOffset ToUtc,
    IReadOnlyList<VariantResult> Variants,
    string SelectedVariant,
    BacktestStatistics OutOfSample,
    ConfidenceInterval OutOfSampleExpectancyR,
    RandomBenchmark Benchmark,
    int MinimumTrades,
    ValidationVerdict Verdict,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<WalkForwardFold>? Folds = null,
    int Trials = 1,
    decimal Significance = 0.05m)
{
    public string CapitalMode { get; init; } = CapitalReplayMode.Unspecified;
    public BlockBootstrapReport? TemporalBootstrap { get; init; }
    public MatchedDirectionReport? MatchedDirection { get; init; }
}

public sealed record WalkForwardFold(string TestPeriod, DateTimeOffset TrainFromUtc, DateTimeOffset TestFromUtc, DateTimeOffset TestToUtc, string SelectedVariant, decimal TrainAverageR, int TestTrades, decimal TestNetProfit, decimal TestAverageR);

/// <summary>One use of the reserved final period. Every use counts as a trial and tightens the threshold of the next.</summary>
public sealed record HoldoutEntry(
    DateTimeOffset RunAtUtc,
    string Instrument,
    string Strategy,
    string Variant,
    DateTimeOffset HoldoutFromUtc,
    int Trial,
    decimal Significance,
    ValidationVerdict Verdict,
    int Trades,
    decimal AverageR,
    decimal NetProfit,
    decimal PValueAverageR);

public sealed record RobustnessCase(string Name, BacktestStatistics Statistics, bool Passed);

/// <summary>Stress tests of one frozen variant (spec 013). It passes only if every case stays profitable.</summary>
public sealed record RobustnessReport(string Strategy, string Variant, string Instrument, DateTimeOffset FromUtc, DateTimeOffset ToUtc, IReadOnlyList<RobustnessCase> Cases, bool Passed)
{
    public string CapitalMode { get; init; } = CapitalReplayMode.Unspecified;
}
