using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

public sealed record ValidationSettings(
    decimal InSampleShare = 0.6m,
    int RandomRuns = 200,
    int BootstrapIterations = 10_000,
    int MinimumTrades = 30,
    decimal Significance = 0.05m,
    int MinimumInSampleTrades = 10,
    int Seed = 20261229,
    int Trials = 1,
    int BootstrapBlockDays = 7,
    int MinimumBootstrapBlocks = 8);

/// <summary>
/// Statistical validation (spec 010, E7). The parameters are chosen on the in-sample part only; the chosen
/// variant is then run once on the out-of-sample part, which it never saw. An edge is claimed only when,
/// out of sample: there are enough trades, the net result is positive after costs, the bootstrap 95%
/// interval of the expectancy (in R) is above zero, and the strategy beats random entries made with the
/// same costs, risk rules and trade frequency.
/// </summary>
public sealed class StrategyValidator(BacktestEngine engine)
{
    public async Task<ValidationReport> ValidateAsync(
        HistoricalBarDataset dataset,
        string strategyName,
        IReadOnlyList<StrategyVariant> variants,
        BacktestSettings settings,
        ValidationSettings validation,
        CancellationToken cancellationToken,
        bool monthlyRestart = false)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(validation);
        if (variants.Count == 0) throw new ArgumentException("At least one variant is required.", nameof(variants));
        if (validation.InSampleShare is <= 0 or >= 1) throw new ArgumentOutOfRangeException(nameof(validation), "The in-sample share must be between 0 and 1.");

        var (inSample, outOfSample) = Split(dataset, validation.InSampleShare);

        IReadOnlyList<HistoricalBarDataset> inWindows = monthlyRestart ? Months(inSample) : [inSample];
        IReadOnlyList<HistoricalBarDataset> outWindows = monthlyRestart ? Months(outOfSample) : [outOfSample];
        var results = new List<(StrategyVariant Variant, BacktestStatistics Statistics)>();
        foreach (var variant in variants)
        {
            var runs = await RunWindowsAsync(inWindows, variant.Factory, settings, cancellationToken).ConfigureAwait(false);
            results.Add((variant, Combine(runs)));
        }

        // Best in-sample expectancy among variants with enough trades; otherwise the one with the most trades.
        var eligible = results.Where(item => item.Statistics.Trades >= validation.MinimumInSampleTrades).ToArray();
        var selected = eligible.Length > 0
            ? eligible.OrderByDescending(item => item.Statistics.AverageR).ThenByDescending(item => item.Statistics.Trades).First()
            : results.OrderByDescending(item => item.Statistics.Trades).First();

        return await JudgeAsync(dataset, strategyName, inSample.Bars[0].Time, outWindows, selected.Variant, results.Select(item => new VariantResult(item.Variant.Label, item.Statistics)).ToArray(), settings, validation, cancellationToken, monthlyRestart).ConfigureAwait(false);
    }

    /// <summary>
    /// Confirmation on fresh data: one variant whose parameters are frozen beforehand, judged on the whole
    /// dataset with the same criteria, without any tuning.
    /// </summary>
    /// <remarks>
    /// With <paramref name="monthlyRestart"/>, each calendar month (server time) starts again from the same
    /// capital with a fresh risk history, as if the account were refilled; trades are pooled across months.
    /// Without it, one drawdown stop early in a long period would end the test after a handful of trades.
    /// </remarks>
    public Task<ValidationReport> ConfirmAsync(HistoricalBarDataset dataset, string strategyName, StrategyVariant variant, BacktestSettings settings, ValidationSettings validation, CancellationToken cancellationToken, bool monthlyRestart = false)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(validation);
        if (dataset.Bars.Count < 2) throw new ArgumentException("At least two bars are required.", nameof(dataset));
        IReadOnlyList<HistoricalBarDataset> windows = monthlyRestart ? Months(dataset) : [dataset];
        return JudgeAsync(dataset, strategyName, dataset.Bars[0].Time, windows, variant, [], settings, validation, cancellationToken, monthlyRestart);
    }

    public static IReadOnlyList<HistoricalBarDataset> Months(HistoricalBarDataset dataset)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        return dataset.Bars
            .GroupBy(bar => { var time = DateTimeOffset.FromUnixTimeSeconds(bar.Time); return (time.Year * 12) + time.Month; })
            .Select(group => dataset with { Bars = group.ToArray() })
            .Where(window => window.Bars.Count >= 2)
            .ToArray();
    }

    /// <summary>Pools several independent runs (one per window) into one set of statistics.</summary>
    public static BacktestStatistics Combine(IReadOnlyList<BacktestResult> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Count == 1) return runs[0].Statistics;
        var trades = runs.SelectMany(run => run.Trades).ToArray();
        var wins = trades.Where(trade => trade.NetProfit > 0).ToArray();
        var losses = trades.Where(trade => trade.NetProfit <= 0).ToArray();
        var net = trades.Sum(trade => trade.NetProfit);
        var grossProfit = wins.Sum(trade => trade.NetProfit);
        var grossLoss = losses.Sum(trade => trade.NetProfit);
        int streak = 0, worst = 0;
        foreach (var trade in trades)
        {
            streak = trade.NetProfit <= 0 ? streak + 1 : 0;
            worst = Math.Max(worst, streak);
        }

        var start = runs[0].Statistics.StartingCapital;
        return new BacktestStatistics(
            trades.Length, wins.Length, losses.Length,
            trades.Length == 0 ? 0 : Math.Round(100m * wins.Length / trades.Length, 2),
            net, grossProfit, grossLoss,
            grossLoss == 0 ? null : Math.Round(grossProfit / -grossLoss, 3),
            trades.Length == 0 ? 0 : Math.Round(net / trades.Length, 2),
            trades.Length == 0 ? 0 : Math.Round(trades.Average(trade => trade.RMultiple), 3),
            wins.Length == 0 ? 0 : Math.Round(wins.Average(trade => trade.NetProfit), 2),
            losses.Length == 0 ? 0 : Math.Round(losses.Average(trade => trade.NetProfit), 2),
            runs.Max(run => run.Statistics.MaximumDrawdown), runs.Max(run => run.Statistics.MaximumDrawdownPercent), worst,
            runs.Sum(run => run.Statistics.TotalSpreadCost), runs.Sum(run => run.Statistics.TotalCommission), runs.Sum(run => run.Statistics.TotalSwap),
            start, start + net, start == 0 ? 0 : Math.Round(100m * net / start, 2),
            runs.Sum(run => run.Statistics.Signals), runs.Sum(run => run.Statistics.RejectedSignals), runs.Sum(run => run.Statistics.SignalsSkippedAfterGap))
        {
            MarkToMarketDrawdown = runs.Max(run => run.Statistics.MarkToMarketDrawdown),
            MarkToMarketDrawdownPercent = runs.Max(run => run.Statistics.MarkToMarketDrawdownPercent),
            IncompleteDecisionBars = runs.Sum(run => run.Statistics.IncompleteDecisionBars)
        };
    }

    private async Task<BacktestResult[]> RunWindowsAsync(IReadOnlyList<HistoricalBarDataset> windows, Func<IReadOnlyList<HistoricalBar>, IBarStrategy> factory, BacktestSettings settings, CancellationToken cancellationToken)
    {
        var results = new BacktestResult[windows.Count];
        for (var index = 0; index < windows.Count; index++)
            results[index] = await engine.RunAsync(windows[index], factory(windows[index].Bars), settings, cancellationToken).ConfigureAwait(false);
        return results;
    }

    private async Task<ValidationReport> JudgeAsync(HistoricalBarDataset dataset, string strategyName, long firstTime, IReadOnlyList<HistoricalBarDataset> windows, StrategyVariant selected, IReadOnlyList<VariantResult> variants, BacktestSettings settings, ValidationSettings validation, CancellationToken cancellationToken, bool monthlyRestart)
    {
        var runs = await RunWindowsAsync(windows, selected.Factory, settings, cancellationToken).ConfigureAwait(false);
        return await JudgeRunsAsync(dataset, strategyName, firstTime, windows, runs, selected.Label, variants, null, settings, validation, cancellationToken, monthlyRestart ? CapitalReplayMode.IndependentMonthly : CapitalReplayMode.Continuous).ConfigureAwait(false);
    }

    /// <summary>
    /// Rolling walk-forward: tune on <paramref name="trainMonths"/> calendar months, test the chosen variant on
    /// the next <paramref name="testMonths"/>, move forward by the test length and repeat. Every month restarts
    /// from the same capital. Only the test months are judged, pooled across folds.
    /// </summary>
    public async Task<ValidationReport> WalkForwardAsync(HistoricalBarDataset dataset, string strategyName, IReadOnlyList<StrategyVariant> variants, BacktestSettings settings, ValidationSettings validation, int trainMonths, int testMonths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(validation);
        if (variants.Count == 0) throw new ArgumentException("At least one variant is required.", nameof(variants));
        if (trainMonths < 1 || testMonths < 1) throw new ArgumentOutOfRangeException(nameof(trainMonths), "Train and test lengths must be at least one month.");
        var months = Months(dataset);
        if (months.Count < trainMonths + testMonths) throw new ArgumentException($"The walk-forward needs at least {trainMonths + testMonths} months of data; got {months.Count}.", nameof(dataset));

        var testWindows = new List<HistoricalBarDataset>();
        var testRuns = new List<BacktestResult>();
        var folds = new List<WalkForwardFold>();
        for (var start = trainMonths; start < months.Count; start += testMonths)
        {
            var train = months.Skip(start - trainMonths).Take(trainMonths).ToArray();
            var test = months.Skip(start).Take(testMonths).ToArray();
            (StrategyVariant Variant, BacktestStatistics Statistics)? best = null;
            foreach (var variant in variants)
            {
                var statistics = Combine(await RunWindowsAsync(train, variant.Factory, settings, cancellationToken).ConfigureAwait(false));
                var eligible = statistics.Trades >= validation.MinimumInSampleTrades;
                if (best is null
                    || (eligible && (best.Value.Statistics.Trades < validation.MinimumInSampleTrades || statistics.AverageR > best.Value.Statistics.AverageR))
                    || (!eligible && best.Value.Statistics.Trades < validation.MinimumInSampleTrades && statistics.Trades > best.Value.Statistics.Trades))
                    best = (variant, statistics);
            }

            var runs = await RunWindowsAsync(test, best!.Value.Variant.Factory, settings, cancellationToken).ConfigureAwait(false);
            var combined = Combine(runs);
            testWindows.AddRange(test);
            testRuns.AddRange(runs);
            folds.Add(new WalkForwardFold(
                $"{ServerMonth(test[0])} to {ServerMonth(test[^1])} (server time)",
                settings.Clock.ToUtc(train[0].Bars[0].Time), settings.Clock.ToUtc(test[0].Bars[0].Time), settings.Clock.ToUtc(test[^1].Bars[^1].Time),
                best.Value.Variant.Label, best.Value.Statistics.AverageR, combined.Trades, combined.NetProfit, combined.AverageR));
        }

        var labels = string.Join(" | ", folds.Select(fold => fold.SelectedVariant).Distinct());
        return await JudgeRunsAsync(dataset, strategyName, months[0].Bars[0].Time, testWindows, testRuns, labels, [], folds, settings, validation, cancellationToken, CapitalReplayMode.IndependentWalkForward).ConfigureAwait(false);
    }

    private static string ServerMonth(HistoricalBarDataset month) => DateTimeOffset.FromUnixTimeSeconds(month.Bars[0].Time).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<ValidationReport> JudgeRunsAsync(HistoricalBarDataset dataset, string strategyName, long firstTime, IReadOnlyList<HistoricalBarDataset> windows, IReadOnlyList<BacktestResult> runs, string selectedLabel, IReadOnlyList<VariantResult> variants, IReadOnlyList<WalkForwardFold>? folds, BacktestSettings settings, ValidationSettings validation, CancellationToken cancellationToken, string capitalMode)
    {
        if (validation.RandomRuns <= 0) throw new ArgumentOutOfRangeException(nameof(validation), "RandomRuns must be positive.");
        if (validation.MinimumBootstrapBlocks < 2) throw new ArgumentOutOfRangeException(nameof(validation), "At least two temporal blocks are required.");
        var temporal = BlockBootstrap(runs.SelectMany(run => run.Trades).ToArray(), validation.BootstrapBlockDays, validation.BootstrapIterations, validation.Seed);
        var interval = temporal.Interval;
        var statistics = Combine(runs);
        var benchmark = await RandomBenchmarkAsync(windows, statistics, settings, validation, cancellationToken).ConfigureAwait(false);
        var matched = await MatchedBenchmarkAsync(windows, runs, statistics, settings, validation, cancellationToken).ConfigureAwait(false);

        var reasons = new List<string>();
        ValidationVerdict verdict;
        if (statistics.Trades < validation.MinimumTrades)
        {
            verdict = ValidationVerdict.Inconclusive;
            reasons.Add($"Only {statistics.Trades} out-of-sample trades; at least {validation.MinimumTrades} are needed to decide.");
        }
        else if (statistics.NetProfit > 0 && temporal.ActiveBlocks < validation.MinimumBootstrapBlocks)
        {
            verdict = ValidationVerdict.Inconclusive;
            reasons.Add($"Only {temporal.ActiveBlocks} active {temporal.BlockDays}-day blocks; at least {validation.MinimumBootstrapBlocks} are needed for a positive verdict.");
        }
        else
        {
            if (statistics.NetProfit <= 0) reasons.Add($"Out of sample the net result is {statistics.NetProfit} {runs[0].Currency} after costs.");
            if (interval.Lower95 <= 0) reasons.Add($"The 95% interval of the expectancy is [{interval.Lower95}R; {interval.Upper95}R]; it includes zero or less.");
            if (benchmark.PValueAverageR >= validation.Significance) reasons.Add($"Random entries do as well in {benchmark.PValueAverageR:P1} of the runs (needs below {validation.Significance:P2}{(validation.Trials > 1 ? $", global alpha spending, trial {validation.Trials}" : "")}).");
            if (reasons.Count == 0 && (matched.MedianAverageR is not { } matchedMedian || statistics.AverageR <= matchedMedian || statistics.NetProfit <= matched.MedianNetProfit))
                reasons.Add("The candidate does not outperform the conditional matched-direction benchmark on both median net profit and mean R, or no matched trades are available.");
            verdict = reasons.Count == 0 ? ValidationVerdict.Edge : ValidationVerdict.NoEdge;
            if (verdict == ValidationVerdict.Edge && capitalMode != CapitalReplayMode.Continuous)
            {
                verdict = ValidationVerdict.Inconclusive;
                reasons.Add("Independent monthly accounts are diagnostic only; require continuous capital replay before a positive verdict.");
            }
            if (verdict == ValidationVerdict.Edge) reasons.Add("Research screen passed: profitable after costs, positive temporal-bootstrap interval and better than both random-entry and matched-direction baselines. This is not a promotion or proof of a calibrated null.");
        }

        return new ValidationReport(
            strategyName, dataset.Manifest.Instrument,
            settings.Clock.ToUtc(firstTime), settings.Clock.ToUtc(windows[0].Bars[0].Time), settings.Clock.ToUtc(windows[^1].Bars[^1].Time),
            variants,
            selectedLabel, statistics, interval, benchmark, validation.MinimumTrades, verdict, reasons, folds, validation.Trials, validation.Significance)
        {
            CapitalMode = capitalMode,
            TemporalBootstrap = temporal,
            MatchedDirection = matched
        };
    }

    public static (HistoricalBarDataset InSample, HistoricalBarDataset OutOfSample) Split(HistoricalBarDataset dataset, decimal inSampleShare)
    {
        var bars = dataset.Bars;
        var first = bars[0].Time;
        var cut = first + (long)((bars[^1].Time - first) * inSampleShare);
        var inSample = bars.Where(bar => bar.Time < cut).ToArray();
        var outOfSample = bars.Where(bar => bar.Time >= cut).ToArray();
        if (inSample.Length < 2 || outOfSample.Length < 2) throw new ArgumentException("Each part needs at least two bars.", nameof(dataset));
        return (dataset with { Bars = inSample }, dataset with { Bars = outOfSample });
    }

    /// <summary>Bootstrap of the mean R: resample the trades with replacement and read the 2.5% and 97.5% quantiles.</summary>
    public static ConfidenceInterval Bootstrap(IReadOnlyList<decimal> values, int iterations, int seed)
    {
        if (values.Count == 0) return new ConfidenceInterval(0, 0, 0, 1);
        var random = new Random(seed);
        var means = new double[iterations];
        var data = values.Select(value => (double)value).ToArray();
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            double sum = 0;
            for (var index = 0; index < data.Length; index++) sum += data[random.Next(data.Length)];
            means[iteration] = sum / data.Length;
        }

        Array.Sort(means);
        var atOrBelowZero = means.Count(mean => mean <= 0);
        return new ConfidenceInterval(
            Math.Round((decimal)data.Average(), 4),
            Math.Round((decimal)means[(int)(0.025 * (iterations - 1))], 4),
            Math.Round((decimal)means[(int)(0.975 * (iterations - 1))], 4),
            Math.Round((decimal)atOrBelowZero / iterations, 4));
    }

    /// <summary>
    /// Non-overlapping broker-time blocks anchored at Unix epoch. Resample entire active blocks;
    /// each replication is the trade-weighted mean, not the mean of unequal block means.
    /// Dependence within a block is preserved, not dependence between blocks.
    /// </summary>
    public static BlockBootstrapReport BlockBootstrap(IReadOnlyList<BacktestTrade> trades, int blockDays, int iterations, int seed)
    {
        ArgumentNullException.ThrowIfNull(trades);
        if (blockDays <= 0) throw new ArgumentOutOfRangeException(nameof(blockDays));
        if (iterations <= 0) throw new ArgumentOutOfRangeException(nameof(iterations));
        var blockSeconds = blockDays * 86400L;
        var blocks = trades.GroupBy(trade => trade.EntryTime / blockSeconds)
            .OrderBy(group => group.Key)
            .Select(group => (Sum: group.Sum(trade => trade.RMultiple), Count: group.Count())).ToArray();
        if (blocks.Length == 0) return new BlockBootstrapReport(blockDays, 0, new ConfidenceInterval(0, 0, 0, 1));

        var random = new Random(seed);
        var means = new decimal[iterations];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            decimal sum = 0;
            long count = 0;
            for (var index = 0; index < blocks.Length; index++)
            {
                var block = blocks[random.Next(blocks.Length)];
                sum += block.Sum;
                count += block.Count;
            }

            means[iteration] = sum / count;
        }

        Array.Sort(means);
        return new BlockBootstrapReport(blockDays, blocks.Length, new ConfidenceInterval(
            trades.Average(trade => trade.RMultiple),
            means[(int)(0.025 * (iterations - 1))],
            means[(int)(0.975 * (iterations - 1))],
            (decimal)means.Count(mean => mean <= 0) / iterations));
    }

    private async Task<MatchedDirectionReport> MatchedBenchmarkAsync(IReadOnlyList<HistoricalBarDataset> windows, IReadOnlyList<BacktestResult> original, BacktestStatistics statistic, BacktestSettings settings, ValidationSettings validation, CancellationToken cancellationToken)
    {
        var offered = original.Sum(run => run.Opportunities.Count);
        if (offered == 0 || statistic.Trades == 0)
            return new MatchedDirectionReport(offered, 0, 0, 0, 0, null, null, 0, 0, null);

        // Diagnostic only; limit its cost independently of the larger confirmatory random benchmark.
        var count = Math.Min(validation.RandomRuns, 200);
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(validation), "RandomRuns must be positive.");

        async Task<BacktestStatistics> ReplayAsync(ReplayDirection mode, int seed, CancellationToken token)
        {
            var results = new List<BacktestResult>(windows.Count);
            for (var index = 0; index < windows.Count; index++)
            {
                var strategy = new MatchedDirectionStrategy(original[index].Opportunities, mode, unchecked(seed * 397 ^ index));
                results.Add(await engine.RunAsync(windows[index], strategy, settings, token).ConfigureAwait(false));
            }

            return Combine(results);
        }

        var inverted = await ReplayAsync(ReplayDirection.Inverted, validation.Seed, cancellationToken).ConfigureAwait(false);
        var replay = new BacktestStatistics[count];
        await Parallel.ForAsync(0, count, cancellationToken, async (index, token) =>
        {
            replay[index] = await ReplayAsync(ReplayDirection.Random, unchecked(validation.Seed + index + 1), token).ConfigureAwait(false);
        }).ConfigureAwait(false);

        var traded = replay.Where(run => run.Trades > 0).ToArray();
        return new MatchedDirectionReport(offered, count, traded.Length,
            Median(replay.Select(run => (decimal)run.Trades)), Median(replay.Select(run => run.NetProfit)),
            traded.Length == 0 ? null : Median(traded.Select(run => run.AverageR)),
            traded.Length == 0 ? null : (decimal)traded.Count(run => run.AverageR >= statistic.AverageR) / traded.Length,
            inverted.Trades, inverted.NetProfit, inverted.Trades == 0 ? null : inverted.AverageR);
    }

    private static decimal Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private async Task<RandomBenchmark> RandomBenchmarkAsync(IReadOnlyList<HistoricalBarDataset> windows, BacktestStatistics strategy, BacktestSettings settings, ValidationSettings validation, CancellationToken cancellationToken)
    {
        // Same entry frequency as the strategy: signals per decision bar.
        var decisionBars = Math.Max(1, windows.Sum(window => (window.Bars[^1].Time - window.Bars[0].Time) / settings.DecisionTimeframeSeconds));
        var probability = Math.Clamp((decimal)Math.Max(1, strategy.Signals) / decisionBars, 0.001m, 0.5m);
        var runs = new (decimal Net, decimal AverageR)[validation.RandomRuns];
        await Parallel.ForAsync(0, validation.RandomRuns, cancellationToken, async (run, token) =>
        {
            var seed = validation.Seed + run + 1;
            var results = await RunWindowsAsync(windows, bars => new RandomEntryStrategy(unchecked((seed * 397) ^ (int)(bars[0].Time / 60)), probability), settings, token).ConfigureAwait(false);
            var combined = Combine(results);
            runs[run] = (combined.NetProfit, combined.AverageR);
        }).ConfigureAwait(false);

        // One-sided p-values with the +1 correction: share of random runs at least as good as the strategy.
        var netP = (decimal)(runs.Count(item => item.Net >= strategy.NetProfit) + 1) / (validation.RandomRuns + 1);
        var rP = (decimal)(runs.Count(item => item.AverageR >= strategy.AverageR) + 1) / (validation.RandomRuns + 1);
        return new RandomBenchmark(validation.RandomRuns, Math.Round(probability, 4), Median(runs.Select(item => item.Net)), Median(runs.Select(item => item.AverageR)), netP, rP);
    }
}
