using Microsoft.Extensions.Options;
using TradeMind.AI.Context.Domain;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.AI.TradingDecisions.Domain;
using TradeMind.AI.TradingPlans.Domain;
using TradeMind.Brokers.Application.Abstractions;
using TradeMind.Brokers.Application.Execution;
using TradeMind.Brokers.Application.Options;
using TradeMind.Brokers.Domain;
using TradeMind.Market.Abstractions;

namespace TradeMind.Brokers.Application.Tests;

// Spec 002, part 1: the order must match what the risk engine approved.
public sealed class RiskApprovalMatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private const decimal Entry = 2350.00m;
    private const decimal ApprovedStop = 2340.00m;
    private const decimal ApprovedQuantity = 0.01m;

    [Fact]
    public async Task Order_matching_the_approval_is_accepted()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval));

        Assert.True(result.IsEligible, result.Error?.Code);
    }

    [Fact]
    public async Task Quantity_above_the_approved_lot_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, quantity: 0.02m));

        AssertRejected(result, "QUANTITY_EXCEEDS_RISK_APPROVAL", BrokerErrorCategory.InvalidQuantity);
    }

    [Fact]
    public async Task Quantity_below_the_approved_lot_is_accepted()
    {
        var approval = Approval.Long(quantity: 0.03m);

        var result = await Validate(approval, Request(approval, quantity: 0.02m));

        Assert.True(result.IsEligible, result.Error?.Code);
    }

    [Theory]
    [InlineData(BrokerOrderSide.Buy, 2335.00, "STOP_LOSS_MISMATCH")]
    [InlineData(BrokerOrderSide.Buy, 2340.00, null)]
    [InlineData(BrokerOrderSide.Buy, 2345.00, null)]
    [InlineData(BrokerOrderSide.Sell, 2365.00, "STOP_LOSS_MISMATCH")]
    [InlineData(BrokerOrderSide.Sell, 2360.00, null)]
    [InlineData(BrokerOrderSide.Sell, 2355.00, null)]
    public async Task Stop_loss_may_be_tighter_but_never_wider_than_approved(BrokerOrderSide side, double stopLoss, string? expectedCode)
    {
        var approval = side == BrokerOrderSide.Buy ? Approval.Long() : Approval.Short();

        var result = await Validate(approval, Request(approval, side: side, stopLoss: (decimal)stopLoss));

        if (expectedCode is null) Assert.True(result.IsEligible, result.Error?.Code);
        else AssertRejected(result, expectedCode, BrokerErrorCategory.Validation);
    }

    [Fact]
    public async Task Tighter_stop_still_respects_the_minimum_stop_distance()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, stopLoss: Entry - 0.10m), minimumStopDistance: 0.50m);

        AssertRejected(result, "STOP_LOSS_TOO_CLOSE", BrokerErrorCategory.Validation);
    }

    [Fact]
    public async Task Side_opposite_to_the_plan_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, side: BrokerOrderSide.Sell, stopLoss: 2360m));

        AssertRejected(result, "PLAN_MISMATCH", BrokerErrorCategory.Validation);
        Assert.Contains("side", result.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Risk_assessment_for_another_instrument_is_rejected()
    {
        var approval = Approval.Long(riskInstrument: "BTCUSD");

        var result = await Validate(approval, Request(approval));

        AssertRejected(result, "PLAN_MISMATCH", BrokerErrorCategory.Validation);
        Assert.Contains("instrument", result.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Order_referencing_another_plan_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, tradingPlanId: Guid.NewGuid().ToString()));

        AssertRejected(result, "PLAN_MISMATCH", BrokerErrorCategory.Validation);
    }

    [Fact]
    public async Task Order_without_plan_and_risk_identifiers_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, tradingPlanId: "", riskAssessmentId: ""));

        Assert.False(result.IsEligible);
        Assert.Equal("PLAN_MISMATCH", result.Error?.Code);
    }

    [Fact]
    public async Task Order_referencing_another_risk_assessment_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, riskAssessmentId: Guid.NewGuid().ToString()));

        AssertRejected(result, "RISK_APPROVAL_MISMATCH", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Risk_assessment_of_another_plan_is_rejected()
    {
        var approval = Approval.Long(planRiskAssessmentId: RiskAssessmentId.New());

        var result = await Validate(approval, Request(approval));

        AssertRejected(result, "RISK_APPROVAL_MISMATCH", BrokerErrorCategory.Authorization);
    }

    [Theory]
    [InlineData(59, null)]
    [InlineData(60, "RISK_APPROVAL_EXPIRED")]
    [InlineData(600, "RISK_APPROVAL_EXPIRED")]
    public async Task Risk_approval_older_than_the_ttl_is_rejected(int ageSeconds, string? expectedCode)
    {
        var approval = Approval.Long(completedAtUtc: Now.AddSeconds(-ageSeconds));

        var result = await Validate(approval, Request(approval));

        if (expectedCode is null) Assert.True(result.IsEligible, result.Error?.Code);
        else AssertRejected(result, expectedCode, BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Ttl_is_configurable()
    {
        var approval = Approval.Long(completedAtUtc: Now.AddSeconds(-90));

        var result = await Validate(approval, Request(approval), ttlSeconds: 120);

        Assert.True(result.IsEligible, result.Error?.Code);
    }

    [Fact]
    public async Task Risk_approval_without_quantity_or_stop_is_rejected()
    {
        var approval = Approval.Long(withPositionSize: false);

        var result = await Validate(approval, Request(approval));

        AssertRejected(result, "RISK_APPROVAL_INCOMPLETE", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public void Options_validator_rejects_an_out_of_range_ttl()
    {
        var result = new BrokerOptionsValidator().Validate(null, new BrokerOptions { RiskApprovalTtlSeconds = 0 });

        Assert.True(result.Failed);
    }

    private static void AssertRejected(BrokerEligibilityResult result, string code, BrokerErrorCategory category)
    {
        Assert.False(result.IsEligible);
        Assert.Equal(code, result.Error?.Code);
        Assert.Equal(category, result.Error!.Category);
    }

    private static async Task<BrokerEligibilityResult> Validate(Approval approval, BrokerOrderRequest request, decimal minimumStopDistance = 0.10m, int ttlSeconds = 60)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new BrokerOptions { Enabled = true, RequireTradingPlanAndRiskApproval = true, RiskApprovalTtlSeconds = ttlSeconds });
        var validator = new BrokerExecutionValidator(new BrokerAuthorizationPolicy(options), new FixedClock(), options);
        var context = new BrokerExecutionContext(true, "actor", "User", "tenant", "org", [BrokerPermissionNames.ExecuteSimulation], "session", "corr");
        return await validator.ValidateAsync(context, new BrokerOrderExecutionCommand(request, approval.Plan, approval.Risk, BrokerExecutionMode.Simulation), new TestConnector(minimumStopDistance), CancellationToken.None);
    }

    private static BrokerOrderRequest Request(Approval approval, decimal? quantity = null, BrokerOrderSide side = BrokerOrderSide.Buy, decimal? stopLoss = null, string? tradingPlanId = null, string? riskAssessmentId = null) =>
        new(new("exec-1"), "session", new("simulation"), new("account"), "client", "XAUUSD", side, BrokerOrderType.Market, quantity ?? ApprovedQuantity, null, null,
            stopLoss ?? (side == BrokerOrderSide.Buy ? ApprovedStop : 2360m), [], BrokerTimeInForce.Day, null, "key", "corr", "tenant", "org", "actor",
            tradingPlanId ?? approval.Plan.PlanId.Value.ToString(), riskAssessmentId ?? approval.Risk.AssessmentId.Value.ToString(), null, Now);

    private sealed record Approval(TradingPlanResult Plan, RiskAssessmentResult Risk)
    {
        public static Approval Long(decimal quantity = ApprovedQuantity, string riskInstrument = "XAUUSD", RiskAssessmentId? planRiskAssessmentId = null, DateTimeOffset? completedAtUtc = null, bool withPositionSize = true) =>
            Create(MarketDirection.Long, ApprovedStop, quantity, riskInstrument, planRiskAssessmentId, completedAtUtc, withPositionSize);

        public static Approval Short() => Create(MarketDirection.Short, 2360m, ApprovedQuantity, "XAUUSD", null, null, true);

        private static Approval Create(MarketDirection direction, decimal stop, decimal quantity, string riskInstrument, RiskAssessmentId? planRiskAssessmentId, DateTimeOffset? completedAtUtc, bool withPositionSize)
        {
            var decisionId = TradingDecisionId.New();
            var assessmentId = RiskAssessmentId.New();
            var contextId = MarketContextId.New();
            var completed = completedAtUtc ?? Now.AddSeconds(-5);
            var distance = Math.Abs(Entry - stop);
            var stopDistance = new StopDistance(new Price(Entry), new Price(stop), distance, 0.01m, distance / 0.01m, direction);
            var positionSize = withPositionSize
                ? new PositionSizeProposal(quantity, quantity, quantity, new Money(10m, new CurrencyCode("USD")), new Money(10m * quantity, new CurrencyCode("USD")), null, 0.01m, 0.01m, 100m, false)
                : null;
            var risk = new RiskAssessmentResult(assessmentId, decisionId, contextId, new(riskInstrument), Timeframe.M1, RiskStrategy.Conservative, RiskAssessmentStatus.Succeeded, RiskVerdict.Approved,
                null, stopDistance, positionSize, [], null, null, [], [], [], [], [], [], completed.AddSeconds(-1), completed);
            var plan = new TradingPlanResult(TradingPlanId.New(), decisionId, planRiskAssessmentId ?? assessmentId, contextId, new("XAUUSD"), Timeframe.M1,
                direction == MarketDirection.Long ? TradingPlanDirection.Long : TradingPlanDirection.Short, TradingPlanStrategy.DecisionAligned, TradingPlanStatus.Succeeded,
                TradingPlanType.ExecutableCandidate, RiskVerdict.Approved, null, [], null, null, [], null, [], [], [], new PreTradeChecklist([]), [], [], [], [], [], [],
                "Spec 002 test plan.", completed.AddSeconds(-1), completed, Now.AddHours(1));
            return new(plan, risk);
        }
    }

    private sealed class FixedClock : IBrokerClock { public DateTimeOffset UtcNow => Now; }

    private sealed class TestConnector(decimal minimumStopDistance) : IBrokerConnector
    {
        private static readonly BrokerOrderType[] OrderTypes = [BrokerOrderType.Market];

        public BrokerConnectorDescriptor Descriptor => new(new("simulation"), new("test"), "Test", "1", BrokerEnvironment.Test, BrokerExecutionMode.Simulation,
            BrokerCapability.ReadAccounts | BrokerCapability.ReadInstruments | BrokerCapability.SubmitMarketOrders | BrokerCapability.StopLoss | BrokerCapability.TakeProfit,
            [BrokerAssetClass.Commodity], OrderTypes);

        public Task<BrokerHealthResult> GetHealthAsync(BrokerExecutionContext context, CancellationToken cancellationToken) => Task.FromResult(new BrokerHealthResult(new BrokerHealth(Descriptor.ConnectorId, BrokerHealthStatus.Healthy, "ok", DateTimeOffset.UnixEpoch, TimeSpan.Zero), null));
        public Task<IReadOnlyList<BrokerAccount>> GetAccountsAsync(BrokerExecutionContext context, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerAccount>>([new BrokerAccount(new("account"), Descriptor.ConnectorId, "external", "Test", "USD", BrokerAccountType.Demo, BrokerEnvironment.Test, 100, 100, 0, 100, null, 100, true, false, BrokerAccountStatus.Active, DateTimeOffset.UnixEpoch)]);

        public Task<BrokerInstrumentSpecification?> GetInstrumentAsync(BrokerExecutionContext context, BrokerInstrumentQuery query, CancellationToken cancellationToken)
        {
            return Task.FromResult<BrokerInstrumentSpecification?>(new BrokerInstrumentSpecification("XAUUSD", "XAUUSD", BrokerAssetClass.Commodity, "XAU", "USD", 2, 2, 0.01m, 1m, 100m, 0.01m, 100m, 0.01m, minimumStopDistance, [], BrokerMarketStatus.Open, OrderTypes, DateTimeOffset.UnixEpoch));
        }

        public Task<BrokerOrderSubmissionResult> SubmitOrderAsync(BrokerExecutionContext context, BrokerOrderRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException("The validator must never submit orders.");
        public Task<BrokerOrderModificationResult> ModifyOrderAsync(BrokerExecutionContext context, BrokerOrderModificationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BrokerOrderCancellationResult> CancelOrderAsync(BrokerExecutionContext context, BrokerOrderCancellationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BrokerPositionCloseResult> ClosePositionAsync(BrokerExecutionContext context, BrokerPositionCloseRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<BrokerOrder>> GetOrdersAsync(BrokerExecutionContext context, BrokerOrderQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerOrder>>([]);
        public Task<IReadOnlyList<BrokerPosition>> GetPositionsAsync(BrokerExecutionContext context, BrokerPositionQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerPosition>>([]);
    }
}
