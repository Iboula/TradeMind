using TradeMind.Brokers.Application.Abstractions;

namespace TradeMind.Brokers.Application.Execution;

public sealed class InMemoryRiskApprovalStore : IRiskApprovalStore
{
    private readonly Dictionary<(string TenantId, Guid RiskAssessmentId), RiskApproval> approvals = [];
    private readonly Lock gate = new();

    public Task SaveAsync(RiskApproval approval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approval);
        lock (gate)
        {
            var key = (approval.TenantId, approval.RiskAssessmentId);
            if (approvals.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing.ContentHash, approval.ContentHash, StringComparison.Ordinal))
                    throw new InvalidOperationException("A different risk approval already exists for this risk assessment.");
                return Task.CompletedTask;
            }

            approvals[key] = approval with { ConsumedAtUtc = null, ConsumedBy = null };
        }

        return Task.CompletedTask;
    }

    public Task<RiskApproval?> FindAsync(string tenantId, Guid riskAssessmentId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(approvals.TryGetValue((tenantId, riskAssessmentId), out var approval) ? approval : null);
        }
    }

    public Task<RiskApprovalConsumption> TryConsumeAsync(string tenantId, Guid riskAssessmentId, string consumerKey, DateTimeOffset consumedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerKey);
        lock (gate)
        {
            if (!approvals.TryGetValue((tenantId, riskAssessmentId), out var approval)) return Task.FromResult(RiskApprovalConsumption.NotFound);
            if (approval.ConsumedBy is not null)
                return Task.FromResult(string.Equals(approval.ConsumedBy, consumerKey, StringComparison.Ordinal) ? RiskApprovalConsumption.AlreadyConsumedBySameOrder : RiskApprovalConsumption.AlreadyUsed);
            approvals[(tenantId, riskAssessmentId)] = approval with { ConsumedAtUtc = consumedAtUtc, ConsumedBy = consumerKey };
            return Task.FromResult(RiskApprovalConsumption.Consumed);
        }
    }
}
