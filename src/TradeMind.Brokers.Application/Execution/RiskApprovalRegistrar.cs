using TradeMind.AI.RiskEngine.Domain;
using TradeMind.AI.TradingPlans.Domain;
using TradeMind.Brokers.Application.Abstractions;

namespace TradeMind.Brokers.Application.Execution;

public interface IRiskApprovalRegistrar
{
    /// <summary>Persists the approval of an executable plan. Returns null when the plan or the risk assessment is not approved.</summary>
    Task<RiskApproval?> RegisterAsync(string tenantId, TradingPlanResult plan, RiskAssessmentResult risk, CancellationToken cancellationToken);
}

public sealed class RiskApprovalRegistrar(IRiskApprovalStore store, IBrokerClock clock) : IRiskApprovalRegistrar
{
    public async Task<RiskApproval?> RegisterAsync(string tenantId, TradingPlanResult plan, RiskAssessmentResult risk, CancellationToken cancellationToken)
    {
        var approval = RiskApproval.Create(tenantId, plan, risk, clock.UtcNow);
        if (!approval.IsPlanExecutable || !approval.IsRiskApproved || approval.PlanRiskAssessmentId != approval.RiskAssessmentId) return null;
        await store.SaveAsync(approval, cancellationToken).ConfigureAwait(false);
        return approval;
    }
}
