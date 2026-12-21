using Microsoft.EntityFrameworkCore;
using Npgsql;
using TradeMind.Brokers.Application.Abstractions;
using TradeMind.Brokers.Application.Execution;
using TradeMind.Brokers.Infrastructure.Persistence;
using TradeMind.Brokers.Infrastructure.Persistence.Entities;

namespace TradeMind.Brokers.Infrastructure.RiskApprovals;

public sealed class PostgreSqlRiskApprovalStore(IDbContextFactory<BrokerDbContext> dbContextFactory) : IRiskApprovalStore
{
    public async Task SaveAsync(RiskApproval approval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approval);
        await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        context.RiskApprovals.Add(ToEntity(approval));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await using var readContext = await dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var existing = await readContext.RiskApprovals.AsNoTracking()
                .SingleAsync(item => item.TenantId == approval.TenantId && item.RiskAssessmentId == approval.RiskAssessmentId, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(existing.ContentHash, approval.ContentHash, StringComparison.Ordinal))
                throw new InvalidOperationException("A different risk approval already exists for this risk assessment.", exception);
        }
    }

    public async Task<RiskApproval?> FindAsync(string tenantId, Guid riskAssessmentId, CancellationToken cancellationToken)
    {
        await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var entity = await context.RiskApprovals.AsNoTracking()
            .SingleOrDefaultAsync(item => item.TenantId == tenantId && item.RiskAssessmentId == riskAssessmentId, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : ToApproval(entity);
    }

    // A single conditional UPDATE makes consumption atomic across processes: only one order can set consumed_by.
    public async Task<RiskApprovalConsumption> TryConsumeAsync(string tenantId, Guid riskAssessmentId, string consumerKey, DateTimeOffset consumedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerKey);
        await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var updated = await context.RiskApprovals
            .Where(item => item.TenantId == tenantId && item.RiskAssessmentId == riskAssessmentId && item.ConsumedBy == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ConsumedBy, consumerKey).SetProperty(item => item.ConsumedAtUtc, consumedAtUtc), cancellationToken).ConfigureAwait(false);
        if (updated == 1) return RiskApprovalConsumption.Consumed;
        var consumedBy = await context.RiskApprovals.AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.RiskAssessmentId == riskAssessmentId)
            .Select(item => new { item.ConsumedBy })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (consumedBy is null) return RiskApprovalConsumption.NotFound;
        return string.Equals(consumedBy.ConsumedBy, consumerKey, StringComparison.Ordinal) ? RiskApprovalConsumption.AlreadyConsumedBySameOrder : RiskApprovalConsumption.AlreadyUsed;
    }

    private static BrokerRiskApprovalEntity ToEntity(RiskApproval approval) => new()
    {
        TenantId = approval.TenantId,
        RiskAssessmentId = approval.RiskAssessmentId,
        PlanId = approval.PlanId,
        PlanDecisionId = approval.PlanDecisionId,
        RiskDecisionId = approval.RiskDecisionId,
        PlanRiskAssessmentId = approval.PlanRiskAssessmentId,
        PlanInstrument = approval.PlanInstrument,
        RiskInstrument = approval.RiskInstrument,
        PlanDirection = approval.PlanDirection,
        PlanStatus = approval.PlanStatus,
        PlanType = approval.PlanType,
        PlanExpiresAtUtc = approval.PlanExpiresAtUtc,
        RiskStatus = approval.RiskStatus,
        RiskVerdict = approval.RiskVerdict,
        ApprovedQuantity = approval.ApprovedQuantity,
        ApprovedEntry = approval.ApprovedEntry,
        ApprovedStop = approval.ApprovedStop,
        StopDirection = approval.StopDirection,
        RiskCompletedAtUtc = approval.RiskCompletedAtUtc,
        CreatedAtUtc = approval.CreatedAtUtc,
        ContentHash = approval.ContentHash
    };

    private static RiskApproval ToApproval(BrokerRiskApprovalEntity entity) => new()
    {
        TenantId = entity.TenantId,
        RiskAssessmentId = entity.RiskAssessmentId,
        PlanId = entity.PlanId,
        PlanDecisionId = entity.PlanDecisionId,
        RiskDecisionId = entity.RiskDecisionId,
        PlanRiskAssessmentId = entity.PlanRiskAssessmentId,
        PlanInstrument = entity.PlanInstrument,
        RiskInstrument = entity.RiskInstrument,
        PlanDirection = entity.PlanDirection,
        PlanStatus = entity.PlanStatus,
        PlanType = entity.PlanType,
        PlanExpiresAtUtc = entity.PlanExpiresAtUtc,
        RiskStatus = entity.RiskStatus,
        RiskVerdict = entity.RiskVerdict,
        ApprovedQuantity = entity.ApprovedQuantity,
        ApprovedEntry = entity.ApprovedEntry,
        ApprovedStop = entity.ApprovedStop,
        StopDirection = entity.StopDirection,
        RiskCompletedAtUtc = entity.RiskCompletedAtUtc,
        CreatedAtUtc = entity.CreatedAtUtc,
        ContentHash = entity.ContentHash,
        ConsumedAtUtc = entity.ConsumedAtUtc,
        ConsumedBy = entity.ConsumedBy
    };
}
