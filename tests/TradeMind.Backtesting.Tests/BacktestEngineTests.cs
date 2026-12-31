using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class BacktestEngineTests
{
    private static readonly StrategySignal Long100 = new(TradeSide.Long, 100, 200, "test long");
    private static readonly StrategySignal Short100 = new(TradeSide.Short, 100, 200, "test short");

    [Fact]
    public async Task ALongFillsAtTheNextOpenOnTheAskAndClosesAtTheTarget()
    {
        var bars = Flat(10);
        // Decision after bar 2 closes (history of 3) -> entry at bar 3 open = 100000 + spread 10.
        bars[5] = bars[5] with { High = 100200, Close = 100150 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100)));

        var trade = Assert.Single(result.Trades);
        Assert.Equal(bars[3].Time, trade.EntryTime);
        Assert.Equal(100010, trade.EntryPrice);
        Assert.Equal(99900, trade.StopPrice);
        Assert.Equal(100200, trade.TargetPrice);
        Assert.Equal(ExitReason.Target, trade.ExitReason);
        // Risk budget 1% of 10,000 = 100 EUR; loss per lot at the stop = (100 + 10) points * 1 EUR = 110 -> 0.90 lot.
        Assert.Equal(0.90m, trade.Quantity);
        Assert.Equal(171m, trade.NetProfit); // (100200 - 100010) points * 0.90
        Assert.Equal(9m, trade.SpreadCost);
        Assert.Equal(10_171m, result.Statistics.FinalEquity);
    }

    [Fact]
    public async Task AShortClosesOnTheAskAndTheStopWinsWhenBothLevelsAreTouched()
    {
        var bars = Flat(10);
        // Short at bar 3 open: entry 100000 (bid), stop level on the ask = 100000 + 10 + 100 = 100110.
        bars[4] = bars[4] with { High = 100100, Low = 99700 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Short100)));

        var trade = Assert.Single(result.Trades);
        Assert.Equal(100110, trade.StopPrice);
        Assert.Equal(ExitReason.Stop, trade.ExitReason);
        Assert.Equal(100110, trade.ExitPrice);
        Assert.Equal(-99m, trade.NetProfit); // 110 points * 0.90 lot
        Assert.Equal(-1m, Math.Round(trade.RMultiple, 2));
    }

    [Theory]
    [InlineData(TradeSide.Long, 99900, 100200, 100050, 99900, 100200)]
    [InlineData(TradeSide.Short, 100100, 99800, 99950, 100110, 99810)]
    public async Task StructuralLevelsAreNotMovedWhenTheNextOpenChanges(
        TradeSide side, long stop, long target, long entry, long expectedStop, long expectedTarget)
    {
        var bars = Flat(10);
        bars[3] = bars[3] with { Open = entry, High = entry + 1, Low = entry - 1, Close = entry };
        var signal = new StrategySignal(side, 100, 200, "structural")
        {
            AbsoluteStopPrice = stop,
            AbsoluteTargetPrice = target
        };

        var trade = Assert.Single((await RunAsync(bars, new ScriptedStrategy((3, signal)))).Trades);

        Assert.Equal(expectedStop, trade.StopPrice);
        Assert.Equal(expectedTarget, trade.TargetPrice);
        Assert.Equal(0.62m, trade.Quantity); // 150 chart points + 10 spread; floor(100 / 160) to 0.01.
    }

    [Fact]
    public async Task AStructuralSignalIsRejectedWhenTheNextOpenCrossesItsStop()
    {
        var bars = Flat(10);
        bars[3] = bars[3] with { Open = 99800, High = 99801, Low = 99799, Close = 99800 };
        var signal = Long100 with { AbsoluteStopPrice = 99900, AbsoluteTargetPrice = 100200 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, signal)));

        Assert.Empty(result.Trades);
        Assert.Equal("INVALID_LEVELS", Assert.Single(result.Rejections).Code);
    }

    [Fact]
    public async Task TheEntrySpreadUsedForExecutionAlsoDeterminesSizing()
    {
        var bars = Flat(10);
        bars[3] = bars[3] with { Spread = 100, Low = 99900 };

        var trade = Assert.Single((await RunAsync(bars, new ScriptedStrategy((3, Long100)))).Trades);

        Assert.Equal(0.50m, trade.Quantity);
        Assert.Equal(100m, trade.RiskAtEntry);
        Assert.Equal(-100m, trade.NetProfit);
    }

    [Fact]
    public async Task AStopGappedThroughFillsAtTheOpen()
    {
        var bars = Flat(10);
        bars[5] = bars[5] with { Open = 99500, High = 99600, Low = 99400, Close = 99500 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100)));

        var trade = Assert.Single(result.Trades);
        Assert.Equal(99500, trade.ExitPrice);
        Assert.Equal(-459m, trade.NetProfit); // (99500 - 100010) * 0.90: a gap can lose more than the planned risk
    }

    [Fact]
    public async Task NoEntryOnTheFirstBarAfterADataGap()
    {
        var bars = Flat(10);
        for (var index = 3; index < bars.Count; index++) bars[index] = bars[index] with { Time = bars[index].Time + 3600 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100)));

        Assert.Empty(result.Trades);
        Assert.Equal(1, result.Statistics.SignalsSkippedAfterGap);
    }

    [Fact]
    public async Task TheRiskEngineRefusesATradeTheCapitalCannotAfford()
    {
        // 300 EUR: budget 3 EUR, but 0.01 lot risks (100 + 10) points * 0.01 EUR = 1.10 EUR... with a 400-point stop it is 4.10.
        var result = await RunAsync(Flat(10), new ScriptedStrategy((3, new StrategySignal(TradeSide.Long, 400, 800, "wide stop"))), Settings(capital: 300));

        Assert.Empty(result.Trades);
        var rejection = Assert.Single(result.Rejections);
        Assert.Equal("QuantityBelowMinimum", rejection.Code);
        Assert.Contains("never raised", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThreeLossesInADayPauseTradingUntilTheNextDay()
    {
        var bars = Flat(3000);
        foreach (var index in new[] { 5, 15, 25, 35, 1500 }) bars[index] = bars[index] with { Low = 99800 };
        var strategy = new ScriptedStrategy((3, Long100), (13, Long100), (23, Long100), (33, Long100), (1498, Long100));

        var result = await RunAsync(bars, strategy);

        Assert.Equal(4, result.Trades.Count);
        Assert.All(result.Trades, trade => Assert.Equal(ExitReason.Stop, trade.ExitReason));
        Assert.Equal("ConsecutiveLossLimitReached", Assert.Single(result.Rejections).Code);
        Assert.True(result.Trades[^1].EntryTime >= Start + 86400);
    }

    [Fact]
    public async Task SwapIsChargedEachNightAndTripledOnWednesday()
    {
        // Tuesday 00:00 to Friday 00:01: nights Tue->Wed (1), Wed->Thu (3), Thu->Fri (1) = 5 nights.
        var bars = Flat((3 * 1440) + 2);

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100)), Settings(swapLong: -2));

        var trade = Assert.Single(result.Trades);
        Assert.Equal(ExitReason.EndOfData, trade.ExitReason);
        Assert.Equal(-9m, trade.Swap); // -2 points * 5 nights * 1 EUR per point and lot * 0.90 lot
    }

    [Fact]
    public async Task CommissionIsChargedPerLotRoundTrip()
    {
        var bars = Flat(10);
        bars[5] = bars[5] with { High = 100200 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100)), Settings(commission: 7));

        var trade = Assert.Single(result.Trades);
        // With a 7 EUR commission the loss per lot is 117: 100 / 117 -> 0.85 lot.
        Assert.Equal(0.85m, trade.Quantity);
        Assert.Equal(5.95m, trade.Commission);
        Assert.Equal(155.55m, trade.NetProfit); // 190 * 0.85 - 5.95
    }

    [Fact]
    public async Task OnlyOnePositionAtATime()
    {
        var bars = Flat(20);
        bars[15] = bars[15] with { High = 100200 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100), (5, Long100), (7, Short100)));

        Assert.Single(result.Trades);
        Assert.Equal(1, result.Statistics.Signals);
    }

    [Fact]
    public async Task StrategiesDecideOnCompletedHigherTimeframeBarsOnly()
    {
        var bars = Flat(60);
        var strategy = new ScriptedStrategy((1, Long100));
        bars[40] = bars[40] with { High = 100200 };

        var result = await RunAsync(bars, strategy, Settings(decisionMinutes: 15));

        // Decisions after each completed 15-minute bar: at minutes 15, 30 and 45.
        Assert.Equal([1, 2, 3], strategy.SeenCounts);
        Assert.Equal(bars[15].Time, Assert.Single(result.Trades).EntryTime);
    }

    [Fact]
    public void TheAggregatorBuildsOhlcFromBaseBars()
    {
        var aggregator = new DecisionBarAggregator(300);
        var bars = Flat(6);
        bars[1] = bars[1] with { High = 100050 };
        bars[3] = bars[3] with { Low = 99900, Spread = 30 };
        bars[4] = bars[4] with { Close = 100020 };

        var closed = bars.Select(aggregator.Add).ToArray();

        Assert.Equal([false, false, false, false, false, true], closed);
        var bar = Assert.Single(aggregator.Completed);
        Assert.Equal((Start, 100000L, 100050L, 99900L, 100020L, 30), (bar.Time, bar.Open, bar.High, bar.Low, bar.Close, bar.Spread));
        Assert.Equal(50, bar.TickVolume);
    }

    [Fact]
    public async Task IncompleteDecisionBucketNeverReachesStrategy()
    {
        var bars = Flat(61);
        bars.RemoveAt(7); // first M15 incomplete; second complete
        var strategy = new ScriptedStrategy((1, Long100));
        var result = await RunAsync(bars, strategy, Settings(decisionMinutes: 15));

        Assert.Equal([1, 2, 3], strategy.SeenCounts);
        Assert.Equal(Start + 30 * 60L, Assert.Single(result.Trades).EntryTime);
        Assert.Equal(1, result.Statistics.IncompleteDecisionBars);
    }

    [Fact]
    public async Task AnExistingPositionStillExitsOnObservedMinutesInsideAPartialBucket()
    {
        var bars = Flat(46);
        bars[20] = bars[20] with { High = 100200 };
        bars.RemoveAt(17);
        var result = await RunAsync(bars, new ScriptedStrategy((1, Long100)), Settings(decisionMinutes: 15));
        var trade = Assert.Single(result.Trades);
        Assert.Equal(Start + 20 * 60L, trade.ExitTime);
        Assert.Equal(ExitReason.Target, trade.ExitReason);
        Assert.Equal(1, result.Statistics.IncompleteDecisionBars);
    }

    [Fact]
    public void PartialLeadingBucketAndDuplicateMinutesAreNotCompleteBars()
    {
        var aggregator = new DecisionBarAggregator(900);
        var bars = Flat(31).Skip(1).ToArray();
        foreach (var bar in bars) aggregator.Add(bar);
        Assert.Equal(1, aggregator.IncompleteBuckets);
        Assert.Equal(Start + 900, Assert.Single(aggregator.Completed).Time);
        Assert.Throws<ArgumentException>(() => aggregator.Add(bars[^1]));
    }

    [Fact]
    public void M5BaseBarsAndLookaheadUseTheSameCompletenessRule()
    {
        var bars = Flat(46).Where(bar => (bar.Time - Start) % 300 == 0).ToList();
        bars.RemoveAt(1); // first 15-minute bucket missing its middle M5
        var aggregator = new DecisionBarAggregator(900, 300);
        foreach (var bar in bars) aggregator.Add(bar);
        Assert.Equal(1, aggregator.IncompleteBuckets);
        Assert.Equal(2, aggregator.Completed.Count);
        var signals = LookaheadCheck.CollectSignals(_ => new ScriptedStrategy((1, Long100)), bars, 0.01m, 900, 300);
        Assert.Equal(Start + 1800, Assert.Single(signals).ExecutionTime);
    }

    [Fact]
    public async Task StatisticsSummariseTheTrades()
    {
        var bars = Flat(40);
        bars[5] = bars[5] with { High = 100200 };
        bars[15] = bars[15] with { Low = 99800 };

        var result = await RunAsync(bars, new ScriptedStrategy((3, Long100), (13, Long100)));

        var statistics = result.Statistics;
        Assert.Equal(2, statistics.Trades);
        Assert.Equal(50m, statistics.WinRate);
        Assert.Equal(171m, statistics.GrossProfit);
        Assert.Equal(-99m, statistics.GrossLoss);
        Assert.Equal(1.727m, statistics.ProfitFactor);
        Assert.Equal(99m, statistics.MaximumDrawdown);
        Assert.Equal(10_072m, statistics.FinalEquity);
        Assert.Equal(3, result.Equity.Count);
    }

    [Fact]
    public async Task RejectsADecisionTimeframeThatIsNotAMultipleOfTheBars()
    {
        var settings = Settings() with { DecisionTimeframeSeconds = 90 };

        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(Flat(10), new ScriptedStrategy(), settings));
    }
}

public sealed class LookaheadCheckTests
{
    [Fact]
    public void ReferenceStrategiesDoNotReadTheFuture()
    {
        var bars = Wave(3000);
        foreach (var name in new[] { "donchian", "random" })
            Assert.Empty(LookaheadCheck.FindLookaheadAcrossCuts(ReferenceStrategies.Create(name), bars, 0.01m, 900));
    }

    [Fact]
    public void AStrategyWhosePrecomputedFeaturesPeekAtTheNextBarIsCaught()
    {
        var bars = Wave(600);

        var differences = LookaheadCheck.FindLookahead(series => new PeekingStrategy(series), bars, 0.01m, 60, bars[300].Time);

        Assert.NotEmpty(differences);
    }

    [Fact]
    public void AFactoryDependingOnTotalDatasetLengthIsCaught()
    {
        var bars = Wave(600);
        Assert.NotEmpty(LookaheadCheck.FindLookaheadAcrossCuts(series => new FutureMetadataStrategy(series, useLength: true), bars, 0.01m, 60));
    }

    [Fact]
    public void AFactoryDependingOnFutureVolumeIsCaught()
    {
        var bars = Wave(600);
        Assert.NotEmpty(LookaheadCheck.FindLookahead(series => new FutureMetadataStrategy(series, useLength: false), bars, 0.01m, 60, bars[300].Time));
    }

    [Fact]
    public void MultipleCutsCatchALeakLimitedToTheFirstQuarter()
    {
        var bars = Wave(600);
        Func<IReadOnlyList<HistoricalBar>, IBarStrategy> factory = series => new QuarterPeekingStrategy(series);
        Assert.Empty(LookaheadCheck.FindLookahead(factory, bars, 0.01m, 60, bars[300].Time));
        Assert.NotEmpty(LookaheadCheck.FindLookaheadAcrossCuts(factory, bars, 0.01m, 60));
    }

    private sealed class FutureMetadataStrategy(IReadOnlyList<HistoricalBar> bars, bool useLength) : IBarStrategy
    {
        public string Name => "future-metadata";
        public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context) =>
            new(TradeSide.Long, useLength ? bars.Count : bars[^1].TickVolume, 1000, "future metadata");
    }

    private sealed class QuarterPeekingStrategy(IReadOnlyList<HistoricalBar> bars) : IBarStrategy
    {
        public string Name => "quarter-peeking";
        public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context) =>
            history.Count == 150 && bars[150].TickVolume == 10 ? new(TradeSide.Long, 100, 200, "future volume") : null;
    }

    [Fact]
    public void TheBreakoutBuysAboveTheRangeWithAnAtrStop()
    {
        var history = Wave(40).Select((bar, index) => index < 39 ? bar : bar with { Close = 200000, High = 200000 }).ToList();

        var signal = new DonchianBreakoutStrategy(lookback: 20, atrPeriod: 14, stopAtr: 1.5m, targetR: 2m)
            .OnBarClose(history, new StrategyContext(0.01m, 60, false));

        Assert.NotNull(signal);
        Assert.Equal(TradeSide.Long, signal.Side);
        Assert.Equal(signal.StopPoints * 2, signal.TargetPoints);
    }

    private static List<HistoricalBar> Wave(int count) =>
        Enumerable.Range(0, count).Select(index =>
        {
            var close = 100000 + (long)(500 * Math.Sin(index / 25.0)) + (index % 3);
            return new HistoricalBar(BacktestTestData.Start + (index * 60L), close, close + 20, close - 20, close, 10, 10, 0);
        }).ToList();
}
