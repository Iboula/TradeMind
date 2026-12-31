using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class SignalDirectionAuditTests
{
    [Fact]
    public void LongAndInvertedDirectionUseTheSameNextOpenAndCorrectSideSpread()
    {
        var bars = Flat(600);
        // Exact elapsed-time split starts at index 360, first M15 signal executes at index 375.
        bars[375] = bars[375] with { Spread = 12 };
        bars[390] = bars[390] with { Open = 100030, High = 100031, Low = 100029, Close = 100030, Spread = 20 };
        var signal = new StrategySignal(TradeSide.Long, 100, 200, "test");
        var settings = Settings(capital: 100, commission: 2, decisionMinutes: 15);
        var report = SignalDirectionAudit.Run(Dataset(bars), "scripted", "frozen",
            _ => new ScriptedStrategy((1, signal)), settings);

        Assert.True(report.DiagnosticOnly);
        Assert.Equal(1, report.Signals);
        var first = report.Horizons[0];
        Assert.Equal(15, first.Minutes);
        Assert.Equal(1, first.Evaluated);
        Assert.Equal(1, first.CorrectDirection);
        Assert.Equal(30m, first.MeanSignedPoints);
        Assert.Equal(16m, first.MeanNetPoints);
        Assert.Equal(-52m, first.MeanInvertedNetPoints);
        Assert.Equal(-18m, first.MeanSymmetricDirectionNetPoints);
        Assert.Equal(1, first.NonOverlappingEvaluated);
        var day = Assert.Single(first.NonOverlappingDays);
        Assert.Equal(1, day.Observations);
        Assert.Equal(30m, day.SignedPointsSum);
        Assert.Equal(14m, day.CostPointsSum);
        Assert.Equal(1, report.Horizons[2].InsufficientWindow);
        Assert.Null(report.Horizons[2].MeanNetPoints);

        var inverse = SignalDirectionAudit.Run(Dataset(bars), "scripted", "frozen",
            _ => new ScriptedStrategy((1, signal with { Side = TradeSide.Short })), settings);
        Assert.Equal(first.MeanInvertedNetPoints, inverse.Horizons[0].MeanNetPoints);
    }

    [Fact]
    public void MissingMinutesCannotBeTreatedAsAValidFixedHorizon()
    {
        var bars = Flat(600);
        bars.RemoveAt(380);
        var report = SignalDirectionAudit.Run(Dataset(bars), "scripted", "frozen",
            _ => new ScriptedStrategy((1, new StrategySignal(TradeSide.Long, 100, 200, "test"))),
            Settings(decisionMinutes: 15));
        Assert.Equal(1, report.Signals);
        Assert.Equal(0, report.Horizons[0].Evaluated);
        Assert.Equal(1, report.Horizons[0].Gap);
        Assert.Null(report.Horizons[0].MeanNetPoints);
    }

    [Fact]
    public void OverlappingHorizonsAreCountedSeparatelyFromGreedyDisjointSample()
    {
        var report = SignalDirectionAudit.Run(Dataset(Flat(1000)), "scripted", "frozen",
            _ => new ScriptedStrategy((1, new StrategySignal(TradeSide.Long, 100, 200, "one")),
                                      (2, new StrategySignal(TradeSide.Long, 100, 200, "two"))),
            Settings(decisionMinutes: 15));
        Assert.Equal(2, report.Horizons[1].Evaluated);
        Assert.Equal(1, report.Horizons[1].NonOverlappingEvaluated);
    }

    [Theory]
    [InlineData("from", "2026-01-01")]
    [InlineData("kronos", "external.csv")]
    public async Task ScopeChangesRefusedBeforeReadingData(string option, string value)
    {
        Assert.Equal(1, await TradeMind.Backtesting.Cli.Program.Main(["signal-audit", "--bars", "missing.json", "--spec", "missing.json",
            "--strategy", "donchian", "--variant", "frozen", "--capital", "100", "--spread", "33", "--commission", "0",
            "--timeframe", "15", "--out", "unused.json", "--" + option, value]));
    }
}
