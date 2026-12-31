using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class StrategyValidatorTests
{
    private static readonly ValidationSettings Fast = new(RandomRuns: 20, BootstrapIterations: 2_000, MinimumTrades: 3, MinimumInSampleTrades: 1);

    [Fact]
    public void TheSplitCutsByTimeWithoutOverlap()
    {
        var dataset = Dataset(Flat(1000));

        var (inSample, outOfSample) = StrategyValidator.Split(dataset, 0.6m);

        Assert.Equal(1000, inSample.Bars.Count + outOfSample.Bars.Count);
        Assert.True(inSample.Bars[^1].Time < outOfSample.Bars[0].Time);
        Assert.Equal(dataset.Bars[600].Time, outOfSample.Bars[0].Time); // cut at 60% of 999 minutes = minute 599.4
    }

    [Fact]
    public void TheBootstrapIntervalContainsTheMeanAndIsAboveZeroForClearlyPositiveTrades()
    {
        var clear = StrategyValidator.Bootstrap([2m, 1.5m, 2m, -1m, 2m, 1m, 2m, 2m, -1m, 2m, 1.8m, 2m], 5_000, 1);
        var noisy = StrategyValidator.Bootstrap([2m, -1m, -1m, 2m, -1m, -1m], 5_000, 1);
        var empty = StrategyValidator.Bootstrap([], 5_000, 1);

        Assert.InRange(clear.Mean, clear.Lower95, clear.Upper95);
        Assert.True(clear.Lower95 > 0);
        Assert.True(noisy.Lower95 < 0 && noisy.Upper95 > 0);
        Assert.Equal(1m, empty.ProbabilityMeanAtOrBelowZero);
    }

    [Fact]
    public async Task TemporalBootstrapResamplesWholeBlocksAndWeightsByTradeCount()
    {
        var bars = Flat(20);
        var trade = Assert.Single((await RunAsync(bars, new ScriptedStrategy((3, new StrategySignal(TradeSide.Long, 100, 200, "seed"))))).Trades);
        var trades = new[]
        {
            trade with { EntryTime = 86400, RMultiple = 1m },
            trade with { EntryTime = 86401, RMultiple = 1m },
            trade with { EntryTime = 86402, RMultiple = 1m },
            trade with { EntryTime = 2 * 86400, RMultiple = -1m }
        };

        var report = StrategyValidator.BlockBootstrap(trades, 1, 2_000, 123);

        Assert.Equal(2, report.ActiveBlocks);
        Assert.Equal(0.5m, report.Interval.Mean);
        Assert.Equal(-1m, report.Interval.Lower95);
        Assert.Equal(1m, report.Interval.Upper95);
        Assert.Equal(report, StrategyValidator.BlockBootstrap(trades, 1, 2_000, 123));
    }

    [Fact]
    public async Task APositiveResultWithTooFewTemporalBlocksIsInconclusive()
    {
        var variant = new StrategyVariant("always long", _ => new AlwaysStrategy(TradeSide.Long));
        var report = await new StrategyValidator(new BacktestEngine())
            .ConfirmAsync(Dataset(Trend(2000, turnAt: 2000)), "always", variant, Settings(), Fast, CancellationToken.None);

        Assert.True(report.OutOfSample.NetProfit > 0);
        Assert.True(report.OutOfSample.Trades >= Fast.MinimumTrades);
        Assert.NotNull(report.TemporalBootstrap);
        Assert.InRange(report.TemporalBootstrap!.ActiveBlocks, 1, 2);
        Assert.Equal(ValidationVerdict.Inconclusive, report.Verdict);
        Assert.NotNull(report.MatchedDirection);
        Assert.True(report.MatchedDirection!.Opportunities >= report.OutOfSample.Trades);
        Assert.Equal(Fast.RandomRuns, report.MatchedDirection.Runs);
    }

    [Fact]
    public async Task WithoutEnoughTradesTheVerdictIsInconclusive()
    {
        var variants = new[] { new StrategyVariant("never trades", _ => new ScriptedStrategy()) };

        var report = await new StrategyValidator(new BacktestEngine())
            .ValidateAsync(Dataset(Flat(2000)), "scripted", variants, Settings(), Fast, CancellationToken.None);

        Assert.Equal(ValidationVerdict.Inconclusive, report.Verdict);
        Assert.Equal(0, report.OutOfSample.Trades);
    }

    [Fact]
    public async Task TheVariantIsChosenInSampleOnlyAndJudgedOnDataItNeverSaw()
    {
        // Price rises during the first 60%, then falls: "always long" wins in sample and must lose out of sample.
        var bars = Trend(6000, turnAt: 3600);
        var variants = new[]
        {
            new StrategyVariant("always long", _ => new AlwaysStrategy(TradeSide.Long)),
            new StrategyVariant("always short", _ => new AlwaysStrategy(TradeSide.Short)),
        };

        var report = await new StrategyValidator(new BacktestEngine())
            .ValidateAsync(Dataset(bars), "always", variants, Settings(), Fast, CancellationToken.None);

        Assert.Equal("always long", report.SelectedVariant);
        Assert.True(report.Variants.Single(item => item.Label == "always long").InSample.NetProfit > 0);
        Assert.True(report.OutOfSample.NetProfit < 0);
        Assert.Equal(ValidationVerdict.NoEdge, report.Verdict);
        Assert.Contains(report.Reasons, reason => reason.Contains("net result", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMonthlyRestartRefillsTheAccountEachMonthAndPoolsTheTrades()
    {
        // 40 days of falling prices: "always long" loses every trade. Without restarts the drawdown limit
        // ends the test early; with monthly restarts the second month trades again from full capital.
        var bars = Trend(40 * 1440, turnAt: 0);
        var variant = new StrategyVariant("always long", _ => new AlwaysStrategy(TradeSide.Long));
        var validator = new StrategyValidator(new BacktestEngine());

        var single = await validator.ConfirmAsync(Dataset(bars), "always", variant, Settings(), Fast, CancellationToken.None);
        var monthly = await validator.ConfirmAsync(Dataset(bars), "always", variant, Settings(), Fast, CancellationToken.None, monthlyRestart: true);

        Assert.Equal(CapitalReplayMode.Continuous, single.CapitalMode);
        Assert.Equal(CapitalReplayMode.IndependentMonthly, monthly.CapitalMode);
        Assert.NotEqual(ValidationVerdict.Edge, monthly.Verdict);
        Assert.Equal(2, StrategyValidator.Months(Dataset(bars)).Count);
        Assert.True(monthly.OutOfSample.Trades > single.OutOfSample.Trades);
        Assert.Equal(monthly.OutOfSample.Trades, monthly.OutOfSample.Losses);
        Assert.Empty(monthly.Variants);
        Assert.Equal(single.InSampleFromUtc, single.OutOfSampleFromUtc);
    }

    [Fact]
    public async Task RobustnessUsesOneContinuousAccountAcrossMonths()
    {
        var bars = Trend(40 * 1440, turnAt: 0);
        var dataset = Dataset(bars);
        var settings = Settings();
        var variant = new StrategyVariant("always long", _ => new AlwaysStrategy(TradeSide.Long));
        var expected = await new BacktestEngine().RunAsync(dataset, variant.Factory(bars), settings, CancellationToken.None);
        var report = await new RobustnessCheck(new BacktestEngine()).RunAsync(dataset, "always", variant, settings, settings, CancellationToken.None);

        Assert.Equal(CapitalReplayMode.Continuous, report.CapitalMode);
        Assert.Equal(expected.Statistics, report.Cases[0].Statistics);
        Assert.Equal(expected.Statistics.StartingCapital + expected.Statistics.NetProfit, expected.Statistics.FinalEquity);
    }

    [Fact]
    public async Task MarkToMarketCanExposeAnOpenLossThatNeverAppearsInRealizedDrawdown()
    {
        var bars = Flat(12);
        // Entry at bar index 3, then an unrealized loss, followed by a profitable target.
        bars[4] = bars[4] with { Low = 99950, Close = 99950 };
        bars[5] = bars[5] with { High = 100250, Close = 100200 };
        var result = await RunAsync(bars, new ScriptedStrategy((3, new StrategySignal(TradeSide.Long, 100, 200, "test"))));
        Assert.Single(result.Trades);
        Assert.True(result.Statistics.NetProfit > 0);
        Assert.Equal(0m, result.Statistics.MaximumDrawdown);
        Assert.True(result.Statistics.MarkToMarketDrawdown > 0);
        Assert.True(result.Statistics.MarkToMarketDrawdownPercent > 0);
    }

    private static List<HistoricalBar> Trend(int count, int turnAt)
    {
        var bars = new List<HistoricalBar>(count);
        long price = 100000;
        for (var index = 0; index < count; index++)
        {
            var open = price;
            price += index < turnAt ? 2 : -2;
            bars.Add(new HistoricalBar(Start + (index * 60L), open, Math.Max(open, price) + 1, Math.Min(open, price) - 1, price, 10, 10, 0));
        }

        return bars;
    }

    private sealed class AlwaysStrategy(TradeSide side) : IBarStrategy
    {
        public string Name => $"always {side}";

        public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context) =>
            context.PositionOpen ? null : new StrategySignal(side, 100, 200, "always");
    }
}
