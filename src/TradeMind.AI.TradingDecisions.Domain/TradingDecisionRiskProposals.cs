using TradeMind.AI.RiskEngine.Domain;

namespace TradeMind.AI.TradingDecisions.Domain;

/// <summary>
/// Turns an AI trading decision into the neutral proposal sized by the Risk Engine (spec 003, ADR-0025).
/// The dependency points from the AI module to the Risk Engine, never the other way.
/// </summary>
public static class TradingDecisionRiskProposals
{
    public static TradeProposal ToTradeProposal(this TradingDecisionResult decision)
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
            decision.Type == TradingDecisionType.InsufficientData,
            decision.SchemaVersion == TradingDecisionResult.CurrentSchemaVersion);
    }

    /// <summary>Builds the risk request for a decision. A <paramref name="expectedDecisionId"/> that differs from the decision is rejected by the engine as a mismatch.</summary>
    public static RiskAssessmentRequest ToRiskAssessmentRequest(
        this TradingDecisionResult decision,
        RiskAssessmentId assessmentId,
        RiskProfile riskProfile,
        AccountRiskContext account,
        InstrumentRiskSpecification instrument,
        PortfolioRiskContext? portfolio = null,
        RiskStrategy strategy = RiskStrategy.Conservative,
        TimeSpan? timeout = null,
        TradingDecisionId? expectedDecisionId = null,
        int version = RiskAssessmentRequest.CurrentVersion,
        TradingHistoryContext? tradingHistory = null)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return new RiskAssessmentRequest(assessmentId, (expectedDecisionId ?? decision.DecisionId).Value, decision.ToTradeProposal(), riskProfile, account, instrument, portfolio, strategy, timeout, version)
        {
            TradingHistory = tradingHistory
        };
    }
}
