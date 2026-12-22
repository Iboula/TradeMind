using TradeMind.Market.Abstractions;

namespace TradeMind.AI.RiskEngine.Domain;

/// <summary>Where a trade proposal comes from. The Risk Engine applies the same rules to every source (spec 003, ADR-0025).</summary>
public enum TradeProposalSource
{
    AiDecision,
    Strategy,
    Manual
}

public enum TradeProposalDirection
{
    None,
    Long,
    Short
}

public enum TradeProposalStatus
{
    Ready,
    PartiallyReady,
    InsufficientData,
    NotEligible
}

public sealed record TradeProposalTarget
{
    public TradeProposalTarget(Price price, int ordinal, Timeframe? timeframe = null)
    {
        Price = price;
        Ordinal = ordinal;
        Timeframe = timeframe;
    }

    public Price Price { get; }
    public int Ordinal { get; }
    public Timeframe? Timeframe { get; }
}

/// <summary>
/// Neutral input of the Risk Engine: what to trade, in which direction, with which entry, stop and targets.
/// It carries no AI type, so a deterministic strategy, a backtest or an operator can be sized by the same engine as an AI decision.
/// </summary>
public sealed record TradeProposal
{
    public TradeProposal(
        Guid proposalId,
        TradeProposalSource source,
        Guid contextId,
        Instrument instrument,
        Timeframe timeframe,
        TradeProposalDirection direction,
        TradeProposalStatus status,
        Price? entry,
        Price? stop,
        IReadOnlyCollection<TradeProposalTarget>? targets = null,
        Timeframe? entryTimeframe = null,
        Timeframe? stopTimeframe = null,
        bool insufficientData = false,
        bool sourceSchemaSupported = true)
    {
        if (proposalId == Guid.Empty)
        {
            throw new ArgumentException("Trade proposal id cannot be empty.", nameof(proposalId));
        }

        if (contextId == Guid.Empty)
        {
            throw new ArgumentException("Trade proposal context id cannot be empty.", nameof(contextId));
        }

        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentNullException.ThrowIfNull(timeframe);
        ProposalId = proposalId;
        Source = source;
        ContextId = contextId;
        Instrument = instrument;
        Timeframe = timeframe;
        Direction = direction;
        Status = status;
        Entry = entry;
        Stop = stop;
        Targets = targets?.ToArray() ?? [];
        EntryTimeframe = entryTimeframe ?? timeframe;
        StopTimeframe = stopTimeframe ?? timeframe;
        InsufficientData = insufficientData || status == TradeProposalStatus.InsufficientData;
        SourceSchemaSupported = sourceSchemaSupported;
    }

    public Guid ProposalId { get; }
    public TradeProposalSource Source { get; }

    /// <summary>Identifies the market data the proposal was built from (an AI market context, a bar, a snapshot).</summary>
    public Guid ContextId { get; }

    public Instrument Instrument { get; }
    public Timeframe Timeframe { get; }
    public TradeProposalDirection Direction { get; }
    public TradeProposalStatus Status { get; }
    public Price? Entry { get; }
    public Price? Stop { get; }
    public IReadOnlyList<TradeProposalTarget> Targets { get; }
    public Timeframe EntryTimeframe { get; }
    public Timeframe StopTimeframe { get; }
    public bool InsufficientData { get; }

    /// <summary>False when the producer of the proposal used a schema version the adapter does not support.</summary>
    public bool SourceSchemaSupported { get; }
}
