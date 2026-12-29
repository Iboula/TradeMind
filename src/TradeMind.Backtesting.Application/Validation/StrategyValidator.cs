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
    int Seed = 20261229);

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
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(validation);
        if (variants.Count == 0) throw new ArgumentException("At least one variant is required.", nameof(variants));
        if (validation.InSampleShare is <= 0 or >= 1) throw new ArgumentOutOfRangeException(nameof(validation), "The in-sample share must be between 0 and 1.");

        var (inSample, outOfSample) = Split(dataset, validation.InSampleShare);

        var results = new List<(StrategyVariant Variant, BacktestStatistics Statistics)>();
        foreach (var variant in variants)
        {
            var result = await engine.RunAsync(inSample, variant.Factory(inSample.Bars), settings, cancellationToken).ConfigureAwait(false);
            results.Add((variant, result.Statistics));
        }

        // Best in-sample expectancy among variants with enough trades; otherwise the one with the most trades.
        var eligible = results.Where(item => item.Statistics.Trades >= validation.MinimumInSampleTrades).ToArray();
        var selected = eligible.Length > 0
            ? eligible.OrderByDescending(item => item.Statistics.AverageR).ThenByDescending(item => item.Statistics.Trades).First()
            : results.OrderByDescending(item => item.Statistics.Trades).First();

        var oos = await engine.RunAsync(outOfSample, selected.Variant.Factory(outOfSample.Bars), settings, cancellationToken).ConfigureAwait(false);
        var rMultiples = oos.Trades.Select(trade => trade.RMultiple).ToArray();
        var interval = Bootstrap(rMultiples, validation.BootstrapIterations, validation.Seed);
        var benchmark = await RandomBenchmarkAsync(outOfSample, oos, settings, validation, cancellationToken).ConfigureAwait(false);

        var reasons = new List<string>();
        var statistics = oos.Statistics;
        ValidationVerdict verdict;
        if (statistics.Trades < validation.MinimumTrades)
        {
            verdict = ValidationVerdict.Inconclusive;
            reasons.Add($"Only {statistics.Trades} out-of-sample trades; at least {validation.MinimumTrades} are needed to decide.");
        }
        else
        {
            if (statistics.NetProfit <= 0) reasons.Add($"Out of sample the net result is {statistics.NetProfit} {oos.Currency} after costs.");
            if (interval.Lower95 <= 0) reasons.Add($"The 95% interval of the expectancy is [{interval.Lower95}R; {interval.Upper95}R]; it includes zero or less.");
            if (benchmark.PValueAverageR >= validation.Significance) reasons.Add($"Random entries do as well in {benchmark.PValueAverageR:P0} of the runs (needs below {validation.Significance:P0}).");
            verdict = reasons.Count == 0 ? ValidationVerdict.Edge : ValidationVerdict.NoEdge;
            if (verdict == ValidationVerdict.Edge) reasons.Add("Profitable out of sample, expectancy above zero with 95% confidence, and better than random entries.");
        }

        return new ValidationReport(
            strategyName, dataset.Manifest.Instrument,
            settings.Clock.ToUtc(inSample.Bars[0].Time), settings.Clock.ToUtc(outOfSample.Bars[0].Time), settings.Clock.ToUtc(outOfSample.Bars[^1].Time),
            results.Select(item => new VariantResult(item.Variant.Label, item.Statistics)).ToArray(),
            selected.Variant.Label, statistics, interval, benchmark, validation.MinimumTrades, verdict, reasons);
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

    private async Task<RandomBenchmark> RandomBenchmarkAsync(HistoricalBarDataset outOfSample, BacktestResult strategy, BacktestSettings settings, ValidationSettings validation, CancellationToken cancellationToken)
    {
        // Same entry frequency as the strategy: signals per decision bar.
        var decisionBars = Math.Max(1, (outOfSample.Bars[^1].Time - outOfSample.Bars[0].Time) / settings.DecisionTimeframeSeconds);
        var probability = Math.Clamp((decimal)Math.Max(1, strategy.Statistics.Signals) / decisionBars, 0.001m, 0.5m);
        var runs = new (decimal Net, decimal AverageR)[validation.RandomRuns];
        await Parallel.ForAsync(0, validation.RandomRuns, cancellationToken, async (run, token) =>
        {
            var result = await engine.RunAsync(outOfSample, new RandomEntryStrategy(validation.Seed + run + 1, probability), settings, token).ConfigureAwait(false);
            runs[run] = (result.Statistics.NetProfit, result.Statistics.AverageR);
        }).ConfigureAwait(false);

        static decimal Median(IEnumerable<decimal> values)
        {
            var sorted = values.Order().ToArray();
            return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
        }

        // One-sided p-values with the +1 correction: share of random runs at least as good as the strategy.
        var netP = (decimal)(runs.Count(item => item.Net >= strategy.Statistics.NetProfit) + 1) / (validation.RandomRuns + 1);
        var rP = (decimal)(runs.Count(item => item.AverageR >= strategy.Statistics.AverageR) + 1) / (validation.RandomRuns + 1);
        return new RandomBenchmark(validation.RandomRuns, Math.Round(probability, 4), Median(runs.Select(item => item.Net)), Median(runs.Select(item => item.AverageR)), Math.Round(netP, 4), Math.Round(rP, 4));
    }
}
