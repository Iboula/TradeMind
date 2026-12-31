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
    public void KronosV2UsesOnlyTheDelayedDecisionAndTheRemainingHorizon()
    {
        var bars = Flat(40);
        var start = bars[0].Time - bars[0].Time % 900;
        for (var i = 0; i < bars.Count; i++)
            bars[i] = bars[i] with { Time = start + i * 900L, High = 100010, Low = 99990 };
        var now = bars[30].Time + 900;
        var forecasts = new KronosForecastSeries([new KronosForecast(now - 900, now, now + 2700, 1001m)]);
        var strategy = new KronosForecastStrategy(forecasts, 0.5m, 1m, 10m);
        var context = new StrategyContext(0.01m, 900, false);

        Assert.Null(strategy.OnBarClose(bars[..30], context));
        var signal = strategy.OnBarClose(bars[..31], context);
        Assert.Null(strategy.OnBarClose(bars[..32], context));
        Assert.Equal(TradeSide.Long, signal!.Side);
        Assert.Equal(2700, signal.MaxHoldingSeconds);
        Assert.Equal(now, signal.RequiredEntryTime);
        Assert.Equal(100090m, signal.EntryPriceLimit);

        // Forecast price is already below the current bid: the old origin return is not reused.
        bars[30] = bars[30] with { High = 100250, Low = 99990, Close = 100200 };
        Assert.Equal(TradeSide.Short, strategy.OnBarClose(bars[..31], context)!.Side);
        Assert.Null(strategy.OnBarClose(bars[..31], context with { DecisionTimeframeSeconds = 60 }));
    }

    [Fact]
    public void KronosReaderRefusesInstantaneousLegacyAndInvalidChronologies()
    {
        var clock = BrokerServerClock.NewYorkPlusSeven;
        const string row = "2026-01-01T12:00:00Z,2026-01-01T12:15:00Z,2026-01-01T13:00:00Z,1000,1001";
        var forecast = ExternalDataReaders.KronosForecasts([ExternalDataReaders.KronosHeader, row], clock).Single();
        Assert.Equal(900, forecast.AvailableAt - forecast.Origin);
        Assert.Equal(3600, forecast.ExpiresAt - forecast.Origin);
        Assert.Equal(1001m, forecast.PredictedClose);
        Assert.Throws<ArgumentException>(() => ExternalDataReaders.KronosForecasts(["forecast_utc,last_close,predicted_close_1h", row], clock).ToArray());
        Assert.Throws<ArgumentException>(() => ExternalDataReaders.KronosForecasts([ExternalDataReaders.KronosHeader, row.Replace("12:15:00", "12:00:00")], clock).ToArray());
        Assert.Throws<ArgumentException>(() => ExternalDataReaders.KronosForecasts([ExternalDataReaders.KronosHeader, row, row], clock).ToArray());
        Assert.Throws<ArgumentException>(() => new KronosForecastSeries([forecast, forecast]));
    }

    [Fact]
    public async Task ForecastFillMustStillSatisfyTimeAndPriceConstraints()
    {
        var bars = Flat(30);
        var timed = new StrategySignal(TradeSide.Long, 100, 200, "forecast", 300) { RequiredEntryTime = bars[3].Time, EntryPriceLimit = 100000 };
        var accepted = await RunAsync(bars, new ScriptedStrategy((3, timed)));
        Assert.Equal(bars[3].Time + 300, Assert.Single(accepted.Trades).ExitTime);
        var late = await RunAsync(bars, new ScriptedStrategy((3, timed with { RequiredEntryTime = bars[2].Time })));
        var expensive = await RunAsync(bars, new ScriptedStrategy((3, timed with { EntryPriceLimit = 99999 })));
        Assert.Empty(late.Trades);
        Assert.Empty(expensive.Trades);
        Assert.Empty(late.Opportunities);
        Assert.Empty(expensive.Opportunities);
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

        static List<HistoricalBar> Minutes(List<HistoricalBar> decisionBars) =>
            [.. decisionBars.SelectMany(bar => Enumerable.Range(0, 15).Select(i => bar with { Time = bar.Time + i * 60L }))];

        var unconfirmed = new SmtDivergenceStrategy(Minutes(Range(40)), lookback: 20, window: 2, targetR: 2m, bufferAtr: 0m).OnBarClose(bars, context);
        var confirmedReference = Range(40);
        confirmedReference[38] = confirmedReference[38] with { High = 100300 };
        var confirmed = new SmtDivergenceStrategy(Minutes(confirmedReference), lookback: 20, window: 2, targetR: 2m, bufferAtr: 0m).OnBarClose(bars, context);
        var missingReference = new SmtDivergenceStrategy(Minutes(Range(30)), lookback: 20, window: 2).OnBarClose(bars, context);

        Assert.Equal(TradeSide.Short, unconfirmed!.Side);
        Assert.Equal(100300 - 99850, unconfirmed.StopPoints);
        Assert.Equal(2 * (100300 - 99850), unconfirmed.TargetPoints);
        Assert.Equal(100300L, unconfirmed.AbsoluteStopPrice);
        Assert.Equal(98950L, unconfirmed.AbsoluteTargetPrice);
        Assert.Null(confirmed); // both markets made the new high: no divergence
        Assert.Null(missingReference);

        var partial = Minutes(Range(40));
        partial.RemoveAt(38 * 15 + 7); // missing minute in the reference sweep window
        Assert.Null(new SmtDivergenceStrategy(partial, lookback: 20, window: 2).OnBarClose(bars, context));
        var duplicate = Minutes(Range(40));
        duplicate[38 * 15 + 7] = duplicate[38 * 15 + 6]; // same count, missing minute hidden by duplicate
        Assert.Null(new SmtDivergenceStrategy(duplicate, lookback: 20, window: 2).OnBarClose(bars, context));
        var future = Minutes(Range(41));
        future[^1] = future[^1] with { High = 999999 };
        Assert.NotNull(new SmtDivergenceStrategy(future, lookback: 20, window: 2).OnBarClose(bars, context));
    }

    [Fact]
    public void TheIctStrategySellsTheRetracementAfterTheAsianHighIsTakenAndPriceIsInjectedDown()
    {
        const long price = 200000;
        var dayStart = 1_800_000_000L - (1_800_000_000L % 86400) + 86400 * 2; // today 00:00 server
        var bars = new List<HistoricalBar>();
        // Two previous days falling from price + 2000: a downtrend, with liquidity far above.
        for (var index = 0; index < 192; index++)
        {
            var level = price + 2000 - (index * 10);
            bars.Add(new HistoricalBar(dayStart - (192 - index) * 900L, level, level + 20, level - 25, level - 5, 10, 10, 0));
        }

        // Today, flat until 08:00 server; the Asian range (03:00 to 07:00) has a deep low at price - 300.
        for (var time = dayStart; time < dayStart + 8 * 3600; time += 900)
            bars.Add(new HistoricalBar(time, price, price + 20, time == dayStart + 5 * 3600 ? price - 300 : price - 20, price, 10, 10, 0));
        bars.Add(new HistoricalBar(dayStart + 8 * 3600, price, price + 60, price - 20, price + 10, 10, 10, 0));            // takes the Asian high
        bars.Add(new HistoricalBar(dayStart + 8 * 3600 + 900, price + 10, price + 15, price - 110, price - 100, 10, 10, 0)); // bank injection down
        bars.Add(new HistoricalBar(dayStart + 8 * 3600 + 1800, price - 100, price, price - 105, price - 10, 10, 10, 0));    // back into the 61.8-78.6 % zone

        var strategy = new IctLiquiditySweepStrategy(displacementAtr: 1m, expiryBars: 16);
        var context = new StrategyContext(0.01m, 900, false);
        StrategySignal? signal = null;
        for (var count = 1; count <= bars.Count; count++)
        {
            var result = strategy.OnBarClose(bars[..count], context);
            if (result is not null) { Assert.Equal(bars.Count, count); signal = result; }
        }

        Assert.Equal(TradeSide.Short, signal!.Side);
        Assert.InRange(signal.StopPoints, 70, 90); // behind the sweep high (price + 60) from price - 10, plus 0.1 ATR
        Assert.Equal(290, signal.TargetPoints);   // opposite liquidity: the Asian low
        Assert.Equal(price - 10 + signal.StopPoints, signal.AbsoluteStopPrice);
        Assert.Equal(price - 300, signal.AbsoluteTargetPrice);

        // A bar entirely above the Fibonacci zone is not a retracement into that zone.
        var outside = bars.ToList();
        outside[^1] = outside[^1] with { Open = price + 30, Low = price + 30, High = price + 50, Close = price + 40 };
        var strict = new IctLiquiditySweepStrategy(displacementAtr: 1m, expiryBars: 16);
        for (var count = 1; count <= outside.Count; count++)
            Assert.Null(strict.OnBarClose(outside[..count], context));

    }
}
