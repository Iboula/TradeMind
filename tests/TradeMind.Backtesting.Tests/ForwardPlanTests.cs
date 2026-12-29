using TradeMind.Backtesting.Application.Validation;

namespace TradeMind.Backtesting.Tests;

public sealed class ForwardPlanTests
{
    private static ForwardPlan Plan(string start = "2027-01-01", string registered = "2026-12-29") =>
        new("NAS100", start, "2027-12-31", 100, 0.025m, 300m, 100, [new ForwardCandidate("rsi2-calm", "ratio<1, rsi=10, target=1.5R")], registered, "test");

    [Fact]
    public void AForwardTestCannotStartBeforeItWasRegistered()
    {
        Assert.Throws<FormatException>(() => Plan(start: "2025-03-01").Checked());
        Assert.Throws<FormatException>(() => Plan(start: "2026-12-29").Checked());
        var plan = Plan();
        Assert.Same(plan, plan.Checked());
    }

    [Fact]
    public void OnlyARegisteredVariantCanBeJudged()
    {
        var plan = Plan();

        Assert.Equal("rsi2-calm", plan.Candidate("rsi2-calm", "ratio<1, rsi=10, target=1.5R").Strategy);
        Assert.Throws<ArgumentException>(() => plan.Candidate("rsi2-calm", "ratio<0.8, rsi=10, target=1.5R"));
    }

    [Fact]
    public void TheVerdictCountsAtTheTradeCountOrTheDecisionDate()
    {
        var plan = Plan();
        var before = plan.DecisionServerTime - 86400;

        Assert.False(plan.IsDecisionDue(99, before));
        Assert.True(plan.IsDecisionDue(100, before));
        Assert.True(plan.IsDecisionDue(3, plan.DecisionServerTime));
    }

    [Fact]
    public void TheCommittedNasdaqPlanIsValid()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../research/forward-plan-nas100.json");
        var plan = ForwardPlan.Read(path);

        Assert.Equal("NAS100", plan.Instrument);
        Assert.Equal(2, plan.Candidates.Count);
        Assert.Equal(300m, plan.Capital);
    }
}
