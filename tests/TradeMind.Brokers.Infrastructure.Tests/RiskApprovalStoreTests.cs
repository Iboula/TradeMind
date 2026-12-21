using Microsoft.EntityFrameworkCore;
using TradeMind.AI.Context.Domain;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.AI.TradingDecisions.Domain;
using TradeMind.AI.TradingPlans.Domain;
using TradeMind.Brokers.Application.Execution;
using TradeMind.Brokers.Infrastructure.Persistence;
using TradeMind.Brokers.Infrastructure.RiskApprovals;
using TradeMind.Market.Abstractions;

namespace TradeMind.Brokers.Infrastructure.Tests;

// Spec 002, part 2: approvals persisted in PostgreSQL keep their content hash and are consumed once.
public sealed class RiskApprovalStoreTests(PostgreSqlBrokerFixture fixture) : IClassFixture<PostgreSqlBrokerFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, 123, TimeSpan.Zero);

    [Fact]
    public async Task Stored_approval_round_trips_with_an_intact_hash()
    {
        var store = new PostgreSqlRiskApprovalStore(new TestFactory(fixture.ConnectionString));
        var approval = NewApproval();

        await store.SaveAsync(approval, CancellationToken.None);
        await store.SaveAsync(approval, CancellationToken.None);
        var loaded = await store.FindAsync("tenant", approval.RiskAssessmentId, CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.True(loaded!.IsIntact());
        Assert.Equal(approval.ContentHash, loaded.ContentHash);
        Assert.Equal(0.01m, loaded.ApprovedQuantity);
        Assert.Null(await store.FindAsync("other-tenant", approval.RiskAssessmentId, CancellationToken.None));
    }

    [Fact]
    public async Task A_changed_row_is_detected_as_tampered()
    {
        var store = new PostgreSqlRiskApprovalStore(new TestFactory(fixture.ConnectionString));
        var approval = NewApproval();
        await store.SaveAsync(approval, CancellationToken.None);
        await using (var context = fixture.CreateContext())
        {
            await context.RiskApprovals.Where(item => item.RiskAssessmentId == approval.RiskAssessmentId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ApprovedQuantity, 5m));
        }

        var loaded = await store.FindAsync("tenant", approval.RiskAssessmentId, CancellationToken.None);

        Assert.False(loaded!.IsIntact());
    }

    [Fact]
    public async Task A_different_approval_with_the_same_id_is_refused()
    {
        var store = new PostgreSqlRiskApprovalStore(new TestFactory(fixture.ConnectionString));
        var approval = NewApproval();
        await store.SaveAsync(approval, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(approval with { ApprovedQuantity = 1m, ContentHash = new string('0', 64) }, CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_consumers_get_exactly_one_success()
    {
        var store = new PostgreSqlRiskApprovalStore(new TestFactory(fixture.ConnectionString));
        var approval = NewApproval();
        await store.SaveAsync(approval, CancellationToken.None);

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(index =>
            store.TryConsumeAsync("tenant", approval.RiskAssessmentId, "consumer-" + index, Now, CancellationToken.None)));
        var winner = Enumerable.Range(0, 16).Single(index => results[index] == RiskApprovalConsumption.Consumed);
        var again = await store.TryConsumeAsync("tenant", approval.RiskAssessmentId, "consumer-" + winner, Now, CancellationToken.None);
        var unknown = await store.TryConsumeAsync("tenant", Guid.NewGuid(), "consumer-x", Now, CancellationToken.None);

        Assert.Equal(15, results.Count(result => result == RiskApprovalConsumption.AlreadyUsed));
        Assert.Equal(RiskApprovalConsumption.AlreadyConsumedBySameOrder, again);
        Assert.Equal(RiskApprovalConsumption.NotFound, unknown);
        var loaded = await store.FindAsync("tenant", approval.RiskAssessmentId, CancellationToken.None);
        Assert.True(loaded!.IsIntact());
        Assert.Equal("consumer-" + winner, loaded.ConsumedBy);
    }

    private static RiskApproval NewApproval()
    {
        var decisionId = TradingDecisionId.New();
        var assessmentId = RiskAssessmentId.New();
        var contextId = MarketContextId.New();
        var stopDistance = new StopDistance(new Price(2350.00m), new Price(2340.00m), 10m, 0.01m, 1000m, MarketDirection.Long);
        var positionSize = new PositionSizeProposal(0.010m, 0.010m, 0.010m, new Money(10m, new CurrencyCode("USD")), new Money(0.1m, new CurrencyCode("USD")), null, 0.01m, 0.01m, 100m, false);
        var risk = new RiskAssessmentResult(assessmentId, decisionId.Value, contextId.Value, new("XAUUSD"), Timeframe.M1, RiskStrategy.Conservative, RiskAssessmentStatus.Succeeded, RiskVerdict.Approved,
            null, stopDistance, positionSize, [], null, null, [], [], [], [], Now.AddTicks(-17), Now.AddTicks(7));
        var plan = new TradingPlanResult(TradingPlanId.New(), decisionId, assessmentId, contextId, new("XAUUSD"), Timeframe.M1, TradingPlanDirection.Long, TradingPlanStrategy.DecisionAligned,
            TradingPlanStatus.Succeeded, TradingPlanType.ExecutableCandidate, RiskVerdict.Approved, null, [], null, null, [], null, [], [], [], new PreTradeChecklist([]), [], [], [], [], [], [],
            "Store test plan.", Now, Now, Now.AddHours(1));
        return RiskApproval.Create("tenant", plan, risk, Now.AddTicks(3));
    }

    private sealed class TestFactory(string connectionString) : IDbContextFactory<BrokerDbContext>
    {
        public BrokerDbContext CreateDbContext() => new(new DbContextOptionsBuilder<BrokerDbContext>().UseNpgsql(connectionString, options => options.MigrationsAssembly(typeof(BrokerDbContext).Assembly.FullName)).Options);
        public Task<BrokerDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }
}
