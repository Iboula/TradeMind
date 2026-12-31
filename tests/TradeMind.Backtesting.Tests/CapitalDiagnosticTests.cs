using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class CapitalDiagnosticTests
{
    [Fact]
    public async Task DiagnosticUsesTheExactValidationWindowAndCountsRefusalCodesWithoutChangingRisk()
    {
        var dataset = Dataset(Flat(30));
        var (_, window) = StrategyValidator.Split(dataset, 0.6m);
        var wide = new StrategySignal(TradeSide.Long, 400, 800, "wide");
        var invalid = wide with { AbsoluteStopPrice = 100001 };
        var report = await CapitalDiagnostic.RunAsync(dataset, "scripted", "frozen",
            bars =>
            {
                Assert.Equal(window.Bars.Select(bar => bar.Time), bars.Select(bar => bar.Time));
                return new ScriptedStrategy((2, wide), (3, invalid), (4, wide));
            }, Settings(capital: 300), CancellationToken.None);

        Assert.Equal("capital-diagnostic-v1", report.Protocol);
        Assert.True(report.ResearchOnly);
        Assert.Equal(CapitalReplayMode.Continuous, report.CapitalMode);
        Assert.Equal(0, report.OutOfSample.Trades);
        Assert.Equal(3, report.OutOfSample.Signals);
        Assert.Equal(3, report.OutOfSample.RejectedSignals);
        Assert.Equal(2, report.RejectionCounts["QuantityBelowMinimum"]);
        Assert.Equal(1, report.RejectionCounts["INVALID_LEVELS"]);
        Assert.Equal(report.OutOfSample.RejectedSignals, report.RejectionCounts.Values.Sum());
    }

    [Fact]
    public async Task HigherCapitalReplayDoesNotRaiseTheMinimumLotOrChangeTheVariant()
    {
        var dataset = Dataset(Flat(30));
        var wide = new StrategySignal(TradeSide.Long, 400, 800, "wide");
        var report = await CapitalDiagnostic.RunAsync(dataset, "scripted", "frozen",
            _ => new ScriptedStrategy((2, wide)), Settings(capital: 1000), CancellationToken.None);
        Assert.Equal("frozen", report.Variant);
        Assert.Equal(1, report.OutOfSample.Trades);
        Assert.Empty(report.RejectionCounts);
    }

    [Theory]
    [InlineData("from", "2026-01-01")]
    [InlineData("kronos", "protected.csv")]
    [InlineData("restart", "monthly")]
    [InlineData("evidence-dir", "evidence")]
    public async Task DiagnosticRejectsExtraOptionsBeforeReadingFiles(string option, string value)
    {
        Assert.Equal(1, await TradeMind.Backtesting.Cli.Program.Main(["diagnose", "--bars", "missing.json", "--spec", "missing.json",
            "--strategy", "donchian", "--variant", "frozen", "--capital", "100", "--spread", "33", "--commission", "0",
            "--timeframe", "15", "--out", "unused.json", "--" + option, value]));
    }
}
