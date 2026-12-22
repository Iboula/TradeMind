namespace TradeMind.AI.RiskEngine.Tests;

public sealed class TradingCostSizingTests
{
    private static readonly CurrencyCode Usd = RiskTestData.Usd;

    private static readonly TradingHistoryContext Flat = new(RiskTestData.Instrument, 0, 0);

    private static InstrumentTradingCosts Costs(decimal spreadTicks = 20, decimal commission = 7) =>
        new(spreadTicks, new Money(commission, Usd));

    private static InstrumentRiskSpecification SpecificationWithCosts(InstrumentTradingCosts? costs) =>
        new(RiskTestData.Instrument, Usd, 0.0001m, new Money(10, Usd), 0.01m, 0.01m, 100, null, costs);

    [Fact]
    public async Task Spread_and_commission_are_counted_in_the_risk_per_lot()
    {
        // Stop of 100 ticks at 10 USD = 1000 USD/lot, spread 20 ticks = 200 USD/lot, commission 7 USD/lot.
        var result = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(specification: SpecificationWithCosts(Costs())),
            CancellationToken.None);

        Assert.Equal(RiskVerdict.Approved, result.Verdict);
        var size = result.PositionSize!;
        Assert.Equal(1207m, size.RiskPerQuantityUnit.Amount);
        Assert.Equal(207m, size.TradingCostPerQuantityUnit!.Value.Amount);
        Assert.Equal(0.08m, size.FinalQuantity);
        Assert.Equal(96.56m, size.ActualRisk.Amount);
        Assert.True(size.ActualRisk.Amount <= 100m, "Risk including costs must stay within the 1% budget.");
        Assert.Equal("((StopDistance / TickSize) + SpreadTicks) * TickValue + CommissionPerQuantity", size.Formula);
    }

    [Fact]
    public async Task Zero_costs_give_the_same_size_as_before()
    {
        var result = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(specification: SpecificationWithCosts(Costs(0, 0))),
            CancellationToken.None);

        Assert.Equal(0.1m, result.PositionSize!.FinalQuantity);
        Assert.Equal(100m, result.PositionSize.ActualRisk.Amount);
        Assert.Equal(0m, result.PositionSize.TradingCostPerQuantityUnit!.Value.Amount);
    }

    [Fact]
    public async Task Unknown_costs_keep_the_previous_formula_when_the_profile_allows_it()
    {
        var result = await RiskTestData.Engine().AssessAsync(RiskTestData.Request(), CancellationToken.None);

        Assert.Null(result.PositionSize!.TradingCostPerQuantityUnit);
        Assert.Equal("(StopDistance / TickSize) * TickValue", result.PositionSize.Formula);
    }

    [Fact]
    public async Task Costs_can_turn_an_affordable_minimum_lot_into_a_refusal()
    {
        // 100 USD account, 1% = 1 USD. Stop of 10 ticks = 100 USD/lot, so 0.01 lot risks exactly 1 USD.
        var account = RiskTestData.Account(balance: 100, equity: 100);
        var decision = RiskTestData.Decision(stop: 1.0990m);

        var withoutCosts = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(decision, account: account, specification: SpecificationWithCosts(Costs(0, 0))),
            CancellationToken.None);
        var withCosts = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(decision, account: account, specification: SpecificationWithCosts(Costs(2, 7))),
            CancellationToken.None);

        Assert.Equal(0.01m, withoutCosts.PositionSize!.FinalQuantity);
        Assert.Null(withCosts.PositionSize);
        var error = Assert.Single(withCosts.Errors, e => e.Code == RiskRejectionCode.QuantityBelowMinimum.ToString());
        Assert.Contains("Insufficient capital", error.Message, StringComparison.Ordinal);
        Assert.Contains("1.27 USD including costs", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Capital_profile_for_100_usd_uses_the_validated_thresholds()
    {
        var profile = RiskProfile.FromCapital("small-account", new Money(100, Usd));

        Assert.Equal(1m, profile.MaximumRiskPercentPerTrade);
        Assert.Equal(1m, profile.MaximumRiskAmountPerTrade!.Value.Amount);
        Assert.Equal(3m, profile.DailyLossLimit!.Value.Amount);
        Assert.Equal(10m, profile.MaximumDrawdown!.Value.Amount);
        Assert.Null(profile.WeeklyLossLimit);
        Assert.True(profile.RequireTradingCosts);
    }

    [Theory]
    [InlineData(0, 3, 10)]
    [InlineData(1, 0, 10)]
    [InlineData(1, 3, 101)]
    [InlineData(5, 3, 10)]
    [InlineData(1, 12, 10)]
    public void Capital_profile_rejects_invalid_or_unordered_thresholds(decimal perTrade, decimal daily, decimal drawdown)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            RiskProfile.FromCapital("invalid", new Money(100, Usd), perTrade, daily, drawdown));
    }

    [Fact]
    public void Capital_profile_rejects_a_non_positive_capital()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RiskProfile.FromCapital("invalid", new Money(0, Usd)));
    }

    [Fact]
    public async Task Capital_profile_refuses_to_size_without_known_costs()
    {
        var result = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(
                profile: RiskProfile.FromCapital("small-account", new Money(100, Usd)),
                account: RiskTestData.Account(balance: 100, equity: 100)) with { TradingHistory = Flat },
            CancellationToken.None);

        Assert.Null(result.PositionSize);
        Assert.Contains(result.Errors, e => e.Code == RiskRejectionCode.IncompleteInstrumentSpecification.ToString());
    }

    [Fact]
    public async Task Capital_profile_refuses_an_instrument_whose_minimum_lot_exceeds_one_percent()
    {
        // 100 USD account; 0.01 lot with a 100-tick stop risks 10 USD plus costs, far above 1 USD.
        var result = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(
                profile: RiskProfile.FromCapital("small-account", new Money(100, Usd)),
                account: RiskTestData.Account(balance: 100, equity: 100),
                specification: SpecificationWithCosts(Costs())) with { TradingHistory = Flat },
            CancellationToken.None);

        Assert.Null(result.PositionSize);
        Assert.NotEqual(RiskVerdict.Approved, result.Verdict);
        Assert.Contains(result.Errors, e => e.Code == RiskRejectionCode.QuantityBelowMinimum.ToString());
    }

    [Fact]
    public async Task Capital_profile_does_not_raise_the_trade_risk_after_a_loss()
    {
        // After a 5 USD drawdown the per-trade budget stays capped at 1 USD: no recovery sizing.
        var profile = RiskProfile.FromCapital("small-account", new Money(100, Usd));
        var decision = RiskTestData.Decision(stop: 1.0990m);
        var result = await RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(
                decision,
                profile: profile,
                account: RiskTestData.Account(balance: 95, equity: 95, drawdown: 5),
                specification: SpecificationWithCosts(Costs(0, 0))) with { TradingHistory = Flat },
            CancellationToken.None);

        Assert.Null(result.PositionSize);
        Assert.Contains(result.Errors, e => e.Code == RiskRejectionCode.QuantityBelowMinimum.ToString());
    }

    [Fact]
    public void Costs_reject_negative_values_and_foreign_commission_currency()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InstrumentTradingCosts(-1, new Money(0, Usd)));
        Assert.ThrowsAny<ArgumentException>(() => new InstrumentTradingCosts(0, new Money(-1, Usd)));
        Assert.Throws<ArgumentException>(() => SpecificationWithCosts(new InstrumentTradingCosts(0, new Money(1, new CurrencyCode("EUR")))));
    }
}
