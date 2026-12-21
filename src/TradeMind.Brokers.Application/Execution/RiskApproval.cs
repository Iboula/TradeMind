using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.AI.TradingPlans.Domain;
using TradeMind.Brokers.Domain;
using TradeMind.Market.Abstractions;

namespace TradeMind.Brokers.Application.Execution;

/// <summary>
/// Snapshot of an executable trading plan and its risk assessment, persisted when they are produced (spec 002, ADR-0024).
/// The execution validator reloads it by id and never trusts plan or risk objects supplied by the caller.
/// </summary>
public sealed record RiskApproval
{
    public required string TenantId { get; init; }
    public required Guid PlanId { get; init; }
    public required Guid RiskAssessmentId { get; init; }
    public required Guid PlanDecisionId { get; init; }
    public required Guid RiskDecisionId { get; init; }
    public required Guid PlanRiskAssessmentId { get; init; }
    public required string PlanInstrument { get; init; }
    public required string RiskInstrument { get; init; }
    public required string PlanDirection { get; init; }
    public required string PlanStatus { get; init; }
    public required string PlanType { get; init; }
    public required DateTimeOffset PlanExpiresAtUtc { get; init; }
    public required string RiskStatus { get; init; }
    public required string RiskVerdict { get; init; }
    public decimal? ApprovedQuantity { get; init; }
    public decimal? ApprovedEntry { get; init; }
    public decimal? ApprovedStop { get; init; }
    public string? StopDirection { get; init; }
    public required DateTimeOffset RiskCompletedAtUtc { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required string ContentHash { get; init; }
    public DateTimeOffset? ConsumedAtUtc { get; init; }
    public string? ConsumedBy { get; init; }

    public static RiskApproval Create(string tenantId, TradingPlanResult plan, RiskAssessmentResult risk, DateTimeOffset createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(risk);
        var approval = new RiskApproval
        {
            TenantId = tenantId,
            PlanId = plan.PlanId.Value,
            RiskAssessmentId = risk.AssessmentId.Value,
            PlanDecisionId = plan.DecisionId.Value,
            RiskDecisionId = risk.DecisionId.Value,
            PlanRiskAssessmentId = plan.RiskAssessmentId.Value,
            PlanInstrument = plan.Instrument.Symbol,
            RiskInstrument = risk.Instrument.Symbol,
            PlanDirection = plan.Direction.ToString(),
            PlanStatus = plan.Status.ToString(),
            PlanType = plan.Type.ToString(),
            PlanExpiresAtUtc = Truncate(plan.ExpiresAtUtc),
            RiskStatus = risk.Status.ToString(),
            RiskVerdict = risk.Verdict.ToString(),
            ApprovedQuantity = risk.PositionSize?.FinalQuantity,
            ApprovedEntry = risk.StopDistance?.Entry.Value,
            ApprovedStop = risk.StopDistance?.Stop.Value,
            StopDirection = risk.StopDistance?.Direction.ToString(),
            RiskCompletedAtUtc = Truncate(risk.CompletedAtUtc),
            CreatedAtUtc = Truncate(createdAtUtc),
            ContentHash = string.Empty
        };
        return approval with { ContentHash = approval.ComputeHash() };
    }

    public bool IsIntact() => string.Equals(ContentHash, ComputeHash(), StringComparison.Ordinal);

    public bool IsPlanExecutable =>
        PlanStatus is nameof(TradingPlanStatus.Succeeded) or nameof(TradingPlanStatus.PartiallySucceeded) && PlanType == nameof(TradingPlanType.ExecutableCandidate);

    public bool IsRiskApproved =>
        RiskStatus is nameof(RiskAssessmentStatus.Succeeded) or nameof(RiskAssessmentStatus.PartiallySucceeded) && RiskVerdict is nameof(AI.RiskEngine.Domain.RiskVerdict.Approved) or nameof(AI.RiskEngine.Domain.RiskVerdict.Reduced);

    public BrokerOrderSide? PlanSide => PlanDirection switch
    {
        nameof(TradingPlanDirection.Long) => BrokerOrderSide.Buy,
        nameof(TradingPlanDirection.Short) => BrokerOrderSide.Sell,
        _ => null
    };

    public BrokerOrderSide? StopSide => StopDirection switch
    {
        nameof(MarketDirection.Long) => BrokerOrderSide.Buy,
        nameof(MarketDirection.Short) => BrokerOrderSide.Sell,
        _ => null
    };

    /// <summary>Identifies the order that consumed the approval, so a replay with the same idempotency key is recognised.</summary>
    public static string ConsumerKey(BrokerOrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Sha256($"{request.ConnectorId.Value}|{request.AccountId.Value}|{request.IdempotencyKey}");
    }

    // The content hash detects any change to the stored approval after it was written. It is not a signature:
    // anyone able to rewrite the row can recompute it, so database write access stays restricted.
    private string ComputeHash()
    {
        var canonical = string.Join('|',
            "v1", TenantId, PlanId.ToString("N"), RiskAssessmentId.ToString("N"), PlanDecisionId.ToString("N"), RiskDecisionId.ToString("N"), PlanRiskAssessmentId.ToString("N"),
            PlanInstrument, RiskInstrument, PlanDirection, PlanStatus, PlanType, Time(PlanExpiresAtUtc), RiskStatus, RiskVerdict,
            Number(ApprovedQuantity), Number(ApprovedEntry), Number(ApprovedStop), StopDirection ?? string.Empty, Time(RiskCompletedAtUtc), Time(CreatedAtUtc));
        return Sha256(canonical);
    }

    private static string Number(decimal? value) => value?.ToString("G29", CultureInfo.InvariantCulture) ?? string.Empty;
    private static string Time(DateTimeOffset value) => value.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
    private static DateTimeOffset Truncate(DateTimeOffset value) => DateTimeOffset.FromUnixTimeMilliseconds(value.ToUnixTimeMilliseconds());
    private static string Sha256(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

public enum RiskApprovalConsumption
{
    Consumed,
    AlreadyConsumedBySameOrder,
    AlreadyUsed,
    NotFound
}
