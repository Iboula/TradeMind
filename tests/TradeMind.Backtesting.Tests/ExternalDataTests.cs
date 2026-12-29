using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.ExternalData;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;
using static TradeMind.Backtesting.Tests.BacktestTestData;

namespace TradeMind.Backtesting.Tests;

public sealed class ExternalDataTests
{
    [Fact]
    public void ASeriesOnlyGivesWhatWasKnownAtTheDecisionTime()
    {
        var series = new TimedSeries([new TimedValue(300, 3m), new TimedValue(100, 1m), new TimedValue(200, 2m)]);

        Assert.Null(series.AsOf(99));
        Assert.Equal(1m, series.AsOf(100)!.Value.Value);
        Assert.Equal(2m, series.AsOf(299)!.Value.Value);
        Assert.Equal([1m, 2m], series.LastValues(250, 5));
    }

    [Fact]
    public void ReadersConvertUtcToServerTimeAndDelayMetrics()
    {
        var clock = BrokerServerClock.NewYorkPlusSeven;
        // 2025-01-02 00:00 UTC is 02:00 server time in winter (UTC+2).
        var funding = ExternalDataReaders.FundingRates(["calc_time,funding_interval_hours,last_funding_rate", "1735776000000,8,0.00010000"], clock).Single();
        var metrics = ExternalDataReaders.Metrics(["create_time,symbol,a,b,c,d,e,f", "2025-01-02 00:00:00,BTCUSDT,92561.83,1,1,1,1.64,1"], clock).Single();
        var macro = ExternalDataReaders.MacroEvents(["release_utc,event,local", "2025-07-15T12:30:00Z,US CPI,2025-07-15 08:30 America/New_York"], clock).Single();

        Assert.Equal(1735776000L + 7200, funding.AvailableAt);
        Assert.Equal(0.0001m, funding.Value);
        Assert.Equal(1735776000L + 7200 + ExternalDataReaders.MetricsDelaySeconds, metrics.OpenInterest.AvailableAt);
        Assert.Equal(1.64m, metrics.RetailRatio.Value);
        // 08:30 New York in July is 15:30 server time (UTC+3).
        Assert.Equal(new DateTimeOffset(2025, 7, 15, 15, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds(), macro.ServerTime);
        Assert.Equal("US CPI", macro.Name);
    }

    [Fact]
    public async Task ATimeExitClosesAtTheOpenOfTheFirstMinuteAfterTheHoldingTime()
    {
        var bars = Flat(30);
        var signal = new StrategySignal(TradeSide.Long, 100, 200, "timed", MaxHoldingSeconds: 5 * 60);

        var result = await RunAsync(bars, new ScriptedStrategy((3, signal)));

        var trade = Assert.Single(result.Trades);
        Assert.Equal(ExitReason.Time, trade.ExitReason);
        Assert.Equal(bars[3].Time + 300, trade.ExitTime);
        Assert.Equal(100000, trade.ExitPrice);
    }

    [Fact]
    public void TheMacroStrategyActsOnlyOnTheBarThatOpensAtTheRelease()
    {
        var bars = Flat(40);
        bars[30] = bars[30] with { High = 100300, Close = 100250 };
        var release = new MacroEvent(bars[30].Time, "US CPI");
        var strategy = new MacroReactionStrategy([release], follow: false, stopAtr: 1m, targetR: 2m, onlyEvent: "US CPI");
        var context = new StrategyContext(0.01m, 60, false);

        var before = strategy.OnBarClose(bars[..30], context);
        var at = strategy.OnBarClose(bars[..31], context);
        var after = strategy.OnBarClose(bars[..32], context);

        Assert.Null(before);
        Assert.Equal(TradeSide.Short, at!.Side); // fade the up reaction
        Assert.Null(after);
        Assert.Null(new MacroReactionStrategy([release with { Name = "FOMC statement" }], onlyEvent: "US CPI").OnBarClose(bars[..31], context));
    }

    [Fact]
    public void TheKronosStrategyOnlyUsesAForecastMadeAtThisBarsClose()
    {
        var bars = Flat(40);
        for (var index = 0; index < bars.Count; index++) bars[index] = bars[index] with { High = 100010, Low = 99990 };
        var closeOf30 = bars[30].Time + 60;
        // +0.1% predicted: 100 points, far above 0.5 x ATR (20 points).
        var forecasts = new TimedSeries([new TimedValue(closeOf30, 0.001m)]);
        var strategy = new KronosForecastStrategy(forecasts, 0.5m, 1m, 10m, 3600);
        var context = new StrategyContext(0.01m, 60, false);

        Assert.Null(strategy.OnBarClose(bars[..30], context));
        var signal = strategy.OnBarClose(bars[..31], context);
        Assert.Null(strategy.OnBarClose(bars[..32], context));

        Assert.Equal(TradeSide.Long, signal!.Side);
        Assert.Equal(3600, signal.MaxHoldingSeconds);
    }

    [Fact]
    public void TheSessionMomentumStrategyTradesTheLastHalfHourInTheDirectionOfTheFirst()
    {
        // Tuesday 15 September 2026, 15-minute bars from 08:00 to 16:00 New York (server = New York + 7 h).
        long Server(int hour, int minute) => new DateTimeOffset(2026, 9, 15, hour + 7, minute, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var bars = new List<HistoricalBar>();
        for (var minutes = 8 * 60; minutes < 16 * 60; minutes += 15)
        {
            var open = minutes is 9 * 60 + 30 or 9 * 60 + 45 ? 100000 - 100 : 100000;
            bars.Add(new HistoricalBar(Server(minutes / 60, minutes % 60), open, 100050, open - 50, minutes == 9 * 60 + 45 ? 99800 : 100000, 10, 10, 0));
        }

        var strategy = new SessionMomentumStrategy(BrokerServerClock.NewYorkPlusSeven, firstMinutes: 30, holdMinutes: 30, stopAtr: 1m);
        var context = new StrategyContext(0.01m, 900, false);
        var decision = bars.FindIndex(bar => bar.Time == Server(15, 15)); // closes at 15:30

        Assert.Null(strategy.OnBarClose(bars[..decision], context));
        var signal = strategy.OnBarClose(bars[..(decision + 1)], context);
        Assert.Null(strategy.OnBarClose(bars[..(decision + 2)], context));

        Assert.Equal(TradeSide.Short, signal!.Side); // 09:30 to 10:00 went down
        Assert.Equal(30 * 60, signal.MaxHoldingSeconds);
    }

    [Fact]
    public void TheSmtStrategySellsAFailedSweepThatTheReferenceDidNotConfirm()
    {
        static List<HistoricalBar> Range(int count) =>
            [.. Enumerable.Range(0, count).Select(index => new HistoricalBar(1_800_000_000L + index * 900L, 100000, 100100, 99900, 100000, 10, 10, 0))];
        var bars = Range(40);
        bars[38] = bars[38] with { High = 100300, Close = 100050 };
        bars[39] = bars[39] with { Open = 100050, Low = 99800, Close = 99850 };
        var context = new StrategyContext(0.01m, 900, false);

        var unconfirmed = new SmtDivergenceStrategy(Range(40), lookback: 20, window: 2, targetR: 2m, bufferAtr: 0m).OnBarClose(bars, context);
        var confirmedReference = Range(40);
        confirmedReference[38] = confirmedReference[38] with { High = 100300 };
        var confirmed = new SmtDivergenceStrategy(confirmedReference, lookback: 20, window: 2, targetR: 2m, bufferAtr: 0m).OnBarClose(bars, context);
        var missingReference = new SmtDivergenceStrategy(Range(30), lookback: 20, window: 2).OnBarClose(bars, context);

        Assert.Equal(TradeSide.Short, unconfirmed!.Side);
        Assert.Equal(100300 - 99850, unconfirmed.StopPoints);
        Assert.Equal(2 * (100300 - 99850), unconfirmed.TargetPoints);
        Assert.Null(confirmed); // both markets made the new high: no divergence
        Assert.Null(missingReference);
    }
}
