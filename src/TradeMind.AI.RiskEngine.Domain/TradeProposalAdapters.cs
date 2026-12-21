using TradeMind.AI.TradingDecisions.Domain;

namespace TradeMind.AI.RiskEngine.Domain;

/// <summary>Translates an AI trading decision into the neutral proposal. This is the only place the Risk Engine reads AI decision fields.</summary>
public static class TradeProposalAdapters
{
    public static TradeProposal FromDecision(TradingDecisionResult decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return new TradeProposal(
            decision.DecisionId.Value,
            TradeProposalSource.AiDecision,
            decision.MarketContextId.Value,
            decision.Instrument,
            decision.Timeframe,
            decision.Type switch
            {
                TradingDecisionType.LongSetup => TradeProposalDirection.Long,
                TradingDecisionType.ShortSetup => TradeProposalDirection.Short,
                _ => TradeProposalDirection.None
            },
            decision.Status switch
            {
                TradingDecisionStatus.Succeeded => TradeProposalStatus.Ready,
                TradingDecisionStatus.PartiallySucceeded => TradeProposalStatus.PartiallyReady,
                TradingDecisionStatus.InsufficientData => TradeProposalStatus.InsufficientData,
                _ => TradeProposalStatus.NotEligible
            },
            decision.Entry?.Price,
            decision.Stop?.Price,
            decision.Targets.Select(target => new TradeProposalTarget(target.Price, target.Ordinal, target.Timeframe)).ToArray(),
            decision.Entry?.Timeframe,
            decision.Stop?.Timeframe,
            decision.Type == TradingDecisionType.InsufficientData);
    }
}
