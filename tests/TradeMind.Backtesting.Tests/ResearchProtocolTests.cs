using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class ResearchProtocolTests
{
    private static HoldoutEntry Entry(string instrument, string strategy, string variant) =>
        new(DateTimeOffset.UnixEpoch, instrument, strategy, variant, DateTimeOffset.UnixEpoch, 1, 0.05m, ValidationVerdict.NoEdge, 40, -0.1m, -5m, 0.4m);

    [Fact]
    public void EachUseOfTheReservedPeriodTightensTheThresholdAndAVariantGetsOnlyOneTry()
    {
        var entries = new[]
        {
            Entry("BTCUSD", "rsi2-pullback", "a") with { Trial = 1, Significance = 0.05m / 2 },
            Entry("BTCUSD", "rsi2-pullback", "b") with { Trial = 2, Significance = 0.05m / 6 },
            Entry("XAUUSD", "rsi2-pullback", "a") with { Trial = 3, Significance = 0.05m / 12 }
        };

        var (trial, significance) = HoldoutLedger.Next(entries, "BTCUSD", "squeeze-breakout", "c");

        Assert.Equal(4, trial);
        Assert.Equal(0.0025m, significance);
        Assert.Equal(4000, HoldoutLedger.RandomRunsFor(significance));
        Assert.Throws<InvalidOperationException>(() => HoldoutLedger.Next(entries, "BTCUSD", "rsi2-pullback", "a"));
        Assert.Equal((1, 0.025m), HoldoutLedger.Next([], "BTCUSD", "squeeze-breakout", "a"));
        Assert.Throws<InvalidOperationException>(() => HoldoutLedger.Next([], "NAS100", "rsi2-calm", "ratio<1, rsi=10, target=1.5R"));
        Assert.Equal((1, 0.025m), HoldoutLedger.Next([], "NAS100", "rsi2-pullback", "rsi=10, stop=1.5xATR, target=2R"));
        // Families that already saw September to December 2026 in spec 010 are refused.
        Assert.Throws<InvalidOperationException>(() => HoldoutLedger.Next([], "BTCUSD", "donchian", "a"));
    }

    [Fact]
    public void GlobalAlphaSpendingRemainsBelowFivePercentAcrossInstruments()
    {
        var entries = new List<HoldoutEntry>();
        for (var index = 0; index < 100; index++)
        {
            var instrument = index % 2 == 0 ? "BTCUSD" : "XAUUSD";
            var variant = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var (trial, alpha) = HoldoutLedger.Next(entries, instrument, "squeeze-breakout", variant);
            entries.Add(Entry(instrument, "squeeze-breakout", variant) with { Trial = trial, Significance = alpha });
        }

        Assert.True(entries.Sum(entry => entry.Significance) < HoldoutLedger.FamilyErrorRate);
        Assert.Throws<InvalidOperationException>(() => HoldoutLedger.Next(
            [Entry("BTCUSD", "rsi2-pullback", "legacy")], "XAUUSD", "squeeze-breakout", "new"));
    }

    [Fact]
    public void TheLedgerIsAppendOnlyAndReadBack()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ledger-{Guid.NewGuid():N}.jsonl");
        try
        {
            HoldoutLedger.Append(path, Entry("BTCUSD", "donchian", "a"));
            HoldoutLedger.Append(path, Entry("BTCUSD", "donchian", "b"));

            var entries = HoldoutLedger.Read(path);

            Assert.Equal(2, entries.Count);
            Assert.Equal("b", entries[1].Variant);
            Assert.Equal(ValidationVerdict.NoEdge, entries[0].Verdict);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheWalkForwardTunesOnPastMonthsAndOnlyJudgesTheFollowingOnes()
    {
        // 5 months from 2026-12-01: train 2, test 1 -> folds testing months 3, 4 and 5.
        var bars = Flat(150 * 1440);
        var variants = new[] { new StrategyVariant("never trades", _ => new ScriptedStrategy()) };

        var report = await new StrategyValidator(new BacktestEngine()).WalkForwardAsync(
            Dataset(bars), "scripted", variants, Settings(), new ValidationSettings(RandomRuns: 5, BootstrapIterations: 100), 2, 1, CancellationToken.None);

        Assert.NotNull(report.Folds);
        Assert.Equal(["2027-02 to 2027-02 (server time)", "2027-03 to 2027-03 (server time)", "2027-04 to 2027-04 (server time)"], report.Folds!.Select(fold => fold.TestPeriod));
        Assert.All(report.Folds!, fold => Assert.True(fold.TrainFromUtc < fold.TestFromUtc));
        Assert.Equal(ValidationVerdict.Inconclusive, report.Verdict);
    }

    [Theory]
    [InlineData("squeeze-breakout")]
    [InlineData("rsi2-pullback")]
    [InlineData("time-of-day")]
    [InlineData("rsi2-calm")]
    public void TheNewStrategiesDoNotReadFutureBars(string name)
    {
        var bars = Wave(20_000);
        foreach (var variant in ReferenceStrategies.Variants(name))
            Assert.Empty(LookaheadCheck.FindLookahead(variant.Factory, bars, 0.01m, 900, bars[bars.Count / 2].Time));
        Assert.NotEmpty(LookaheadCheck.CollectSignals(ReferenceStrategies.Variants(name)[0].Factory, bars, 0.01m, 900));
    }

    private static List<HistoricalBar> Wave(int count)
    {
        var bars = new List<HistoricalBar>(count);
        var previous = 100000L;
        for (var index = 0; index < count; index++)
        {
            // Quiet stretches followed by bursts, around a slow trend.
            var amplitude = index % 3000 < 2000 ? 20 : 400;
            var close = 100000 + (index / 10) + (long)(amplitude * Math.Sin(index / 37.0));
            bars.Add(new HistoricalBar(Start + (index * 60L), previous, Math.Max(previous, close) + 3, Math.Min(previous, close) - 3, close, 10, 10, 0));
            previous = close;
        }

        return bars;
    }
}
