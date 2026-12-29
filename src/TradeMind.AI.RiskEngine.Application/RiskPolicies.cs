using System.Globalization;
using Microsoft.Extensions.Options;
using TradeMind.AI.RiskEngine.Domain;

namespace TradeMind.AI.RiskEngine.Application;

public sealed record RiskEligibilityDecision
{
    private RiskEligibilityDecision(bool eligible, RiskRejectionCode? code, string? message)
    {
        Eligible = eligible;
        Code = code;
        Message = message;
    }

    public bool Eligible { get; }
    public RiskRejectionCode? Code { get; }
    public string? Message { get; }

    public static RiskEligibilityDecision Include() => new(true, null, null);

    public static RiskEligibilityDecision Reject(RiskRejectionCode code, string message) => new(false, code, message);
}

public interface IRiskEligibilityPolicy
{
    ValueTask<RiskEligibilityDecision> EvaluateAsync(
        RiskAssessmentRequest request,
        CancellationToken cancellationToken);
}

public sealed class DefaultRiskEligibilityPolicy(
    IOptions<RiskEngineOptions> options) : IRiskEligibilityPolicy
{
    private readonly RiskEngineOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

    public ValueTask<RiskEligibilityDecision> EvaluateAsync(
        RiskAssessmentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var proposal = request.Proposal;

        if (request.Version != RiskAssessmentRequest.CurrentVersion)
        {
            return Reject(RiskRejectionCode.UnsupportedRequestVersion, "The risk assessment request version is not supported.");
        }

        // Every rule reads only the neutral proposal (spec 003, ADR-0025).
        if (!proposal.SourceSchemaSupported)
        {
            return Reject(RiskRejectionCode.UnsupportedDecisionVersion, "The schema version of the proposal source is not supported.");
        }

        if (proposal.ProposalId != request.ProposalId)
        {
            return Reject(RiskRejectionCode.DecisionMismatch, "The request id does not match the supplied proposal.");
        }

        if (proposal.Status is not (TradeProposalStatus.Ready or TradeProposalStatus.PartiallyReady))
        {
            return Reject(RiskRejectionCode.DecisionStatusNotEligible, "The trade proposal status cannot produce a risk assessment.");
        }

        if (proposal.Direction is not (TradeProposalDirection.Long or TradeProposalDirection.Short))
        {
            return Reject(RiskRejectionCode.DecisionNotDirectional, "Only a directional setup can produce position sizing.");
        }

        if (proposal.Entry is null)
        {
            return Reject(RiskRejectionCode.InvalidStop, "A directional proposal must contain an explicit entry.");
        }

        if (proposal.Stop is null)
        {
            return Reject(RiskRejectionCode.InvalidStop, "A directional proposal must contain an explicit stop.");
        }

        if (proposal.Instrument != request.Instrument.Instrument)
        {
            return Reject(RiskRejectionCode.InstrumentMismatch, "The proposal instrument does not match the risk specification.");
        }

        if (proposal.Timeframe.Code != proposal.EntryTimeframe.Code
            || proposal.Timeframe.Code != proposal.StopTimeframe.Code)
        {
            return Reject(RiskRejectionCode.TimeframeMismatch, "Proposal levels must use the proposal timeframe.");
        }

        if (request.RiskProfile.AccountCurrency != request.Account.Currency
            || request.RiskProfile.AccountCurrency != request.Instrument.TickValue.Currency)
        {
            return Reject(RiskRejectionCode.CurrencyMismatch, "Risk profile, account and tick value currencies must match.");
        }

        if (request.Portfolio is null
            && (request.RiskProfile.MaximumPortfolioRisk is not null
                || request.Portfolio?.MaximumExposure is not null))
        {
            return Reject(RiskRejectionCode.PortfolioContextRequired, "Portfolio context is required for the configured portfolio limits.");
        }

        if (request.RiskProfile.MaximumPortfolioRisk is not null
            && request.Portfolio is not null
            && request.Portfolio.Currency != request.RiskProfile.AccountCurrency)
        {
            return Reject(RiskRejectionCode.CurrencyMismatch, "Portfolio limits must use the account currency.");
        }

        return EvaluateDiscipline(request);
    }

    // Spec 005: no averaging down, no pyramiding, a pause after a losing streak, no martingale.
    private static ValueTask<RiskEligibilityDecision> EvaluateDiscipline(RiskAssessmentRequest request)
    {
        var profile = request.RiskProfile;
        if (!profile.RequiresTradingHistory)
        {
            return ValueTask.FromResult(RiskEligibilityDecision.Include());
        }

        if (request.TradingHistory is not { } history)
        {
            return Reject(RiskRejectionCode.TradingHistoryRequired, "The risk profile requires open positions and recent results before sizing a trade.");
        }

        if (history.Instrument != request.Proposal.Instrument)
        {
            return Reject(RiskRejectionCode.InstrumentMismatch, "The trading history does not describe the proposal instrument.");
        }

        if (profile.MaximumPositionsPerInstrument is { } maximumPositions && history.OpenPositionsOnInstrument >= maximumPositions)
        {
            return Reject(RiskRejectionCode.PositionAlreadyOpen, "A position is already open on this instrument; adding to it (averaging down or pyramiding) is not allowed.");
        }

        if (profile.MaximumConsecutiveLosses is { } maximumLosses && history.ConsecutiveLossesToday >= maximumLosses)
        {
            return Reject(RiskRejectionCode.ConsecutiveLossLimitReached, "The consecutive loss limit is reached; trading resumes on the next trading day.");
        }

        if (profile.ForbidRiskIncreaseAfterLoss && history.LastClosedTradeWasLoss)
        {
            if (history.LastClosedTradeQuantity is null)
            {
                return Reject(RiskRejectionCode.TradingHistoryRequired, "The quantity of the last losing trade is required to prevent a position increase after a loss.");
            }
        }

        return ValueTask.FromResult(RiskEligibilityDecision.Include());
    }

    private static ValueTask<RiskEligibilityDecision> Reject(RiskRejectionCode code, string message) =>
        ValueTask.FromResult(RiskEligibilityDecision.Reject(code, message));
}

public sealed record PositionSizingDecision
{
    private PositionSizingDecision(bool accepted, PositionSizeProposal? proposal, RiskRejectionCode? code, string? message)
    {
        Accepted = accepted;
        Proposal = proposal;
        Code = code;
        Message = message;
    }

    public bool Accepted { get; }
    public PositionSizeProposal? Proposal { get; }
    public RiskRejectionCode? Code { get; }
    public string? Message { get; }

    public static PositionSizingDecision Include(PositionSizeProposal proposal) => new(true, proposal, null, null);

    public static PositionSizingDecision Reject(RiskRejectionCode code, string message) => new(false, null, code, message);
}

public interface IPositionSizingPolicy
{
    ValueTask<PositionSizingDecision> CalculateAsync(
        RiskAssessmentRequest request,
        EffectiveRiskBudget budget,
        StopDistance stopDistance,
        CancellationToken cancellationToken);
}

public sealed class DefaultPositionSizingPolicy : IPositionSizingPolicy
{
    public ValueTask<PositionSizingDecision> CalculateAsync(
        RiskAssessmentRequest request,
        EffectiveRiskBudget budget,
        StopDistance stopDistance,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(stopDistance);
        cancellationToken.ThrowIfCancellationRequested();
        if (!budget.IsAvailable || budget.Amount.Amount <= 0)
        {
            return ValueTask.FromResult(PositionSizingDecision.Reject(
                RiskRejectionCode.RiskBudgetUnavailable,
                "No positive effective risk budget is available."));
        }

        var specification = request.Instrument;
        var costs = specification.TradingCosts;
        if (costs is null && request.RiskProfile.RequireTradingCosts)
        {
            return ValueTask.FromResult(PositionSizingDecision.Reject(
                RiskRejectionCode.IncompleteInstrumentSpecification,
                "The risk profile requires the instrument spread and commission before sizing a position."));
        }

        var stopRiskPerUnit = stopDistance.TickCount * specification.TickValue.Amount;
        var costPerUnitAmount = costs is null
            ? 0m
            : (costs.SpreadTicks * specification.TickValue.Amount) + costs.CommissionPerQuantity.Amount;
        var riskPerUnitAmount = stopRiskPerUnit + costPerUnitAmount;
        if (stopRiskPerUnit <= 0 || riskPerUnitAmount <= 0)
        {
            return ValueTask.FromResult(PositionSizingDecision.Reject(
                RiskRejectionCode.InvalidSizing,
                "Risk per quantity unit must be positive."));
        }

        var riskPerUnit = new Money(riskPerUnitAmount, specification.TickValue.Currency);
        var rawQuantity = budget.Amount.Amount / riskPerUnitAmount;
        var roundedQuantity = FloorToStep(rawQuantity, specification.QuantityStep);
        if (roundedQuantity < specification.MinimumQuantity)
        {
            var minimumRisk = specification.MinimumQuantity * riskPerUnitAmount;
            return ValueTask.FromResult(PositionSizingDecision.Reject(
                RiskRejectionCode.QuantityBelowMinimum,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Insufficient capital for this instrument: the minimum quantity {specification.MinimumQuantity:G29} would risk {minimumRisk:0.00} {riskPerUnit.Currency.Value}{(costs is null ? string.Empty : " including costs")}, above the {budget.Amount.Amount:0.00} {budget.Amount.Currency.Value} budget. The risk is never raised to reach the minimum quantity.")));
        }

        var finalQuantity = roundedQuantity;
        var reduced = false;
        var reductions = new List<string>();
        if (finalQuantity > specification.MaximumQuantity)
        {
            finalQuantity = FloorToStep(specification.MaximumQuantity, specification.QuantityStep);
            reduced = true;
            reductions.Add("maximum-quantity-limit");
        }

        // Anti-martingale (spec 005, revised 29 December 2026): after a loss the quantity never grows.
        if (request.RiskProfile.ForbidRiskIncreaseAfterLoss
            && request.TradingHistory is { LastClosedTradeWasLoss: true, LastClosedTradeQuantity: { } lastQuantity }
            && finalQuantity > lastQuantity)
        {
            finalQuantity = FloorToStep(lastQuantity, specification.QuantityStep);
            reduced = true;
            reductions.Add("anti-martingale.last-losing-trade-quantity");
        }

        if (finalQuantity < specification.MinimumQuantity)
        {
            return ValueTask.FromResult(PositionSizingDecision.Reject(
                RiskRejectionCode.QuantityBelowMinimum,
                "The quantity step and maximum quantity cannot satisfy the minimum quantity."));
        }

        var actualRisk = new Money(finalQuantity * riskPerUnitAmount, riskPerUnit.Currency);
        var actualExposure = specification.ExposurePerQuantity is { } exposure
            ? (Money?)new Money(finalQuantity * exposure.Amount, exposure.Currency)
            : null;
        var proposal = new PositionSizeProposal(
            rawQuantity,
            roundedQuantity,
            finalQuantity,
            riskPerUnit,
            actualRisk,
            actualExposure,
            specification.QuantityStep,
            specification.MinimumQuantity,
            specification.MaximumQuantity,
            reduced,
            reductions,
            costs is null ? CostlessFormula : CostFormula,
            costs is null ? null : new Money(costPerUnitAmount, specification.TickValue.Currency));
        return ValueTask.FromResult(PositionSizingDecision.Include(proposal));
    }

    private const string CostlessFormula = "(StopDistance / TickSize) * TickValue";
    private const string CostFormula = "((StopDistance / TickSize) + SpreadTicks) * TickValue + CommissionPerQuantity";

    private static decimal FloorToStep(decimal value, decimal step) => decimal.Floor(value / step) * step;
}

public sealed record RiskReductionDecision
{
    private RiskReductionDecision(bool accepted, decimal finalQuantity, bool reduced, IReadOnlyCollection<string> reasons, RiskRejectionCode? code, string? message)
    {
        Accepted = accepted;
        FinalQuantity = finalQuantity;
        Reduced = reduced;
        Reasons = Array.AsReadOnly(reasons.ToArray());
        Code = code;
        Message = message;
    }

    public bool Accepted { get; }
    public decimal FinalQuantity { get; }
    public bool Reduced { get; }
    public IReadOnlyList<string> Reasons { get; }
    public RiskRejectionCode? Code { get; }
    public string? Message { get; }

    public static RiskReductionDecision Keep(decimal quantity) => new(true, quantity, false, [], null, null);

    public static RiskReductionDecision Reduce(decimal quantity, IReadOnlyCollection<string> reasons) => new(true, quantity, true, reasons, null, null);

    public static RiskReductionDecision Reject(RiskRejectionCode code, string message) => new(false, 0, false, [], code, message);
}

public interface IRiskReductionPolicy
{
    ValueTask<RiskReductionDecision> EvaluateAsync(
        RiskAssessmentRequest request,
        PositionSizeProposal proposal,
        CancellationToken cancellationToken);
}

public sealed class DefaultRiskReductionPolicy : IRiskReductionPolicy
{
    public ValueTask<RiskReductionDecision> EvaluateAsync(
        RiskAssessmentRequest request,
        PositionSizeProposal proposal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(proposal);
        cancellationToken.ThrowIfCancellationRequested();
        var portfolio = request.Portfolio;
        if (portfolio?.MaximumExposure is null)
        {
            return ValueTask.FromResult(RiskReductionDecision.Keep(proposal.FinalQuantity));
        }

        if (request.Instrument.ExposurePerQuantity is null)
        {
            return ValueTask.FromResult(RiskReductionDecision.Reject(
                RiskRejectionCode.IncompleteInstrumentSpecification,
                "Exposure per quantity is required to evaluate the portfolio exposure limit."));
        }

        var remaining = portfolio.MaximumExposure.Value.Amount - portfolio.CurrentExposure.Amount;
        if (remaining <= 0)
        {
            return ValueTask.FromResult(RiskReductionDecision.Reject(
                RiskRejectionCode.ExposureLimitReached,
                "Portfolio exposure capacity is zero or negative."));
        }

        var exposurePerQuantity = request.Instrument.ExposurePerQuantity.Value.Amount;
        var maximumByExposure = FloorToStep(
            remaining / exposurePerQuantity,
            request.Instrument.QuantityStep);
        if (maximumByExposure < request.Instrument.MinimumQuantity)
        {
            return ValueTask.FromResult(RiskReductionDecision.Reject(
                RiskRejectionCode.ExposureLimitReached,
                "The minimum quantity exceeds the remaining portfolio exposure capacity."));
        }

        if (maximumByExposure < proposal.FinalQuantity)
        {
            return ValueTask.FromResult(RiskReductionDecision.Reduce(
                maximumByExposure,
                ["portfolio-exposure-limit"]));
        }

        return ValueTask.FromResult(RiskReductionDecision.Keep(proposal.FinalQuantity));
    }

    private static decimal FloorToStep(decimal value, decimal step) => decimal.Floor(value / step) * step;
}
