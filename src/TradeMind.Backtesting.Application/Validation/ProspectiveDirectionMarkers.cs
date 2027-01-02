using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>Direction marker for draft research accounting, not an order.</summary>
public sealed record ProspectiveDirectionMarker(long EntryTimestamp, int Side);

public sealed record ProspectiveMarketMarkers(
    string Instrument, string Strategy, int HorizonMinutes, int SpreadFloorPoints,
    IReadOnlyList<ProspectiveDirectionMarker> Markers, int Signals, int SkippedAfterGap);

public sealed record ProspectiveMarkerDraft(IReadOnlyList<ProspectiveMarketMarkers> Markets)
{
    public string Protocol => "prospective-causal-marker-draft-v1";
    public bool ResearchOnly => true;
    public bool CoverageVerified => false;
    public bool IndependentCausalityVerified => false;
    public bool RegistrationVerified => false;
    public bool FixedEndVerified => false;
    public bool EvaluationAuthorized => false;
    public bool ExecutionAuthorized => false;
}

/// <summary>
/// Pure draft of spec 035's cold-start, completed-bar signal adapter. No file reader,
/// market connector, scoring, permissions or CLI. Synthetic fixtures only until the
/// fixed experiment has an independent anchor and verified end-only runner.
/// </summary>
public static class ProspectiveDirectionMarkers
{
    private const int Minute = 60;
    private const int DecisionSeconds = 900;
    private const int MaxRows = 26 * 7 * 1440;
    private static readonly long Start = new DateTimeOffset(2027, 1, 11, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    private static readonly long End = new DateTimeOffset(2027, 7, 12, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    public static ProspectiveMarkerDraft Extract(
        IReadOnlyList<HistoricalBar> gold, decimal goldPoint,
        IReadOnlyList<HistoricalBar> btc, decimal btcPoint)
    {
        // Validate both inputs before any marker generation.
        Validate(gold, goldPoint);
        Validate(btc, btcPoint);
        return new ProspectiveMarkerDraft(Array.AsReadOnly(new[]
        {
            Run(gold, goldPoint, "XAUUSD", "time-of-day", 60, 33,
                new TimeOfDayMomentumStrategy(3, 4, 14, 1m, 1m)),
            Run(btc, btcPoint, "BTCUSD", "rsi2-pullback", 240, 1894,
                new RsiPullbackStrategy(200, 5m, 14, 1m, 1m))
        }));
    }

    private static void Validate(IReadOnlyList<HistoricalBar> bars, decimal point)
    {
        ArgumentNullException.ThrowIfNull(bars);
        if (point <= 0 || bars.Count > MaxRows) throw new ArgumentException("Invalid point or M1 row bound.");
        var previous = Start - Minute;
        foreach (var bar in bars)
        {
            if (bar.Time < Start || bar.Time >= End || bar.Time % Minute != 0 || bar.Time <= previous
                || bar.Validate() is not null || bar.Spread <= 0 || bar.High >= 1_000_000_000_000_000_000L
                || bar.TickVolume > long.MaxValue / 15 || bar.RealVolume > long.MaxValue / 15)
                throw new ArgumentException("Invalid prospective M1 observation.");
            previous = bar.Time;
        }
    }

    private static ProspectiveMarketMarkers Run(IReadOnlyList<HistoricalBar> bars, decimal point,
        string instrument, string strategy, int horizon, int floor, IBarStrategy implementation)
    {
        var markers = new List<ProspectiveDirectionMarker>();
        var aggregator = new DecisionBarAggregator(DecisionSeconds, Minute);
        var context = new StrategyContext(point, DecisionSeconds, PositionOpen: false);
        var signals = 0;
        var skipped = 0;
        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            if (!aggregator.Add(bar)) continue;
            var completed = aggregator.Completed;
            // Stateful indicators must see every complete bar, including a bar
            // whose next-open candidate is stale because of a gap.
            var signal = implementation.OnBarClose(completed, context);
            if (signal is null) continue;
            signal.Validate();
            signals++;
            // The two frozen implementations contain no additional entry
            // constraints. If that contract changes, require a new review.
            if (signal.RequiredEntryTime is not null || signal.EntryPriceLimit is not null
                || signal.AbsoluteStopPrice is not null || signal.AbsoluteTargetPrice is not null
                || signal.MaxHoldingSeconds is not null)
                throw new InvalidOperationException("Unexpected change to frozen strategy contract.");
            if (bar.Time != completed[^1].Time + DecisionSeconds
                || i == 0 || bar.Time - bars[i - 1].Time != Minute)
            {
                skipped++;
                continue;
            }
            var side = signal.Side switch
            {
                TradeSide.Long => 1,
                TradeSide.Short => -1,
                _ => throw new InvalidOperationException("Unexpected direction.")
            };
            markers.Add(new ProspectiveDirectionMarker(bar.Time, side));
        }
        return new ProspectiveMarketMarkers(instrument, strategy, horizon, floor,
            markers.AsReadOnly(), signals, skipped);
    }
}
