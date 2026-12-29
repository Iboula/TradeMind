using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class RobustnessTests
{
    [Fact]
    public async Task ADelayedEntryFillsOneDecisionBarLater()
    {
        var bars = Flat(20);
        var signal = new StrategySignal(TradeSide.Long, 100, 200, "test");

        var direct = await RunAsync(bars, new ScriptedStrategy((3, signal)));
        var delayed = await RunAsync(bars, new DelayedEntryStrategy(new ScriptedStrategy((3, signal))));

        Assert.Equal(bars[3].Time, Assert.Single(direct.Trades).EntryTime);
        Assert.Equal(bars[4].Time, Assert.Single(delayed.Trades).EntryTime);
    }

    [Fact]
    public async Task EveryCaseMustStayProfitableAndEveryGridVariantCanBeScaled()
    {
        foreach (var name in new[] { "donchian", "opening-range", "ema-pullback", "squeeze-breakout", "rsi2-pullback", "time-of-day", "rsi2-calm" })
            Assert.All(ReferenceStrategies.Variants(name), variant => Assert.NotNull(variant.Scaled));

        // A strategy that never trades cannot pass: no case is profitable.
        var variant = new StrategyVariant("never", _ => new ScriptedStrategy(), _ => _ => new ScriptedStrategy());
        var report = await new RobustnessCheck(new BacktestEngine()).RunAsync(Dataset(Flat(3000)), "never", variant, Settings(), Settings(spread: 20), CancellationToken.None);

        Assert.Equal(["as tested", "costs doubled", "entry one decision bar later", "settings at 50%", "settings at 150%"], report.Cases.Select(item => item.Name));
        Assert.False(report.Passed);
    }
}
