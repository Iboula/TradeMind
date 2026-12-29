using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Application.Quality;

/// <summary>
/// Data quality checks for verified bar datasets (FR-03): server time to UTC, gaps classified against
/// the instrument's sessions, price anomalies and spread statistics. The analyzer only reports;
/// it never changes or drops a bar.
/// </summary>
public sealed class DataQualityAnalyzer
{
    public const int ShortGapMaximumBars = 5;
    public const decimal SpikeSigmas = 30m;
    public const int StaleRunMinimumBars = 15;
    public const decimal SpreadSpikeFactor = 3m;
    public const decimal MinimumClockAgreement = 0.9m;
    public const int MaximumListedAnomalies = 200;

    private static readonly TimeSpan CloseTolerance = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan OpenTolerance = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MaximumClosure = TimeSpan.FromDays(4);
    private static readonly TimeZoneInfo NewYork = FindNewYork();

    private readonly BrokerServerClock clock;

    public DataQualityAnalyzer(BrokerServerClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        this.clock = clock;
    }

    public DataQualityReport Analyze(HistoricalBarDataset dataset, TradingSessionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(profile);
        var bars = dataset.Bars;
        var manifest = dataset.Manifest;
        if (bars.Count < 2) throw new MarketDatasetException("TOO_FEW_BARS", "At least two bars are needed for a quality report.");
        var step = HistoricalTimeframes.Seconds[manifest.Timeframe!];
        var findings = new List<DataQualityFinding>();

        var gaps = new List<DataGap>();
        int breakCandidates = 0, breakMatches = 0;
        for (var index = 1; index < bars.Count; index++)
        {
            var before = bars[index - 1].Time;
            var after = bars[index].Time;
            if (after - before == step) continue;
            var kind = Classify(before, after, step, profile, out var isBreakCandidate, out var matchesBreak);
            if (isBreakCandidate)
            {
                breakCandidates++;
                if (matchesBreak) breakMatches++;
            }

            gaps.Add(new DataGap(kind, before, after, clock.ToUtc(before), clock.ToUtc(after)));
        }

        var clockAgreement = breakCandidates == 0 ? 1m : Math.Round((decimal)breakMatches / breakCandidates, 4);
        var missingInSession = gaps.Where(gap => gap.Kind is GapKind.Short or GapKind.Unexpected).Sum(gap => gap.MissingBars(step));

        var (anomalies, sigma) = FindPriceAnomalies(bars, step);
        var spread = SpreadStatisticsOf(bars);
        foreach (var bar in bars)
        {
            if (spread.Median > 0 && bar.Spread > SpreadSpikeFactor * spread.Median)
                anomalies.Add(new PriceAnomaly(PriceAnomalyKind.SpreadSpike, bar.Time, clock.ToUtc(bar.Time), bar.Spread, $"spread {bar.Spread} points, median {spread.Median}"));
        }

        anomalies.Sort((left, right) => left.Time.CompareTo(right.Time));
        var verdict = DataQualityVerdict.Pass;
        if (!profile.TradesAroundTheClock && breakCandidates >= 5 && clockAgreement < MinimumClockAgreement)
        {
            verdict = DataQualityVerdict.Fail;
            findings.Add(new DataQualityFinding("CLOCK_MISMATCH",
                $"Only {clockAgreement:P0} of the {(profile.DailyOpenNewYork > profile.DailyCloseNewYork ? "daily breaks" : "weekend closures")} fall at {profile.DailyCloseNewYork:HH\\:mm} New York with the clock '{clock.Name}'. The server time cannot be converted to UTC reliably."));
        }

        void Review(string code, string message)
        {
            findings.Add(new DataQualityFinding(code, message));
            if (verdict == DataQualityVerdict.Pass) verdict = DataQualityVerdict.Review;
        }

        var unexpected = gaps.Where(gap => gap.Kind == GapKind.Unexpected).ToArray();
        if (unexpected.Length > 0)
        {
            var longest = unexpected.MaxBy(gap => gap.FirstBarAfter - gap.LastBarBefore)!;
            Review("UNEXPECTED_GAPS", $"{unexpected.Length} gaps that no session rule explains, {unexpected.Sum(gap => gap.MissingBars(step))} bars missing; the longest starts {longest.LastBarBeforeUtc:yyyy-MM-dd HH:mm} UTC and lasts {TimeSpan.FromSeconds(longest.FirstBarAfter - longest.LastBarBefore).TotalHours:0.#} h.");
        }

        var spikes = anomalies.Count(item => item.Kind == PriceAnomalyKind.Spike);
        if (spikes > 0) Review("PRICE_SPIKES", $"{spikes} moves above {SpikeSigmas} sigma that reverse at once; check them before a backtest uses them.");
        var stale = anomalies.Count(item => item.Kind == PriceAnomalyKind.StalePrices);
        if (stale > 0) Review("STALE_PRICES", $"{stale} runs of at least {StaleRunMinimumBars} bars without any price change.");
        var spreadSpikes = anomalies.Count(item => item.Kind == PriceAnomalyKind.SpreadSpike);
        if (spreadSpikes > 0) Review("SPREAD_SPIKES", $"{spreadSpikes} bars with a spread above {SpreadSpikeFactor} times the median.");

        var closures = gaps.Count(gap => gap.Kind == GapKind.Closure);
        if (closures > 0) findings.Add(new DataQualityFinding("CLOSURES", $"{closures} closures outside the usual sessions (holidays or early closes); informational."));
        var largeMoves = anomalies.Count(item => item.Kind == PriceAnomalyKind.LargeMove);
        if (largeMoves > 0) findings.Add(new DataQualityFinding("LARGE_MOVES", $"{largeMoves} moves above {SpikeSigmas} sigma that hold, typical of news; informational."));
        findings.Add(new DataQualityFinding("BAR_SPREAD_IS_MINIMUM", "MT5 bar spread is the lowest spread seen during the bar; confirm the real spread with ticks before relying on it for costs."));

        var listed = anomalies.Count > MaximumListedAnomalies ? anomalies.Take(MaximumListedAnomalies).ToArray() : anomalies.ToArray();
        return new DataQualityReport(
            manifest.Instrument, manifest.Timeframe!, bars.Count, clock.ToUtc(bars[0].Time), clock.ToUtc(bars[^1].Time),
            clock.Name, clockAgreement, missingInSession, gaps, listed, spread, Math.Round(sigma, 8), findings, verdict);
    }

    private GapKind Classify(long before, long after, int step, TradingSessionProfile profile, out bool isBreakCandidate, out bool matchesBreak)
    {
        isBreakCandidate = false;
        matchesBreak = false;
        var missing = (after - before) / step - 1;
        if (missing <= ShortGapMaximumBars) return GapKind.Short;
        if (profile.TradesAroundTheClock) return GapKind.Unexpected;

        // The gap starts when the bar after the last one would have opened.
        var start = ToNewYork(before + step);
        var end = ToNewYork(after);
        var duration = end - start;
        var close = profile.DailyCloseNewYork.ToTimeSpan();
        var open = profile.DailyOpenNewYork.ToTimeSpan();
        var startsAtClose = Near(start.TimeOfDay, close, CloseTolerance, earlyOnly: true);
        var endsAtOpen = Near(end.TimeOfDay, open, OpenTolerance, earlyOnly: false);

        // Forex has no daily break, only a rollover pause of a few minutes: the weekend closure tells whether the clock is right.
        var hasDailyBreak = open > close;
        if (!hasDailyBreak && start.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday && duration >= TimeSpan.FromDays(1.5) && duration < TimeSpan.FromDays(2.5))
        {
            isBreakCandidate = true;
            matchesBreak = start.DayOfWeek == DayOfWeek.Friday && end.DayOfWeek == DayOfWeek.Sunday && startsAtClose && endsAtOpen;
            if (matchesBreak) return GapKind.Weekend;
        }

        if (hasDailyBreak && start.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Thursday && duration < TimeSpan.FromHours(3))
        {
            // A gap that has the length of the daily break, or touches its window, tells whether the clock is right.
            var breakLength = open - close;
            var hasBreakLength = (duration - breakLength).Duration() <= TimeSpan.FromMinutes(10);
            var touchesWindow = end.Date == start.Date && start.TimeOfDay <= open && end.TimeOfDay >= close;
            if (hasBreakLength || touchesWindow)
            {
                isBreakCandidate = true;
                matchesBreak = startsAtClose && endsAtOpen && end.Date == start.Date;
                if (matchesBreak) return GapKind.DailyBreak;
            }

            return duration >= TimeSpan.FromMinutes(30) && endsAtOpen ? GapKind.Closure : GapKind.Unexpected;
        }

        if (start.DayOfWeek == DayOfWeek.Friday && end.DayOfWeek == DayOfWeek.Sunday && startsAtClose && endsAtOpen && duration < TimeSpan.FromDays(2.5))
            return GapKind.Weekend;
        if (duration >= TimeSpan.FromMinutes(30) && duration <= MaximumClosure && endsAtOpen)
            return GapKind.Closure;
        return GapKind.Unexpected;
    }

    private static bool Near(TimeSpan actual, TimeSpan expected, TimeSpan tolerance, bool earlyOnly)
    {
        var difference = actual - expected;
        return earlyOnly
            ? difference <= TimeSpan.FromMinutes(5) && difference >= -tolerance
            : difference.Duration() <= tolerance;
    }

    private DateTime ToNewYork(long serverTime) => TimeZoneInfo.ConvertTime(clock.ToUtc(serverTime), NewYork).DateTime;

    private (List<PriceAnomaly> Anomalies, decimal Sigma) FindPriceAnomalies(IReadOnlyList<HistoricalBar> bars, int step)
    {
        var anomalies = new List<PriceAnomaly>();
        var returns = new List<(int Index, double Value)>();
        for (var index = 1; index < bars.Count; index++)
        {
            if (bars[index].Time - bars[index - 1].Time == step)
                returns.Add((index, Math.Log((double)bars[index].Close / bars[index - 1].Close)));
        }

        if (returns.Count == 0) return (anomalies, 0m);
        var absolute = returns.Select(item => Math.Abs(item.Value)).Order().ToArray();
        var median = absolute.Length % 2 == 1 ? absolute[absolute.Length / 2] : (absolute[(absolute.Length / 2) - 1] + absolute[absolute.Length / 2]) / 2;
        var sigma = 1.4826 * median;
        if (sigma > 0)
        {
            var threshold = (double)SpikeSigmas * sigma;
            var skipUntil = -1;
            foreach (var (index, value) in returns)
            {
                // The bar that reverses a spike is part of the spike, not a second anomaly.
                if (index <= skipUntil || Math.Abs(value) <= threshold) continue;
                var reverts = index + 1 < bars.Count
                    && bars[index + 1].Time - bars[index].Time == step
                    && Math.Log((double)bars[index + 1].Close / bars[index].Close) is var next
                    && next * value < 0
                    && Math.Abs(next) > 0.5 * Math.Abs(value);
                if (reverts) skipUntil = index + 1;
                anomalies.Add(new PriceAnomaly(
                    reverts ? PriceAnomalyKind.Spike : PriceAnomalyKind.LargeMove,
                    bars[index].Time, clock.ToUtc(bars[index].Time), Math.Round((decimal)(value * 100), 4),
                    $"{value * 100:0.###}% in one bar, {Math.Abs(value) / sigma:0} sigma"));
            }
        }

        var run = 0;
        for (var index = 1; index < bars.Count; index++)
        {
            var bar = bars[index];
            var flat = bar.Open == bar.High && bar.High == bar.Low && bar.Low == bar.Close && bar.Close == bars[index - 1].Close && bar.Time - bars[index - 1].Time == step;
            run = flat ? run + 1 : 0;
            if (run == StaleRunMinimumBars)
            {
                var first = bars[index - StaleRunMinimumBars + 1];
                anomalies.Add(new PriceAnomaly(PriceAnomalyKind.StalePrices, first.Time, clock.ToUtc(first.Time), bar.Close, $"price unchanged for at least {StaleRunMinimumBars} bars"));
            }
        }

        return (anomalies, (decimal)sigma);
    }

    private static SpreadStatistics SpreadStatisticsOf(IReadOnlyList<HistoricalBar> bars) => new(
        ContractSpecifications.SpreadPercentile(bars, 0.5m),
        ContractSpecifications.SpreadPercentile(bars, 0.95m),
        ContractSpecifications.SpreadPercentile(bars, 0.99m),
        bars.Max(bar => bar.Spread));

    private static TimeZoneInfo FindNewYork()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        }
    }
}
