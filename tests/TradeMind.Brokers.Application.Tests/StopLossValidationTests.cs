using Microsoft.Extensions.Options;
using TradeMind.AI.Context.Domain;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.AI.TradingDecisions.Domain;
using TradeMind.Brokers.Application.Abstractions;
using TradeMind.Brokers.Application.Execution;
using TradeMind.Brokers.Application.LiveSafety;
using TradeMind.Brokers.Application.Options;
using TradeMind.Brokers.Domain;
using TradeMind.Market.Abstractions;

namespace TradeMind.Brokers.Application.Tests;

public sealed class StopLossValidationTests
{
    [Theory]
    [InlineData(BrokerOrderType.Market)]
    [InlineData(BrokerOrderType.Limit)]
    [InlineData(BrokerOrderType.Stop)]
    [InlineData(BrokerOrderType.StopLimit)]
    public async Task Order_without_stop_loss_is_rejected_for_every_order_type(BrokerOrderType orderType)
    {
        var connector = new ConfigurableConnector();
        var price = orderType == BrokerOrderType.Market ? (decimal?)null : 2000m;
        var stopPrice = orderType is BrokerOrderType.Stop or BrokerOrderType.StopLimit ? 2000m : (decimal?)null;

        var result = await Validate(connector, Request(orderType, BrokerOrderSide.Buy, price, stopPrice, stopLoss: null));

        AssertRejected(result, "STOP_LOSS_REQUIRED");
        Assert.Equal(0, connector.InstrumentCalls);
    }

    [Fact]
    public async Task Stop_loss_requirement_is_not_relaxed_when_plan_and_risk_approval_is_disabled()
    {
        var result = await Validate(new ConfigurableConnector(), Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, stopLoss: null), requirePlan: false);

        AssertRejected(result, "STOP_LOSS_REQUIRED");
    }

    [Theory]
    [InlineData(BrokerOrderSide.Buy, 2000, 2000)]
    [InlineData(BrokerOrderSide.Buy, 2000, 2001)]
    [InlineData(BrokerOrderSide.Sell, 2000, 2000)]
    [InlineData(BrokerOrderSide.Sell, 2000, 1999)]
    public async Task Stop_loss_on_the_wrong_side_of_the_reference_price_is_rejected(BrokerOrderSide side, int reference, int stopLoss)
    {
        var result = await Validate(new ConfigurableConnector(), Request(BrokerOrderType.Limit, side, reference, null, stopLoss));

        AssertRejected(result, "STOP_LOSS_WRONG_SIDE");
    }

    [Fact]
    public async Task Stop_loss_closer_than_the_broker_minimum_distance_is_rejected()
    {
        var connector = new ConfigurableConnector { MinimumStopDistance = 0.50m };

        var result = await Validate(connector, Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1999.60m));

        AssertRejected(result, "STOP_LOSS_TOO_CLOSE");
    }

    [Fact]
    public async Task Stop_loss_exactly_at_the_broker_minimum_distance_is_accepted()
    {
        var connector = new ConfigurableConnector { MinimumStopDistance = 0.50m };

        var result = await Validate(connector, Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1999.50m));

        Assert.True(result.IsEligible, result.Error?.Code);
    }

    [Fact]
    public async Task Stop_order_uses_its_trigger_price_as_reference()
    {
        var result = await Validate(new ConfigurableConnector(), Request(BrokerOrderType.Stop, BrokerOrderSide.Sell, null, 1990m, 1995m));

        Assert.True(result.IsEligible, result.Error?.Code);
    }

    [Fact]
    public async Task Market_order_without_an_approved_entry_is_rejected()
    {
        var result = await Validate(new ConfigurableConnector(), Request(BrokerOrderType.Market, BrokerOrderSide.Buy, null, null, 1990m));

        AssertRejected(result, "REFERENCE_PRICE_UNAVAILABLE");
    }

    [Fact]
    public async Task Market_order_is_checked_against_the_entry_approved_by_the_risk_engine()
    {
        var connector = new ConfigurableConnector();
        var risk = RiskWithEntry(entry: 2000m, stop: 1990m);

        var valid = await Validate(connector, Request(BrokerOrderType.Market, BrokerOrderSide.Buy, null, null, 1990m), risk: risk);
        var wrongSide = await Validate(connector, Request(BrokerOrderType.Market, BrokerOrderSide.Buy, null, null, 2005m), risk: risk);

        Assert.True(valid.IsEligible, valid.Error?.Code);
        AssertRejected(wrongSide, "STOP_LOSS_WRONG_SIDE");
    }

    [Fact]
    public async Task Connector_without_stop_loss_capability_cannot_open_positions()
    {
        var connector = new ConfigurableConnector { SupportsStopLoss = false };

        var result = await Validate(connector, Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1990m));

        Assert.False(result.IsEligible);
        Assert.Equal("STOP_LOSS_UNSUPPORTED", result.Error?.Code);
        Assert.Equal(BrokerErrorCategory.UnsupportedCapability, result.Error!.Category);
    }

    [Fact]
    public async Task Only_stop_losses_on_the_correct_side_and_at_least_the_minimum_distance_are_accepted()
    {
        const decimal reference = 2000m;
        const decimal minimumDistance = 0.30m;
        var connector = new ConfigurableConnector { MinimumStopDistance = minimumDistance };

        foreach (var side in new[] { BrokerOrderSide.Buy, BrokerOrderSide.Sell })
        {
            for (var offset = -2.00m; offset <= 2.00m; offset += 0.05m)
            {
                var stopLoss = reference + offset;
                var protects = side == BrokerOrderSide.Buy ? stopLoss < reference : stopLoss > reference;
                var expected = protects && Math.Abs(offset) >= minimumDistance;

                var result = await Validate(connector, Request(BrokerOrderType.Limit, side, reference, null, stopLoss));

                Assert.True(expected == result.IsEligible, $"side={side} stopLoss={stopLoss} code={result.Error?.Code}");
            }
        }
    }

    // Spec 005: kill switches block every new order, whatever the execution mode.
    [Theory]
    [InlineData(KillSwitchScope.Global, KillSwitchKey.GlobalValue)]
    [InlineData(KillSwitchScope.Tenant, "tenant")]
    [InlineData(KillSwitchScope.Broker, "simulation")]
    [InlineData(KillSwitchScope.Account, "account")]
    [InlineData(KillSwitchScope.Instrument, "xauusd")]
    [InlineData(KillSwitchScope.ExecutionSession, "session")]
    public async Task Active_kill_switch_on_any_order_scope_blocks_the_order(KillSwitchScope scope, string value)
    {
        var killSwitches = TestKillSwitches.Clear();
        await killSwitches.EnableAsync(new KillSwitchKey(scope, value), "operator", "test");
        var connector = new ConfigurableConnector();

        var result = await Validate(connector, Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1990m), killSwitches: killSwitches);

        Assert.False(result.IsEligible);
        Assert.Equal("KILL_SWITCH_ACTIVE", result.Error?.Code);
        Assert.Equal(BrokerErrorCategory.Authorization, result.Error!.Category);
        Assert.Equal(0, connector.InstrumentCalls);
    }

    [Fact]
    public async Task Emergency_stop_takes_precedence_and_survives_an_ordinary_disable()
    {
        var killSwitches = TestKillSwitches.Clear();
        await killSwitches.EnableAsync(new KillSwitchKey(KillSwitchScope.Instrument, "XAUUSD"), "operator", "test");
        await killSwitches.EmergencyStopAsync(new KillSwitchKey(KillSwitchScope.Account, "account"), "operator", "drawdown");
        await Assert.ThrowsAsync<InvalidOperationException>(() => killSwitches.DisableAsync(new KillSwitchKey(KillSwitchScope.Account, "account"), "bot", "auto resume"));

        var result = await Validate(new ConfigurableConnector(), Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1990m), killSwitches: killSwitches);

        Assert.Equal("EMERGENCY_STOP_ACTIVE", result.Error?.Code);
    }

    [Fact]
    public async Task Operator_emergency_stop_blocks_the_next_order_until_an_audited_reactivation()
    {
        var killSwitches = TestKillSwitches.Clear();
        var operators = new InMemoryOperatorActionService(killSwitches, TimeProvider.System, new NoOpAudit());
        await operators.ApplyAsync(new OperatorActionRequest("action-1", OperatorActionType.EmergencyStop, "tenant", "operator", "BrokerOperator", "tenant=tenant", "Manual stop"));
        var request = Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1990m);

        var blocked = await Validate(new ConfigurableConnector(), request, killSwitches: killSwitches);
        await killSwitches.ReactivateEmergencyStoppedAsync(new KillSwitchKey(KillSwitchScope.Tenant, "tenant"), "operator", "Reviewed", explicitlyAudited: true);
        var resumed = await Validate(new ConfigurableConnector(), request, killSwitches: killSwitches);

        Assert.Equal("EMERGENCY_STOP_ACTIVE", blocked.Error?.Code);
        Assert.True(resumed.IsEligible, resumed.Error?.Code);
    }

    [Fact]
    public async Task Missing_or_failing_kill_switch_store_fails_closed()
    {
        var request = Request(BrokerOrderType.Limit, BrokerOrderSide.Buy, 2000m, null, 1990m);

        var missing = await Validate(new ConfigurableConnector(), request, killSwitches: null, withKillSwitches: false);
        var failing = await Validate(new ConfigurableConnector(), request, killSwitches: new FailingKillSwitchStore());

        Assert.Equal("KILL_SWITCH_UNAVAILABLE", missing.Error?.Code);
        Assert.Equal("KILL_SWITCH_UNAVAILABLE", failing.Error?.Code);
    }

    private static async Task<BrokerEligibilityResult> Validate(ConfigurableConnector connector, BrokerOrderRequest request, bool requirePlan = false, RiskAssessmentResult? risk = null, IKillSwitchStore? killSwitches = null, bool withKillSwitches = true)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new BrokerOptions { Enabled = true, RequireTradingPlanAndRiskApproval = requirePlan });
        var validator = new BrokerExecutionValidator(new BrokerAuthorizationPolicy(options), new FixedClock(), options, killSwitchStore: withKillSwitches ? killSwitches ?? TestKillSwitches.Clear() : null);
        var context = new BrokerExecutionContext(true, "actor", "User", "tenant", "org", [BrokerPermissionNames.ExecuteSimulation], "session", "corr");
        return await validator.ValidateAsync(context, new BrokerOrderExecutionCommand(request, null, risk, BrokerExecutionMode.Simulation), connector, CancellationToken.None);
    }

    private static void AssertRejected(BrokerEligibilityResult result, string code)
    {
        Assert.False(result.IsEligible);
        Assert.Equal(code, result.Error?.Code);
        Assert.Equal(BrokerErrorCategory.Validation, result.Error!.Category);
    }

    private static BrokerOrderRequest Request(BrokerOrderType orderType, BrokerOrderSide side, decimal? requestedPrice, decimal? stopPrice, decimal? stopLoss) =>
        new(new("exec-1"), "session", new("simulation"), new("account"), "client", "XAUUSD", side, orderType, 0.01m, requestedPrice, stopPrice, stopLoss, [],
            BrokerTimeInForce.Day, null, "key", "corr", "tenant", "org", "actor", null, null, null, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    private static RiskAssessmentResult RiskWithEntry(decimal entry, decimal stop)
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var distance = new StopDistance(new Price(entry), new Price(stop), Math.Abs(entry - stop), 0.01m, Math.Abs(entry - stop) / 0.01m, entry > stop ? MarketDirection.Long : MarketDirection.Short);
        return new(RiskAssessmentId.New(), Guid.NewGuid(), Guid.NewGuid(), new("XAUUSD"), Timeframe.M1, RiskStrategy.Conservative, RiskAssessmentStatus.Succeeded, RiskVerdict.Approved,
            null, distance, null, [], null, null, [], [], [], [], now.AddMinutes(-1), now);
    }

    private sealed class FixedClock : IBrokerClock { public DateTimeOffset UtcNow => new(2026, 1, 1, 0, 0, 1, TimeSpan.Zero); }

    private sealed class NoOpAudit : ICriticalAuditWriter
    {
        public Task WriteAsync(CriticalAuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FailingKillSwitchStore : IKillSwitchStore
    {
        public Task<KillSwitchSnapshot> GetAsync(KillSwitchKey key, CancellationToken cancellationToken = default) => throw new TimeoutException("store down");
        public Task<KillSwitchSnapshot> DisableAsync(KillSwitchKey key, string actorId, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<KillSwitchSnapshot> EnableAsync(KillSwitchKey key, string actorId, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<KillSwitchSnapshot> EmergencyStopAsync(KillSwitchKey key, string actorId, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<KillSwitchSnapshot> ReactivateEmergencyStoppedAsync(KillSwitchKey key, string actorId, string reason, bool explicitlyAudited, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ConfigurableConnector : IBrokerConnector
    {
        private static readonly BrokerOrderType[] OrderTypes = [BrokerOrderType.Market, BrokerOrderType.Limit, BrokerOrderType.Stop, BrokerOrderType.StopLimit];

        public decimal MinimumStopDistance { get; init; }
        public bool SupportsStopLoss { get; init; } = true;
        public int InstrumentCalls { get; private set; }

        public BrokerConnectorDescriptor Descriptor => new(new("simulation"), new("test"), "Test", "1", BrokerEnvironment.Test, BrokerExecutionMode.Simulation,
            BrokerCapability.ReadAccounts | BrokerCapability.ReadInstruments | BrokerCapability.SubmitMarketOrders | BrokerCapability.SubmitLimitOrders | BrokerCapability.SubmitStopOrders
                | (SupportsStopLoss ? BrokerCapability.StopLoss : BrokerCapability.None),
            [BrokerAssetClass.Commodity], OrderTypes);

        public Task<BrokerHealthResult> GetHealthAsync(BrokerExecutionContext context, CancellationToken cancellationToken) => Task.FromResult(new BrokerHealthResult(new BrokerHealth(Descriptor.ConnectorId, BrokerHealthStatus.Healthy, "ok", DateTimeOffset.UnixEpoch, TimeSpan.Zero), null));
        public Task<IReadOnlyList<BrokerAccount>> GetAccountsAsync(BrokerExecutionContext context, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerAccount>>([new BrokerAccount(new("account"), Descriptor.ConnectorId, "external", "Test", "USD", BrokerAccountType.Demo, BrokerEnvironment.Test, 100, 100, 0, 100, null, 100, true, false, BrokerAccountStatus.Active, DateTimeOffset.UnixEpoch)]);

        public Task<BrokerInstrumentSpecification?> GetInstrumentAsync(BrokerExecutionContext context, BrokerInstrumentQuery query, CancellationToken cancellationToken)
        {
            InstrumentCalls++;
            return Task.FromResult<BrokerInstrumentSpecification?>(new BrokerInstrumentSpecification("XAUUSD", "XAUUSD", BrokerAssetClass.Commodity, "XAU", "USD", 2, 2, 0.01m, 1m, 100m, 0.01m, 100m, 0.01m, MinimumStopDistance, [], BrokerMarketStatus.Open, OrderTypes, DateTimeOffset.UnixEpoch));
        }

        public Task<BrokerOrderSubmissionResult> SubmitOrderAsync(BrokerExecutionContext context, BrokerOrderRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException("The validator must never submit orders.");
        public Task<BrokerOrderModificationResult> ModifyOrderAsync(BrokerExecutionContext context, BrokerOrderModificationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BrokerOrderCancellationResult> CancelOrderAsync(BrokerExecutionContext context, BrokerOrderCancellationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BrokerPositionCloseResult> ClosePositionAsync(BrokerExecutionContext context, BrokerPositionCloseRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<BrokerOrder>> GetOrdersAsync(BrokerExecutionContext context, BrokerOrderQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerOrder>>([]);
        public Task<IReadOnlyList<BrokerPosition>> GetPositionsAsync(BrokerExecutionContext context, BrokerPositionQuery query, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BrokerPosition>>([]);
    }
}
