using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

public enum ReplayDirection
{
    Original,
    Random,
    Inverted
}

/// <summary>
/// Replays the original run's valid opportunities at the same decision times with the resolved chart
/// distances and holding limit. Direction is assigned before replay, independently of replay positions.
/// A position still open can skip a scheduled opportunity; risk can reject one. This is conditional
/// on the original path and is a diagnostic rather than an exchangeable permutation test.
/// </summary>
public sealed class MatchedDirectionStrategy : IBarStrategy
{
    private readonly Dictionary<long, StrategySignal> signals;

    public MatchedDirectionStrategy(IReadOnlyList<BacktestOpportunity> opportunities, ReplayDirection direction, int seed)
    {
        ArgumentNullException.ThrowIfNull(opportunities);
        var random = new Random(seed);
        signals = opportunities.OrderBy(item => item.DecisionTime).ToDictionary(item => item.DecisionTime, item =>
        {
            var side = direction switch
            {
                ReplayDirection.Original => item.Side,
                ReplayDirection.Inverted => item.Side == TradeSide.Long ? TradeSide.Short : TradeSide.Long,
                ReplayDirection.Random => random.Next(2) == 0 ? TradeSide.Long : TradeSide.Short,
                _ => throw new ArgumentOutOfRangeException(nameof(direction))
            };
            return new StrategySignal(side, item.StopPoints, item.TargetPoints, "matched-direction replay", item.MaxHoldingSeconds);
        });
    }

    public string Name => "matched-direction";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context) =>
        !context.PositionOpen && history.Count > 0 && signals.TryGetValue(history[^1].Time, out var signal) ? signal : null;
}
