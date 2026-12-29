using TradeMind.AI.RiskEngine.Domain;
using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Domain;
using TradeMind.Market.Abstractions;
using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Tests;

internal static class BacktestTestData
{
    public const long Start = 1796083200; // Tuesday 2026-12-01 00:00 server time
    public static readonly CurrencyCode Eur = new("EUR");

    /// <summary>Flat M1 bars at 1000.00 (100000 points), high/low one point away, spread 10 points.</summary>
    public static List<HistoricalBar> Flat(int count, long start = Start) =>
        Enumerable.Range(0, count).Select(index => new HistoricalBar(start + (index * 60L), 100000, 100001, 99999, 100000, 10, 10, 0)).ToList();

    public static HistoricalBarDataset Dataset(IReadOnlyList<HistoricalBar> bars) =>
        new(new MarketDatasetManifest(1, "bars", "XAUUSD", "XAUUSD", "M1",
            DateTimeOffset.FromUnixTimeSeconds(bars[0].Time), DateTimeOffset.FromUnixTimeSeconds(bars[^1].Time + 60),
            bars.Count, Mt5DatasetReader.BarColumns, "x.csv.gz", new string('0', 64), 0.01m, "points", "broker_server_time", "Demo", "demo"), bars);

    /// <summary>Tick 0.01 worth 1 EUR per lot (so 1 point = 0.01 EUR at 0.01 lot), lots 0.01 to 100.</summary>
    public static BacktestSettings Settings(decimal capital = 10_000, long spread = 10, decimal commission = 0, decimal swapLong = 0, decimal swapShort = 0, int decisionMinutes = 1)
    {
        var instrument = new InstrumentRiskSpecification(
            new Instrument("XAUUSD"), new CurrencyCode("USD"), 0.01m, new Money(1m, Eur), 0.01m, 0.01m, 100m,
            tradingCosts: new InstrumentTradingCosts(spread, new Money(commission, Eur)));
        return new BacktestSettings(
            instrument, capital, RiskProfile.FromCapital("test", new Money(capital, Eur)), 0.01m,
            new BacktestCosts(spread, commission, swapLong, swapShort), decisionMinutes * 60, BrokerServerClock.Fixed(TimeSpan.Zero));
    }

    public static Task<BacktestResult> RunAsync(IReadOnlyList<HistoricalBar> bars, IBarStrategy strategy, BacktestSettings? settings = null) =>
        new BacktestEngine().RunAsync(Dataset(bars), strategy, settings ?? Settings(), CancellationToken.None);
}

/// <summary>Gives a fixed signal when the decision history reaches given lengths.</summary>
internal sealed class ScriptedStrategy(params (int HistoryCount, StrategySignal Signal)[] script) : IBarStrategy
{
    public string Name => "scripted";

    public List<int> SeenCounts { get; } = [];

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        SeenCounts.Add(history.Count);
        foreach (var (count, signal) in script)
            if (history.Count == count) return signal;
        return null;
    }
}

/// <summary>A strategy that cheats by reading the next bar from the full data set.</summary>
internal sealed class PeekingStrategy(IReadOnlyList<HistoricalBar> allBars) : IBarStrategy
{
    public string Name => "peeking";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        var index = -1;
        for (var candidate = 0; candidate < allBars.Count; candidate++)
            if (allBars[candidate].Time == history[^1].Time) index = candidate;
        if (index < 0 || index + 1 >= allBars.Count) return null;
        return allBars[index + 1].Close > 100000 ? new StrategySignal(TradeSide.Long, 100, 200, "knows the future") : null;
    }
}
