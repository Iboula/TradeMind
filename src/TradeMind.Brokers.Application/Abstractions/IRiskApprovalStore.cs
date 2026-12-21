using TradeMind.Brokers.Application.Execution;

namespace TradeMind.Brokers.Application.Abstractions;

public interface IRiskApprovalStore
{
    /// <summary>Stores an approval. Writing the same approval twice is a no-op; a different approval with the same id is refused.</summary>
    Task SaveAsync(RiskApproval approval, CancellationToken cancellationToken);

    Task<RiskApproval?> FindAsync(string tenantId, Guid riskAssessmentId, CancellationToken cancellationToken);

    /// <summary>Atomically marks the approval as used by one order. Only the first order succeeds.</summary>
    Task<RiskApprovalConsumption> TryConsumeAsync(string tenantId, Guid riskAssessmentId, string consumerKey, DateTimeOffset consumedAtUtc, CancellationToken cancellationToken);
}
