using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Tests;

public sealed class BrokerServerClockTests
{
    private static long Server(int year, int month, int day, int hour, int minute) =>
        new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    [Fact]
    public void WinterServerTimeIsUtcPlusTwo()
    {
        // VT Markets demo history on 29 December 2026: 07:41 on the server was 05:41 UTC.
        var utc = BrokerServerClock.NewYorkPlusSeven.ToUtc(Server(2026, 12, 29, 7, 41));

        Assert.Equal(new DateTimeOffset(2026, 12, 29, 5, 41, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void SummerServerTimeIsUtcPlusThree()
    {
        // US payrolls at 08:30 New York (12:30 UTC in September) appear at 15:30 server time.
        var utc = BrokerServerClock.NewYorkPlusSeven.ToUtc(Server(2026, 9, 4, 15, 30));

        Assert.Equal(new DateTimeOffset(2026, 9, 4, 12, 30, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void TheOffsetChangesWithUsDaylightSavingTime()
    {
        var clock = BrokerServerClock.NewYorkPlusSeven;

        Assert.Equal(TimeSpan.FromHours(3), clock.OffsetAt(Server(2026, 10, 31, 12, 0)));
        Assert.Equal(TimeSpan.FromHours(2), clock.OffsetAt(Server(2026, 11, 2, 12, 0)));
        Assert.Equal(TimeSpan.FromHours(2), clock.OffsetAt(Server(2026, 3, 7, 12, 0)));
        Assert.Equal(TimeSpan.FromHours(3), clock.OffsetAt(Server(2026, 3, 9, 12, 0)));
    }

    [Fact]
    public void AFixedClockKeepsOneOffset()
    {
        var clock = BrokerServerClock.Fixed(TimeSpan.FromHours(2));

        Assert.Equal(new DateTimeOffset(2026, 9, 4, 13, 30, 0, TimeSpan.Zero), clock.ToUtc(Server(2026, 9, 4, 15, 30)));
    }
}

public sealed class DataQualityAnalyzerTests
{
    private static readonly DataQualityAnalyzer Analyzer = new(BrokerServerClock.NewYorkPlusSeven);

    /// <summary>Server epoch for a New York wall-clock time on a new-york+7 server.</summary>
    private static long ServerFromNewYork(DateTime newYork) => new DateTimeOffset(newYork.AddHours(7), TimeSpan.Zero).ToUnixTimeSeconds();

    private static HistoricalBar Bar(long time, int index, int spread = 27)
    {
        var close = 360000 + (index % 7) - 3;
        return new HistoricalBar(time, close, close + 2, close - 2, close, 50, spread, 0);
    }

    /// <summary>Gold M1 bars on CME hours: Sunday 18:00 to Friday 17:00 New York, break 17:00 to 18:00.</summary>
    private static List<HistoricalBar> GoldWeeks(DateTime sundayNewYork, int weeks, Func<DateTime, bool>? skip = null)
    {
        var bars = new List<HistoricalBar>();
        var end = sundayNewYork.AddDays(7 * weeks);
        for (var time = sundayNewYork.Date.AddHours(18); time < end; time = time.AddMinutes(1))
        {
            var open = time.DayOfWeek switch
            {
                DayOfWeek.Saturday => false,
                DayOfWeek.Sunday => time.Hour >= 18,
                DayOfWeek.Friday => time.Hour < 17,
                _ => time.Hour != 17
            };
            if (open && skip?.Invoke(time) != true) bars.Add(Bar(ServerFromNewYork(time), bars.Count));
        }

        return bars;
    }

    private static List<HistoricalBar> AroundTheClock(DateTime startNewYork, int minutes, Func<DateTime, bool>? skip = null)
    {
        var bars = new List<HistoricalBar>();
        for (var index = 0; index < minutes; index++)
        {
            var time = startNewYork.AddMinutes(index);
            if (skip?.Invoke(time) != true) bars.Add(Bar(ServerFromNewYork(time), bars.Count, 1700));
        }

        return bars;
    }

    /// <summary>Forex M1 bars: Sunday 17:00 to Friday 17:00 New York, rollover pause 16:57 to 17:01 every day.</summary>
    private static List<HistoricalBar> ForexWeeks(DateTime sundayNewYork, int weeks, int hoursLate = 0)
    {
        var bars = new List<HistoricalBar>();
        var end = sundayNewYork.AddDays(7 * weeks);
        for (var time = sundayNewYork.Date.AddHours(17); time < end; time = time.AddMinutes(1))
        {
            var open = time.DayOfWeek switch
            {
                DayOfWeek.Saturday => false,
                DayOfWeek.Sunday => time.Hour >= 17,
                DayOfWeek.Friday => time.Hour < 17,
                _ => true
            } && !(time.TimeOfDay >= new TimeSpan(16, 57, 0) && time.TimeOfDay < new TimeSpan(17, 1, 0) && time.DayOfWeek != DayOfWeek.Sunday);
            if (open) bars.Add(Bar(ServerFromNewYork(time.AddHours(hoursLate)), bars.Count, 14));
        }

        return bars;
    }

    [Fact]
    public void ForexWeekendsConfirmTheClockAndTheRolloverPauseIsShort()
    {
        var report = Analyzer.Analyze(Dataset(ForexWeeks(new DateTime(2026, 9, 13), 3), "EURUSD"), TradingSessionProfile.ForInstrument("EURUSD")!);

        Assert.Equal(DataQualityVerdict.Pass, report.Verdict);
        Assert.Equal(1m, report.ClockAgreement);
        Assert.Equal(2, report.Gaps.Count(gap => gap.Kind == GapKind.Weekend));
        Assert.DoesNotContain(report.Gaps, gap => gap.Kind == GapKind.Unexpected);
    }

    [Fact]
    public void ForexWithTheWrongClockFails()
    {
        var report = Analyzer.Analyze(Dataset(ForexWeeks(new DateTime(2026, 9, 13), 6, hoursLate: 2), "EURUSD"), TradingSessionProfile.Forex);

        Assert.Equal(DataQualityVerdict.Fail, report.Verdict);
        Assert.Contains(report.Findings, finding => finding.Code == "CLOCK_MISMATCH" && finding.Message.Contains("weekend closures"));
    }

    [Fact]
    public void UsIndicesUseCmeEquityHours()
    {
        var report = Analyzer.Analyze(Dataset(GoldWeeks(new DateTime(2026, 9, 13), 2), "US500"), TradingSessionProfile.ForInstrument("NAS100")!);

        Assert.Equal(DataQualityVerdict.Pass, report.Verdict);
        Assert.Equal("cme-equity-index", TradingSessionProfile.ForInstrument("US500")!.Name);
    }

    private static HistoricalBarDataset Dataset(IReadOnlyList<HistoricalBar> bars, string instrument = "XAUUSD") =>
        new(TestDatasets.Manifest([], bars.Count) with { Instrument = instrument }, bars);

    [Fact]
    public void CleanGoldSessionsPassAndEveryClosureIsExplained()
    {
        // Two summer weeks: the clock must follow US daylight saving time.
        var report = Analyzer.Analyze(Dataset(GoldWeeks(new DateTime(2026, 9, 13), 2)), TradingSessionProfile.CmeMetals);

        Assert.Equal(DataQualityVerdict.Pass, report.Verdict);
        Assert.Equal(1m, report.ClockAgreement);
        Assert.Equal(8, report.Gaps.Count(gap => gap.Kind == GapKind.DailyBreak));
        Assert.Equal(1, report.Gaps.Count(gap => gap.Kind == GapKind.Weekend));
        Assert.Equal(0, report.MissingBarsInSession);
        Assert.Equal(new DateTimeOffset(2026, 9, 13, 22, 0, 0, TimeSpan.Zero), report.FirstBarUtc);
    }

    [Fact]
    public void AWrongServerClockFailsTheReport()
    {
        var wrongClock = new DataQualityAnalyzer(BrokerServerClock.Fixed(TimeSpan.FromHours(2)));

        var report = wrongClock.Analyze(Dataset(GoldWeeks(new DateTime(2026, 9, 13), 2)), TradingSessionProfile.CmeMetals);

        Assert.Equal(DataQualityVerdict.Fail, report.Verdict);
        Assert.Contains(report.Findings, finding => finding.Code == "CLOCK_MISMATCH");
    }

    [Fact]
    public void MissingDataInsideASessionNeedsReviewButAFewMissingMinutesDoNot()
    {
        var outage = new DateTime(2026, 10, 7, 14, 0, 0);
        var bars = GoldWeeks(new DateTime(2026, 10, 4), 1, time =>
            (time >= outage && time < outage.AddMinutes(110)) || (time >= outage.AddHours(-3) && time < outage.AddHours(-3).AddMinutes(3)));

        var report = Analyzer.Analyze(Dataset(bars), TradingSessionProfile.CmeMetals);

        Assert.Equal(DataQualityVerdict.Review, report.Verdict);
        var unexpected = Assert.Single(report.Gaps, gap => gap.Kind == GapKind.Unexpected);
        Assert.Equal(110, unexpected.MissingBars(60));
        Assert.Single(report.Gaps, gap => gap.Kind == GapKind.Short);
        Assert.Equal(113, report.MissingBarsInSession);
        Assert.Contains(report.Findings, finding => finding.Code == "UNEXPECTED_GAPS");
    }

    [Fact]
    public void AnEarlyHolidayCloseIsAnInformationalClosure()
    {
        // Christmas Eve: early close at 13:45 New York, reopening Sunday 18:00.
        var bars = GoldWeeks(new DateTime(2026, 12, 20), 2, time => time >= new DateTime(2026, 12, 24, 13, 45, 0) && time < new DateTime(2026, 12, 27, 18, 0, 0));

        var report = Analyzer.Analyze(Dataset(bars), TradingSessionProfile.CmeMetals);

        Assert.Equal(DataQualityVerdict.Pass, report.Verdict);
        Assert.Single(report.Gaps, gap => gap.Kind == GapKind.Closure);
        Assert.Contains(report.Findings, finding => finding.Code == "CLOSURES");
    }

    [Fact]
    public void AnyLongGapOnAnAroundTheClockMarketNeedsReview()
    {
        var bars = AroundTheClock(new DateTime(2026, 12, 25), 3 * 1440, time => time >= new DateTime(2026, 12, 26, 18, 59, 0) && time < new DateTime(2026, 12, 27, 16, 59, 0));

        var report = Analyzer.Analyze(Dataset(bars, "BTCUSD"), TradingSessionProfile.AroundTheClock);

        Assert.Equal(DataQualityVerdict.Review, report.Verdict);
        Assert.Equal(1320, Assert.Single(report.Gaps).MissingBars(60));
    }

    [Fact]
    public void ARevertingSpikeNeedsReviewWhileANewsMoveIsInformational()
    {
        var spike = AroundTheClock(new DateTime(2026, 12, 1), 600);
        spike[300] = spike[300] with { Close = spike[300].Close + 3000, High = spike[300].Close + 3002 };

        var spikeReport = Analyzer.Analyze(Dataset(spike, "BTCUSD"), TradingSessionProfile.AroundTheClock);

        Assert.Equal(DataQualityVerdict.Review, spikeReport.Verdict);
        Assert.Equal(PriceAnomalyKind.Spike, Assert.Single(spikeReport.Anomalies).Kind);

        var news = AroundTheClock(new DateTime(2026, 12, 1), 600)
            .Select((bar, index) => index < 300 ? bar : bar with { Open = bar.Open + 3000, High = bar.High + 3000, Low = bar.Low + 3000, Close = bar.Close + 3000 })
            .ToList();

        var newsReport = Analyzer.Analyze(Dataset(news, "BTCUSD"), TradingSessionProfile.AroundTheClock);

        Assert.Equal(DataQualityVerdict.Pass, newsReport.Verdict);
        Assert.Equal(PriceAnomalyKind.LargeMove, Assert.Single(newsReport.Anomalies).Kind);
    }

    [Fact]
    public void StalePricesAndSpreadSpikesNeedReview()
    {
        var bars = AroundTheClock(new DateTime(2026, 12, 1), 600);
        var frozen = bars[99].Close;
        for (var index = 100; index < 120; index++)
            bars[index] = bars[index] with { Open = frozen, High = frozen, Low = frozen, Close = frozen };
        bars[400] = bars[400] with { Spread = 9000 };

        var report = Analyzer.Analyze(Dataset(bars, "BTCUSD"), TradingSessionProfile.AroundTheClock);

        Assert.Equal(DataQualityVerdict.Review, report.Verdict);
        Assert.Contains(report.Anomalies, item => item.Kind == PriceAnomalyKind.StalePrices);
        Assert.Contains(report.Anomalies, item => item.Kind == PriceAnomalyKind.SpreadSpike && item.Time == bars[400].Time);
        Assert.Equal(1700, report.Spread.Median);
        Assert.Equal(9000, report.Spread.Maximum);
    }

    [Fact]
    public void AlwaysWarnsThatBarSpreadIsTheMinimum()
    {
        var report = Analyzer.Analyze(Dataset(AroundTheClock(new DateTime(2026, 12, 1), 60), "BTCUSD"), TradingSessionProfile.AroundTheClock);

        Assert.Contains(report.Findings, finding => finding.Code == "BAR_SPREAD_IS_MINIMUM");
    }

    [Fact]
    public void KnowsTheSessionsOfTheProjectInstruments()
    {
        Assert.Same(TradingSessionProfile.CmeMetals, TradingSessionProfile.ForInstrument("XAUUSD"));
        Assert.Same(TradingSessionProfile.AroundTheClock, TradingSessionProfile.ForInstrument("btcusd"));
        Assert.Same(TradingSessionProfile.Forex, TradingSessionProfile.ForInstrument("EURUSD"));
        Assert.Null(TradingSessionProfile.ForInstrument("GER40"));
    }

    [Fact]
    public void RefusesADatasetWithFewerThanTwoBars() =>
        Assert.Equal("TOO_FEW_BARS", Assert.Throws<MarketDatasetException>(() =>
            Analyzer.Analyze(Dataset([Bar(ServerFromNewYork(new DateTime(2026, 12, 1)), 0)], "BTCUSD"), TradingSessionProfile.AroundTheClock)).Code);
}
