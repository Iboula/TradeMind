namespace TradeMind.AI.RiskEngine.Tests;

// Spec 005: no averaging down, no pyramiding, a pause after a losing streak, no martingale.
public sealed class TradingDisciplineTests
{
    private static readonly CurrencyCode Usd = RiskTestData.Usd;

    // 10 000 USD account, discipline rules on, 1% = 100 USD per trade; the default stop risks 1000 USD per lot.
    private static RiskProfile DisciplinedProfile(int maximumLosses = 3) => new(
        "disciplined",
        Usd,
        1,
        new Money(200, Usd),
        new Money(500, Usd),
        null,
        new Money(1000, Usd),
        additionalLimits: [],
        maximumPositionsPerInstrument: 1,
        maximumConsecutiveLosses: maximumLosses,
        forbidRiskIncreaseAfterLoss: true);

    private static TradingHistoryContext History(
        int openPositions = 0,
        int consecutiveLosses = 0,
        bool lastWasLoss = false,
        decimal? lastRisk = null) =>
        new(RiskTestData.Instrument, openPositions, consecutiveLosses, lastWasLoss, lastRisk is { } value ? new Money(value, Usd) : null);

    private static Task<RiskAssessmentResult> Assess(RiskProfile profile, TradingHistoryContext? history) =>
        RiskTestData.Engine().AssessAsync(
            RiskTestData.Request(profile: profile) with { TradingHistory = history },
            CancellationToken.None);

    private static void AssertRejected(RiskAssessmentResult result, RiskRejectionCode code)
    {
        Assert.Null(result.PositionSize);
        Assert.NotEqual(RiskVerdict.Approved, result.Verdict);
        Assert.Contains(result.Errors, error => error.Code == code.ToString());
    }

    [Fact]
    public async Task Clean_history_sizes_normally()
    {
        var result = await Assess(DisciplinedProfile(), History());

        Assert.Equal(RiskVerdict.Approved, result.Verdict);
        Assert.Equal(0.1m, result.PositionSize!.FinalQuantity);
    }

    [Fact]
    public async Task Missing_history_is_refused_when_the_profile_needs_it()
    {
        AssertRejected(await Assess(DisciplinedProfile(), null), RiskRejectionCode.TradingHistoryRequired);
    }

    [Fact]
    public async Task Profile_without_discipline_rules_ignores_missing_history()
    {
        var result = await Assess(RiskTestData.Profile(), null);

        Assert.Equal(RiskVerdict.Approved, result.Verdict);
    }

    [Fact]
    public async Task History_for_another_instrument_is_refused()
    {
        var other = new TradingHistoryContext(new Instrument("XAUUSD"), 0, 0);

        AssertRejected(await Assess(DisciplinedProfile(), other), RiskRejectionCode.InstrumentMismatch);
    }

    [Fact]
    public async Task Open_position_on_the_instrument_blocks_averaging_down_and_pyramiding()
    {
        AssertRejected(await Assess(DisciplinedProfile(), History(openPositions: 1)), RiskRejectionCode.PositionAlreadyOpen);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    public async Task Losing_streak_pauses_trading(int losses, bool paused)
    {
        var result = await Assess(DisciplinedProfile(), History(consecutiveLosses: losses));

        if (paused)
        {
            AssertRejected(result, RiskRejectionCode.ConsecutiveLossLimitReached);
        }
        else
        {
            Assert.NotNull(result.PositionSize);
        }
    }

    [Fact]
    public async Task After_a_loss_the_next_trade_never_risks_more_than_the_losing_one()
    {
        // Budget would be 100 USD; the last losing trade risked 50 USD, so the next one is capped at 50.
        var result = await Assess(DisciplinedProfile(), History(consecutiveLosses: 1, lastWasLoss: true, lastRisk: 50));

        Assert.Equal(0.05m, result.PositionSize!.FinalQuantity);
        Assert.True(result.PositionSize.ActualRisk.Amount <= 50m);
        Assert.Contains(result.Constraints, c => c.Source == "anti-martingale.last-losing-trade-risk");
    }

    [Fact]
    public async Task A_larger_previous_loss_never_raises_the_budget()
    {
        // The losing trade risked 150 USD; the normal 1% budget (100 USD) still applies.
        var result = await Assess(DisciplinedProfile(), History(consecutiveLosses: 1, lastWasLoss: true, lastRisk: 150));

        Assert.Equal(0.1m, result.PositionSize!.FinalQuantity);
        Assert.Equal(100m, result.PositionSize.ActualRisk.Amount);
    }

    [Fact]
    public async Task A_win_lifts_the_anti_martingale_cap()
    {
        var result = await Assess(DisciplinedProfile(), History(lastWasLoss: false, lastRisk: 50));

        Assert.Equal(0.1m, result.PositionSize!.FinalQuantity);
    }

    [Fact]
    public async Task A_loss_without_its_risk_is_refused()
    {
        AssertRejected(
            await Assess(DisciplinedProfile(), History(consecutiveLosses: 1, lastWasLoss: true)),
            RiskRejectionCode.TradingHistoryRequired);
    }

    [Fact]
    public void Small_account_profile_turns_the_discipline_rules_on()
    {
        var profile = RiskProfile.FromCapital("small-account", new Money(100, Usd));

        Assert.Equal(1, profile.MaximumPositionsPerInstrument);
        Assert.Equal(3, profile.MaximumConsecutiveLosses);
        Assert.True(profile.ForbidRiskIncreaseAfterLoss);
        Assert.True(profile.RequiresTradingHistory);
    }

    [Fact]
    public void Invalid_discipline_values_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RiskProfile("x", Usd, 1, additionalLimits: [], maximumPositionsPerInstrument: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RiskProfile("x", Usd, 1, additionalLimits: [], maximumConsecutiveLosses: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TradingHistoryContext(RiskTestData.Instrument, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TradingHistoryContext(RiskTestData.Instrument, 0, -1));
    }
}
