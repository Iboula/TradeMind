using Microsoft.Extensions.Logging.Abstractions;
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
using TradeMind.Observability.Abstractions;

namespace TradeMind.Brokers.Application.Tests;

// Spec 002: the order must match the risk approval reloaded from the store.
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

        AssertRejected(result, "RISK_APPROVAL_MISMATCH", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Order_without_plan_and_risk_identifiers_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, tradingPlanId: "", riskAssessmentId: ""));

        AssertRejected(result, "PLAN_AND_RISK_REQUIRED", BrokerErrorCategory.Validation);
    }

    [Fact]
    public async Task Unknown_risk_assessment_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval, riskAssessmentId: Guid.NewGuid().ToString()));

        AssertRejected(result, "RISK_APPROVAL_NOT_FOUND", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Approval_that_was_never_stored_is_rejected()
    {
        var approval = Approval.Long();

        var result = await Validate(approval, Request(approval), store: new InMemoryRiskApprovalStore());

        AssertRejected(result, "RISK_APPROVAL_NOT_FOUND", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Approval_of_another_tenant_is_not_visible()
    {
        var approval = Approval.Long();
        var store = new InMemoryRiskApprovalStore();
        await store.SaveAsync(RiskApproval.Create("other-tenant", approval.Plan, approval.Risk, Now), CancellationToken.None);

        var result = await Validate(approval, Request(approval), store: store);

        AssertRejected(result, "RISK_APPROVAL_NOT_FOUND", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Tampered_approval_is_rejected()
    {
        var approval = Approval.Long();
        var stored = RiskApproval.Create("tenant", approval.Plan, approval.Risk, Now);
        var tampered = stored with { ApprovedQuantity = 5m };

        var result = await Validate(approval, Request(approval, quantity: 5m), store: new FixedStore(tampered));

        AssertRejected(result, "RISK_APPROVAL_TAMPERED", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Plan_and_risk_objects_supplied_by_the_caller_are_ignored()
    {
        var approval = Approval.Long(quantity: 0.01m);
        var forged = Approval.Long(quantity: 1m);
        var forgedCommandRisk = forged.Risk;

        var result = await Validate(approval, Request(approval, quantity: 1m), commandRisk: forgedCommandRisk, commandPlan: forged.Plan);

        AssertRejected(result, "QUANTITY_EXCEEDS_RISK_APPROVAL", BrokerErrorCategory.InvalidQuantity);
    }

    [Fact]
    public async Task Approval_used_by_another_order_is_rejected_but_the_same_order_may_replay()
    {
        var approval = Approval.Long();
        var store = new InMemoryRiskApprovalStore();
        await store.SaveAsync(RiskApproval.Create("tenant", approval.Plan, approval.Risk, Now), CancellationToken.None);
        var first = Request(approval);
        await store.TryConsumeAsync("tenant", approval.Risk.AssessmentId.Value, RiskApproval.ConsumerKey(first), Now, CancellationToken.None);

        var replay = await Validate(approval, first, store: store);
        var other = await Validate(approval, Request(approval, idempotencyKey: "another-key"), store: store);

        Assert.True(replay.IsEligible, replay.Error?.Code);
        AssertRejected(other, "RISK_APPROVAL_ALREADY_USED", BrokerErrorCategory.Authorization);
    }

    [Fact]
    public async Task Missing_store_fails_closed()
    {
        var approval = Approval.Long();
        var options = Microsoft.Extensions.Options.Options.Create(new BrokerOptions { Enabled = true, RequireTradingPlanAndRiskApproval = true });
        var validator = new BrokerExecutionValidator(new BrokerAuthorizationPolicy(options), new FixedClock(), options, killSwitchStore: TestKillSwitches.Clear());

        var result = await validator.ValidateAsync(Context(), new BrokerOrderExecutionCommand(Request(approval), approval.Plan, approval.Risk, BrokerExecutionMode.Simulation), new TestConnector(0.10m), CancellationToken.None);

        Assert.False(result.IsEligible);
        Assert.Equal("RISK_APPROVAL_STORE_UNAVAILABLE", result.Error?.Code);
    }

    [Fact]
    public async Task Registrar_only_stores_executable_plans_with_an_approved_risk()
    {
        var store = new InMemoryRiskApprovalStore();
        var registrar = new RiskApprovalRegistrar(store, new FixedClock());
        var approved = Approval.Long();
        var mismatched = Approval.Long(planRiskAssessmentId: RiskAssessmentId.New());

        var stored = await registrar.RegisterAsync("tenant", approved.Plan, approved.Risk, CancellationToken.None);
        var refused = await registrar.RegisterAsync("tenant", mismatched.Plan, mismatched.Risk, CancellationToken.None);

        Assert.NotNull(stored);
        Assert.True(stored!.IsIntact());
        Assert.Null(refused);
        Assert.NotNull(await store.FindAsync("tenant", approved.Risk.AssessmentId.Value, CancellationToken.None));
        Assert.Null(await store.FindAsync("tenant", mismatched.Risk.AssessmentId.Value, CancellationToken.None));
    }

    [Fact]
    public void Content_hash_ignores_decimal_scale_and_sub_millisecond_time()
    {
        var approval = RiskApproval.Create("tenant", Approval.Long().Plan, Approval.Long().Risk, Now.AddTicks(1234));
        var roundTripped = approval with { ApprovedQuantity = approval.ApprovedQuantity * 1.0000m, ApprovedStop = decimal.Parse("2340.000000", System.Globalization.CultureInfo.InvariantCulture) };

        Assert.True(roundTripped.IsIntact());
        Assert.False((approval with { ApprovedStop = 2339m }).IsIntact());
    }

    [Fact]
    public async Task Store_refuses_a_different_approval_with_the_same_id()
    {
        var approval = Approval.Long();
        var store = new InMemoryRiskApprovalStore();
        var stored = RiskApproval.Create("tenant", approval.Plan, approval.Risk, Now);
        await store.SaveAsync(stored, CancellationToken.None);
        await store.SaveAsync(stored, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(RiskApproval.Create("tenant", approval.Plan, approval.Risk, Now.AddSeconds(1)), CancellationToken.None));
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

    [Fact]
    public async Task Service_consumes_an_approval_once_and_replays_the_same_order()
    {
        var approval = Approval.Long();
        var (service, connector, store) = await CreateService(approval);

        var first = await service.SubmitOrderAsync(Context(), Command(approval, Request(approval)), CancellationToken.None);
        var replay = await service.SubmitOrderAsync(Context(), Command(approval, Request(approval)), CancellationToken.None);
        var second = await service.SubmitOrderAsync(Context(), Command(approval, Request(approval, idempotencyKey: "another-key")), CancellationToken.None);

        Assert.Equal(BrokerExecutionResultStatus.Accepted, first.Status);
        Assert.Equal(BrokerExecutionResultStatus.Replayed, replay.Status);
        Assert.Equal(BrokerExecutionResultStatus.Rejected, second.Status);
        Assert.Equal("RISK_APPROVAL_ALREADY_USED", second.Error?.Code);
        Assert.Equal(1, connector.SubmitCalls);
        Assert.NotNull((await store.FindAsync("tenant", approval.Risk.AssessmentId.Value, CancellationToken.None))!.ConsumedAtUtc);
    }

    [Fact]
    public async Task Concurrent_orders_on_one_approval_reach_the_broker_once()
    {
        var approval = Approval.Long();
        var (service, connector, _) = await CreateService(approval);

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            service.SubmitOrderAsync(Context(), Command(approval, Request(approval, idempotencyKey: "key-" + index)), CancellationToken.None)));

        Assert.Single(results, result => result.Status == BrokerExecutionResultStatus.Accepted);
        Assert.All(results.Where(result => result.Status != BrokerExecutionResultStatus.Accepted), result => Assert.Equal("RISK_APPROVAL_ALREADY_USED", result.Error?.Code));
        Assert.Equal(1, connector.SubmitCalls);
    }

    [Fact]
    public async Task Audit_records_approved_and_requested_values()
    {
        var approval = Approval.Long();
        var audit = new RecordingAudit();
        var (service, _, _) = await CreateService(approval, audit);

        await service.SubmitOrderAsync(Context(), Command(approval, Request(approval, quantity: 0.02m)), CancellationToken.None);

        var entry = Assert.Single(audit.Entries);
        Assert.Equal("QUANTITY_EXCEEDS_RISK_APPROVAL", entry.Metadata["decision_code"]);
        Assert.Equal("0.02", entry.Metadata["requested_quantity"]);
        Assert.Equal("0.01", entry.Metadata["approved_quantity"]);
        Assert.Equal("2340.00", entry.Metadata["requested_stop_loss"]);
        Assert.Equal("2340.00", entry.Metadata["approved_stop_loss"]);
        Assert.Equal(approval.Risk.AssessmentId.Value.ToString(), entry.Metadata["risk_assessment_id"]);
        Assert.Equal(64, entry.Metadata["approval_hash"].Length);
        Assert.Equal(approval.Plan.PlanId.Value.ToString(), entry.TradingPlanId);
    }

    private static async Task<(BrokerExecutionService Service, TestConnector Connector, InMemoryRiskApprovalStore Store)> CreateService(Approval approval, RecordingAudit? audit = null)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new BrokerOptions { Enabled = true, RequireTradingPlanAndRiskApproval = true, MaximumConcurrentExecutions = 16 });
        var store = new InMemoryRiskApprovalStore();
        await store.SaveAsync(RiskApproval.Create("tenant", approval.Plan, approval.Risk, Now), CancellationToken.None);
        var connector = new TestConnector(0.10m);
        var clock = new FixedClock();
        var authorization = new BrokerAuthorizationPolicy(options);
        var service = new BrokerExecutionService(new BrokerConnectorRegistry([connector]), new BrokerExecutionValidator(authorization, clock, options, approvalStore: store, killSwitchStore: TestKillSwitches.Clear()), authorization,
            new InMemoryBrokerIdempotencyStore(), new NoOpBrokerExecutionRecordWriter(), audit ?? new RecordingAudit(), clock, new NoOpTelemetry(), new NoOpMetrics(), options,
            NullLogger<BrokerExecutionService>.Instance, riskApprovalStore: store);
        return (service, connector, store);
    }

    private static BrokerOrderExecutionCommand Command(Approval approval, BrokerOrderRequest request) => new(request, approval.Plan, approval.Risk, BrokerExecutionMode.Simulation);

    private sealed class RecordingAudit : IBrokerAuditWriter
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<BrokerAuditEntry> entries = new();
        public IReadOnlyCollection<BrokerAuditEntry> Entries => entries.ToArray();
        public Task WriteAsync(BrokerAuditEntry entry, CancellationToken cancellationToken)
        {
            entries.Enqueue(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpTelemetry : ITradeMindTelemetry { public ITradeMindActivity StartActivity(TelemetryOperation operation, TelemetryContext? context = null, IReadOnlyCollection<TelemetryLink>? links = null) => new ActivityStub(); public void EnrichCurrent(TelemetryContext context) { } }
    private sealed class ActivityStub : ITradeMindActivity { public bool IsRecording => false; public string? TraceId => null; public string? SpanId => null; public void Dispose() { } public void RecordException(Exception exception) { } public void SetOutcome(TelemetryOutcome outcome) { } public void SetTag(string name, string? value) { } public void SetTag(string name, long? value) { } }
    private sealed class NoOpMetrics : ITradeMindMetrics { public void IncrementCounter(string name, long value, MetricDimensions dimensions) { } public void RecordDuration(string name, TimeSpan duration, MetricDimensions dimensions) { } public void SetActiveExecutionSessions(long value) { } }

    private static void AssertRejected(BrokerEligibilityResult result, string code, BrokerErrorCategory category)
    {
        Assert.False(result.IsEligible);
        Assert.Equal(code, result.Error?.Code);
        Assert.Equal(category, result.Error!.Category);
    }

    private static async Task<BrokerEligibilityResult> Validate(Approval approval, BrokerOrderRequest request, decimal minimumStopDistance = 0.10m, int ttlSeconds = 60, IRiskApprovalStore? store = null, TradingPlanResult? commandPlan = null, RiskAssessmentResult? commandRisk = null)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new BrokerOptions { Enabled = true, RequireTradingPlanAndRiskApproval = true, RiskApprovalTtlSeconds = ttlSeconds });
        if (store is null)
        {
            var registered = new InMemoryRiskApprovalStore();
            await registered.SaveAsync(RiskApproval.Create("tenant", approval.Plan, approval.Risk, Now), CancellationToken.None);
            store = registered;
        }

        var validator = new BrokerExecutionValidator(new BrokerAuthorizationPolicy(options), new FixedClock(), options, approvalStore: store, killSwitchStore: TestKillSwitches.Clear());
        return await validator.ValidateAsync(Context(), new BrokerOrderExecutionCommand(request, commandPlan ?? approval.Plan, commandRisk ?? approval.Risk, BrokerExecutionMode.Simulation), new TestConnector(minimumStopDistance), CancellationToken.None);
    }

    private static BrokerExecutionContext Context() => new(true, "actor", "User", "tenant", "org", [BrokerPermissionNames.ExecuteSimulation], "session", "corr");

    private static BrokerOrderRequest Request(Approval approval, decimal? quantity = null, BrokerOrderSide side = BrokerOrderSide.Buy, decimal? stopLoss = null, string? tradingPlanId = null, string? riskAssessmentId = null, string idempotencyKey = "key") =>
        new(new("exec-1"), "session", new("simulation"), new("account"), "client", "XAUUSD", side, BrokerOrderType.Market, quantity ?? ApprovedQuantity, null, null,
            stopLoss ?? (side == BrokerOrderSide.Buy ? ApprovedStop : 2360m), [], BrokerTimeInForce.Day, null, idempotencyKey, "corr", "tenant", "org", "actor",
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
            var risk = new RiskAssessmentResult(assessmentId, decisionId.Value, contextId.Value, new(riskInstrument), Timeframe.M1, RiskStrategy.Conservative, RiskAssessmentStatus.Succeeded, RiskVerdict.Approved,
                null, stopDistance, positionSize, [], null, null, [], [], [], [], completed.AddSeconds(-1), completed);
            var plan = new TradingPlanResult(TradingPlanId.New(), decisionId, planRiskAssessmentId ?? assessmentId, contextId, new("XAUUSD"), Timeframe.M1,
                direction == MarketDirection.Long ? TradingPlanDirection.Long : TradingPlanDirection.Short, TradingPlanStrategy.DecisionAligned, TradingPlanStatus.Succeeded,
                TradingPlanType.ExecutableCandidate, RiskVerdict.Approved, null, [], null, null, [], null, [], [], [], new PreTradeChecklist([]), [], [], [], [], [], [],
                "Spec 002 test plan.", completed.AddSeconds(-1), completed, Now.AddHours(1));
            return new(plan, risk);
        }
    }

    private sealed class FixedClock : IBrokerClock { public DateTimeOffset UtcNow => Now; }

    private sealed class FixedStore(RiskApproval approval) : IRiskApprovalStore
    {
        public Task SaveAsync(RiskApproval value, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<RiskApproval?> FindAsync(string tenantId, Guid riskAssessmentId, CancellationToken cancellationToken) => Task.FromResult<RiskApproval?>(approval);
        public Task<RiskApprovalConsumption> TryConsumeAsync(string tenantId, Guid riskAssessmentId, string consumerKey, DateTimeOffset consumedAtUtc, CancellationToken cancellationToken) => Task.FromResult(RiskApprovalConsumption.Consumed);
    }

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

        private int submitCalls;
        public int SubmitCalls => submitCalls;

        public Task<BrokerOrderSubmissionResult> SubmitOrderAsync(BrokerExecutionContext context, BrokerOrderRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref submitCalls);
            var order = new BrokerOrder(new("order-" + request.ClientOrderId), request.ExecutionId, request.ConnectorId, request.AccountId, request.ClientOrderId, request.Instrument, request.Side, request.OrderType, request.Quantity, request.Quantity, null, Entry, BrokerOrderStatus.Filled, request.TimeInForce, request.CreatedAtUtc, Now);
            return Task.FromResult(new BrokerOrderSubmissionResult(order, new BrokerExecution(request.ExecutionId, order.OrderId, request.ConnectorId, request.AccountId, BrokerOrderStatus.Filled, request.Quantity, Entry, Now), null));
        }
        public Task<BrokerOrderModificationResult> ModifyOrderAsync(BrokerExecutionContext context, BrokerOrderModificationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BrokerOrderCancellationResult> CancelOrderAsync(BrokerExecutionContext context, BrokerOrderCancellationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BrokerPositionCloseResult> ClosePositionAsync(BrokerExecutionContext context, BrokerPositionCloseRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<BrokerOrder>> GetOrdersAsync(BrokerExecutionContext context, BrokerOrderQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerOrder>>([]);
        public Task<IReadOnlyList<BrokerPosition>> GetPositionsAsync(BrokerExecutionContext context, BrokerPositionQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerPosition>>([]);
    }
}
