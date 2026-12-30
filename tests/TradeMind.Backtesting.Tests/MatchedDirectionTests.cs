using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class MatchedDirectionTests
{
    [Fact]
    public async Task OriginalDirectionReplayPreservesResolvedGeometryAndTimeExit()
    {
        var bars = Flat(20);
        bars[3] = bars[3] with { Open = 100050, High = 100051, Low = 100049, Close = 100050 };
        var signal = new StrategySignal(TradeSide.Long, 100, 200, "structural", 120)
        {
            AbsoluteStopPrice = 99900,
            AbsoluteTargetPrice = 100200
        };
        var settings = Settings();
        var original = await RunAsync(bars, new ScriptedStrategy((3, signal)), settings);
        var opportunity = Assert.Single(original.Opportunities);
        Assert.Equal(150, opportunity.StopPoints);
        Assert.Equal(150, opportunity.TargetPoints);
        Assert.Equal(120L, opportunity.MaxHoldingSeconds);
        Assert.Equal(bars[3].Time, opportunity.ExecutionTime);

        var replay = await RunAsync(bars, new MatchedDirectionStrategy(original.Opportunities, ReplayDirection.Original, 1), settings);
        var a = Assert.Single(original.Trades);
        var b = Assert.Single(replay.Trades);
        Assert.Equal(a.EntryTime, b.EntryTime);
        Assert.Equal(a.ExitTime, b.ExitTime);
        Assert.Equal(ExitReason.Time, b.ExitReason);
        Assert.Equal(a.StopPrice, b.StopPrice);
        Assert.Equal(a.TargetPrice, b.TargetPrice);
        Assert.Equal(a.Quantity, b.Quantity);
        Assert.Equal(a.NetProfit, b.NetProfit);

        var reversed = await RunAsync(bars, new MatchedDirectionStrategy(original.Opportunities, ReplayDirection.Inverted, 1), settings);
        var shortTrade = Assert.Single(reversed.Trades);
        Assert.Equal(TradeSide.Short, shortTrade.Side);
        Assert.Equal(a.EntryTime, shortTrade.EntryTime);
        Assert.Equal(a.ExitTime, shortTrade.ExitTime);
        Assert.Equal(100210, shortTrade.StopPrice);
        Assert.Equal(99910, shortTrade.TargetPrice);
    }

    [Fact]
    public async Task OpportunityBeforeRiskRejectionIsRetainedWithoutForcingExecution()
    {
        var settings = Settings(capital: 300);
        var bars = Flat(10);
        var signal = new StrategySignal(TradeSide.Long, 400, 800, "wide");
        var original = await RunAsync(bars, new ScriptedStrategy((3, signal)), settings);
        Assert.Empty(original.Trades);
        Assert.Single(original.Opportunities);

        var replay = await RunAsync(bars, new MatchedDirectionStrategy(original.Opportunities, ReplayDirection.Random, 7), settings);
        Assert.Empty(replay.Trades);
        Assert.Equal("QuantityBelowMinimum", Assert.Single(replay.Rejections).Code);
    }

    [Fact]
    public void RandomDirectionIsRepeatableAndDoesNotDependOnWhetherEarlierOpportunityWasSkipped()
    {
        var bars = Flat(4);
        var opportunities = new[]
        {
            new BacktestOpportunity(bars[0].Time, bars[1].Time, TradeSide.Long, 100, 200, 60),
            new BacktestOpportunity(bars[1].Time, bars[2].Time, TradeSide.Short, 120, 300, 120)
        };
        var a = new MatchedDirectionStrategy(opportunities, ReplayDirection.Random, 5);
        var b = new MatchedDirectionStrategy(opportunities, ReplayDirection.Random, 5);
        var flat = new StrategyContext(0.01m, 60, false);
        Assert.NotNull(a.OnBarClose(bars[..1], flat));
        Assert.Null(b.OnBarClose(bars[..1], flat with { PositionOpen = true }));
        var nextA = a.OnBarClose(bars[..2], flat);
        var nextB = b.OnBarClose(bars[..2], flat);
        Assert.Equal(nextA, nextB);
        Assert.Equal(120L, nextA!.MaxHoldingSeconds);
        Assert.Equal(120, nextA.StopPoints);
        Assert.Equal(300, nextA.TargetPoints);
    }
}
