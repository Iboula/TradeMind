using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.ExternalData;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using TradeMind.Market.Abstractions;
using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Cli;

/// <summary>
/// Runs a backtest on a verified MT5 bar export. Exit codes: 0 success, 1 usage error, 2 dataset rejected,
/// 6 the strategy reads future data (lookahead check failed). `validate` returns 0 for an edge, 7 for no edge, 8 when inconclusive.
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static async Task<int> Main(string[] args)
    {
        var command = args.Length > 0 && args[0] is "validate" or "confirm" or "walk-forward" or "holdout" or "robustness" or "forward" ? args[0] : null;
        var validate = command is not null;
        var options = ParseOptions(validate ? args[1..] : args);
        if (options is null || !options.TryGetValue("bars", out var barsPath) || !options.TryGetValue("spec", out var specPath))
            return Usage();
        try
        {
            var dataset = Mt5DatasetReader.ReadBars(barsPath);
            // Optional window in broker server time: --from inclusive, --to exclusive (yyyy-MM-dd).
            var from = options.TryGetValue("from", out var fromText) ? ServerDay(fromText) : long.MinValue;
            var to = options.TryGetValue("to", out var toText) ? ServerDay(toText) : long.MaxValue;
            if (from != long.MinValue || to != long.MaxValue)
            {
                dataset = dataset with { Bars = dataset.Bars.Where(bar => bar.Time >= from && bar.Time < to).ToArray() };
                if (dataset.Bars.Count < 2) throw new ArgumentException("The --from/--to window holds fewer than two bars.");
            }

            // Forward test (spec 016): only bars from the registered start, which did not exist when the variants were frozen.
            var plan = command == "forward"
                ? ForwardPlan.Read(options.GetValueOrDefault("plan") ?? throw new ArgumentException("forward needs --plan <forward-plan.json>, the pre-registered test."))
                : null;
            if (plan is not null)
            {
                if (!string.Equals(plan.Instrument, dataset.Manifest.Instrument, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"The forward plan is for {plan.Instrument}, the bars for {dataset.Manifest.Instrument}.");
                plan.Candidate(options.GetValueOrDefault("strategy", ""), options.GetValueOrDefault("variant") ?? throw new ArgumentException("forward needs --variant with a registered variant label."));
                if (options.ContainsKey("capital")) throw new ArgumentException("forward uses the plan's capital; --capital is not allowed.");
                options["capital"] = plan.Capital.ToString(CultureInfo.InvariantCulture);
                if (options.ContainsKey("spread")) throw new ArgumentException("forward uses the plan's spread; --spread is not allowed.");
                options["spread"] = plan.SpreadPoints.ToString(CultureInfo.InvariantCulture);
                dataset = dataset with { Bars = dataset.Bars.Where(bar => bar.Time >= plan.StartServerTime).ToArray() };
                if (dataset.Bars.Count < 2) throw new ArgumentException($"No bars yet from {plan.StartServerDay}: export again after the start.");
            }

            // Reserved final period (spec 011): only the holdout command may read it.
            if (options.TryGetValue("holdout-from", out var requestedHoldout) && requestedHoldout != DefaultHoldoutFrom)
                throw new ArgumentException($"The reserved period starts on {DefaultHoldoutFrom}; its boundary cannot be overridden.");
            var holdoutFrom = ServerDay(DefaultHoldoutFrom);
            var reserved = dataset.Bars.Count(bar => bar.Time >= holdoutFrom);
            if (plan is not null) reserved = 0;
            else dataset = dataset with { Bars = command == "holdout" ? dataset.Bars.Where(bar => bar.Time >= holdoutFrom).ToArray() : dataset.Bars.Where(bar => bar.Time < holdoutFrom).ToArray() };
            if (dataset.Bars.Count < 2) throw new ArgumentException(command == "holdout" ? "No bars in the reserved period." : "Every bar is in the reserved period.");
            if (command != "holdout" && reserved > 0)
                Console.WriteLine($"  Reserved period from {options.GetValueOrDefault("holdout-from", DefaultHoldoutFrom)} left out ({reserved} bars); only the holdout command reads it.");
            var contract = ContractSpecifications.Read(await File.ReadAllTextAsync(specPath).ConfigureAwait(false));
            if (!string.Equals(contract.Instrument, dataset.Manifest.Instrument, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"The bars are for {dataset.Manifest.Instrument}, the specification for {contract.Instrument}.");
                return 1;
            }

            var capital = Number(options, "capital", 300m);
            var spread = (long)Number(options, "spread", ContractSpecifications.SpreadPercentile(dataset.Bars, 0.99m));
            var commission = Number(options, "commission", 0m);
            var minutes = (int)Number(options, "timeframe", 15m);
            var seed = (int)Number(options, "seed", 1m);
            var clock = BrokerServerClock.NewYorkPlusSeven;
            var decisionSeconds = minutes * 60;
            var plainName = options.GetValueOrDefault("strategy", "donchian");
            var strategyFactory = validate
                ? null
                : options.TryGetValue("variant", out var variantLabel)
                    ? ReferenceStrategies.Variants(plainName, LoadExternalData(options, clock)).First(item => item.Label == variantLabel).Factory
                    : ReferenceStrategies.Create(plainName, seed);

            var cut = dataset.Bars[dataset.Bars.Count / 2].Time;
            var lookahead = strategyFactory is null ? [] : LookaheadCheck.FindLookahead(strategyFactory, dataset.Bars, dataset.Manifest.Point, decisionSeconds, cut);
            if (lookahead.Count > 0)
            {
                Console.Error.WriteLine($"REFUSED: the strategy changes its past decisions when future bars change ({lookahead.Count} differences). First: {lookahead[0]}");
                return 6;
            }

            var instrument = contract.ToRiskSpecification(commission, spread);
            var profile = RiskProfile.FromCapital("backtest", new Money(capital, new CurrencyCode(contract.AccountCurrency)));
            var settings = new BacktestSettings(
                instrument, capital, profile, dataset.Manifest.Point,
                new BacktestCosts(spread, commission, contract.SwapLong, contract.SwapShort),
                decisionSeconds, clock);
            if (validate)
            {
                var strategyName = options.GetValueOrDefault("strategy", "donchian");
                var variants = ReferenceStrategies.Variants(strategyName, LoadExternalData(options, clock));
                foreach (var variant in variants)
                {
                    var leak = LookaheadCheck.FindLookahead(variant.Factory, dataset.Bars, dataset.Manifest.Point, decisionSeconds, cut);
                    if (leak.Count > 0)
                    {
                        Console.Error.WriteLine($"REFUSED: variant {variant.Label} changes its past decisions when future bars change. First: {leak[0]}");
                        return 6;
                    }
                }

                var validationSettings = new ValidationSettings(
                    InSampleShare: Number(options, "split", 0.6m),
                    RandomRuns: (int)Number(options, "random-runs", 200m),
                    MinimumTrades: (int)Number(options, "min-trades", 30m));
                if (command == "robustness")
                {
                    var label = options.GetValueOrDefault("variant") ?? throw new ArgumentException("robustness needs --variant with the frozen variant label.");
                    var variant = variants.FirstOrDefault(item => item.Label == label)
                        ?? throw new ArgumentException($"Unknown variant '{label}'. Known: {string.Join(" | ", variants.Select(item => item.Label))}");
                    var doubled = settings with
                    {
                        Instrument = contract.ToRiskSpecification(commission * 2, spread * 2),
                        Costs = settings.Costs with { SpreadPoints = spread * 2, RoundTripCommissionPerLot = commission * 2 }
                    };
                    var robustness = await new RobustnessCheck(new BacktestEngine()).RunAsync(dataset, strategyName, variant, settings, doubled, CancellationToken.None).ConfigureAwait(false);
                    Console.WriteLine($"{strategyName} ({label}) on {robustness.Instrument}, {robustness.FromUtc:yyyy-MM-dd} to {robustness.ToUtc:yyyy-MM-dd} UTC, monthly restarts:");
                    foreach (var item in robustness.Cases)
                        Console.WriteLine($"  {(item.Passed ? "ok  " : "FAIL")} {item.Name,-30} {item.Statistics.Trades,5} trades {item.Statistics.AverageR,8}R {item.Statistics.NetProfit,10} {contract.AccountCurrency}");
                    Console.WriteLine($"  ROBUSTNESS: {(robustness.Passed ? "PASSED" : "FAILED")}");
                    if (options.TryGetValue("out", out var robustnessPath)) await File.WriteAllTextAsync(robustnessPath, JsonSerializer.Serialize(robustness, Json)).ConfigureAwait(false);
                    return robustness.Passed ? 0 : 7;
                }

                var validator = new StrategyValidator(new BacktestEngine());
                ValidationReport report;
                if (command == "holdout")
                {
                    var ledgerPath = options.GetValueOrDefault("ledger") ?? throw new ArgumentException("holdout needs --ledger <file.jsonl>, the record of every use of the reserved period.");
                    var label = options.GetValueOrDefault("variant") ?? throw new ArgumentException("holdout needs --variant with the frozen variant label.");
                    var variant = variants.FirstOrDefault(item => item.Label == label)
                        ?? throw new ArgumentException($"Unknown variant '{label}'. Known: {string.Join(" | ", variants.Select(item => item.Label))}");
                    var robustnessFile = options.GetValueOrDefault("robustness-report") ?? throw new ArgumentException("holdout needs --robustness-report: the variant must first pass the robustness command on the research period.");
                    var passed = JsonSerializer.Deserialize<RobustnessReport>(await File.ReadAllTextAsync(robustnessFile).ConfigureAwait(false), Json);
                    if (passed is null || !passed.Passed || passed.Strategy != strategyName || passed.Variant != label || passed.Instrument != dataset.Manifest.Instrument)
                        throw new InvalidOperationException("The robustness report is missing, failed, or is for another strategy, variant or instrument.");
                    var (trial, significance) = HoldoutLedger.Next(HoldoutLedger.Read(ledgerPath), dataset.Manifest.Instrument, strategyName, label);
                    validationSettings = validationSettings with { Significance = significance, Trials = trial, RandomRuns = HoldoutLedger.RandomRunsFor(significance) };
                    report = await validator.ConfirmAsync(dataset, strategyName, variant, settings, validationSettings, CancellationToken.None, monthlyRestart: true).ConfigureAwait(false);
                    HoldoutLedger.Append(ledgerPath, new HoldoutEntry(
                        DateTimeOffset.UtcNow, dataset.Manifest.Instrument, strategyName, label, clock.ToUtc(dataset.Bars[0].Time), trial, significance,
                        report.Verdict, report.OutOfSample.Trades, report.OutOfSample.AverageR, report.OutOfSample.NetProfit, report.Benchmark.PValueAverageR));
                    Console.WriteLine($"  Global reserved-period trial {trial} on {dataset.Manifest.Instrument}: threshold p < {significance}; recorded in {ledgerPath}.");
                }
                else if (command == "forward")
                {
                    var label = options["variant"];
                    var variant = variants.FirstOrDefault(item => item.Label == label)
                        ?? throw new ArgumentException($"Unknown variant '{label}'. Known: {string.Join(" | ", variants.Select(item => item.Label))}");
                    validationSettings = validationSettings with { Significance = plan!.Significance, RandomRuns = HoldoutLedger.RandomRunsFor(plan.Significance) };
                    report = await validator.ConfirmAsync(dataset, strategyName, variant, settings, validationSettings, CancellationToken.None, monthlyRestart: true).ConfigureAwait(false);
                    PrintValidation(report, contract.AccountCurrency);
                    if (options.TryGetValue("out", out var forwardPath)) await File.WriteAllTextAsync(forwardPath, JsonSerializer.Serialize(report, Json)).ConfigureAwait(false);
                    var due = plan.IsDecisionDue(report.OutOfSample.Trades, dataset.Bars[^1].Time);
                    Console.WriteLine(due
                        ? $"  FORWARD DECISION DUE: the verdict above is the result of the pre-registered test (p < {plan.Significance})."
                        : $"  FORWARD IN PROGRESS: {report.OutOfSample.Trades} of {plan.MinimumTrades} trades, decision on {plan.DecisionServerDay} at the latest. The verdict above is not a result yet.");
                    return due ? report.Verdict switch { ValidationVerdict.Edge => 0, ValidationVerdict.NoEdge => 7, _ => 8 } : 9;
                }
                else if (command == "walk-forward")
                {
                    report = await validator.WalkForwardAsync(dataset, strategyName, variants, settings, validationSettings,
                        (int)Number(options, "train", 6m), (int)Number(options, "test", 2m), CancellationToken.None).ConfigureAwait(false);
                }
                else if (command == "confirm")
                {
                    var label = options.GetValueOrDefault("variant") ?? throw new ArgumentException("confirm needs --variant with the frozen variant label.");
                    var variant = variants.FirstOrDefault(item => item.Label == label)
                        ?? throw new ArgumentException($"Unknown variant '{label}'. Known: {string.Join(" | ", variants.Select(item => item.Label))}");
                    report = await validator.ConfirmAsync(dataset, strategyName, variant, settings, validationSettings, CancellationToken.None, options.GetValueOrDefault("restart") == "monthly").ConfigureAwait(false);
                }
                else
                {
                    report = await validator.ValidateAsync(dataset, strategyName, variants, settings, validationSettings, CancellationToken.None, options.GetValueOrDefault("restart") == "monthly").ConfigureAwait(false);
                }
                PrintValidation(report, contract.AccountCurrency);
                if (options.TryGetValue("out", out var reportPath))
                {
                    await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, Json)).ConfigureAwait(false);
                    Console.WriteLine($"  Report: {reportPath}");
                }

                return report.Verdict switch { ValidationVerdict.Edge => 0, ValidationVerdict.NoEdge => 7, _ => 8 };
            }

            var result = await new BacktestEngine().RunAsync(dataset, strategyFactory!(dataset.Bars), settings, CancellationToken.None).ConfigureAwait(false);

            var s = result.Statistics;
            Console.WriteLine($"{result.Strategy} on {result.Instrument}, {result.DecisionTimeframe} decisions, {result.FromUtc:yyyy-MM-dd} to {result.ToUtc:yyyy-MM-dd} UTC");
            Console.WriteLine($"  Lookahead check: clean (cut at the middle of the data).");
            Console.WriteLine($"  Capital {s.StartingCapital} {result.Currency} -> {s.FinalEquity} ({s.ReturnPercent:+0.##;-0.##;0}%), max drawdown {s.MaximumDrawdown} ({s.MaximumDrawdownPercent}%).");
            Console.WriteLine($"  Trades {s.Trades}: win rate {s.WinRate}%, profit factor {(s.ProfitFactor is { } pf ? pf.ToString(CultureInfo.InvariantCulture) : "n/a")}, expectancy {s.ExpectancyPerTrade} per trade ({s.AverageR}R), worst losing streak {s.MaximumConsecutiveLosses}.");
            Console.WriteLine($"  Costs: spread {s.TotalSpreadCost}, commission {s.TotalCommission}, swap {s.TotalSwap}.");
            Console.WriteLine($"  Signals {s.Signals}: {s.RejectedSignals} refused by the risk engine, {s.SignalsSkippedAfterGap} skipped after a data gap.");
            foreach (var group in result.Rejections.GroupBy(item => item.Code).OrderByDescending(group => group.Count()).Take(5))
                Console.WriteLine($"    {group.Count(),6} x {group.Key}");
            foreach (var group in result.Rejections.GroupBy(item => item.Code).OrderByDescending(group => group.Count()))
                Console.WriteLine($"    {group.Key}: {group.Count()} ({group.First().Message})");
            if (options.TryGetValue("out", out var output))
            {
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(result, Json)).ConfigureAwait(false);
                Console.WriteLine($"  Report: {output}");
            }

            return 0;
        }
        catch (MarketDatasetException exception)
        {
            Console.Error.WriteLine($"REJECTED [{exception.Code}] {exception.Message}");
            return 2;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or FormatException)
        {
            Console.Error.WriteLine($"ERROR {exception.Message}");
            return 1;
        }
    }

    private static void PrintValidation(ValidationReport report, string currency)
    {
        Console.WriteLine($"{report.Strategy} on {report.Instrument}: tuned {report.InSampleFromUtc:yyyy-MM-dd} to {report.OutOfSampleFromUtc:yyyy-MM-dd}, validated {report.OutOfSampleFromUtc:yyyy-MM-dd} to {report.ToUtc:yyyy-MM-dd} UTC");
        Console.WriteLine("  In sample (all variants):");
        foreach (var variant in report.Variants.OrderByDescending(item => item.InSample.AverageR))
        {
            var s = variant.InSample;
            Console.WriteLine($"    {(variant.Label == report.SelectedVariant ? "*" : " ")} {variant.Label,-36} trades {s.Trades,4}  avg {s.AverageR,7}R  net {s.NetProfit,8} {currency}");
        }

        var o = report.OutOfSample;
        var ci = report.OutOfSampleExpectancyR;
        var b = report.Benchmark;
        Console.WriteLine($"  Out of sample ({report.SelectedVariant}): {o.Trades} trades, net {o.NetProfit} {currency}, win rate {o.WinRate}%, max drawdown {o.MaximumDrawdownPercent}%.");
        Console.WriteLine($"  Expectancy {ci.Mean:0.####}R, 95% interval [{ci.Lower95:0.####}R; {ci.Upper95:0.####}R].");
        if (report.TemporalBootstrap is { } temporal)
            Console.WriteLine($"  Temporal bootstrap: {temporal.ActiveBlocks} active {temporal.BlockDays}-day blocks.");
        if (report.MatchedDirection is { } matched)
        {
            Console.WriteLine($"  Matched direction (conditional diagnostic): {matched.Opportunities} opportunities, {matched.RunsWithTrades}/{matched.Runs} runs with trades, median trades {matched.MedianTrades}, median net {matched.MedianNetProfit} {currency}, median mean R {matched.MedianAverageR:0.####}, fraction as good or better {matched.FractionAsGoodOrBetterR:P1} (not a p-value).");
            Console.WriteLine($"  Inverted direction: {matched.InvertedTrades} trades, net {matched.InvertedNetProfit} {currency}, mean R {matched.InvertedAverageR:0.####}.");
        }
        Console.WriteLine($"  Random entries ({b.Runs} runs, same frequency): median {b.MedianAverageR}R and {b.MedianNetProfit} {currency}; as good or better in {b.PValueAverageR:P1} of runs.");
        foreach (var fold in report.Folds ?? [])
            Console.WriteLine($"    test {fold.TestPeriod}: {fold.SelectedVariant,-36} train {fold.TrainAverageR,7}R  test {fold.TestTrades,4} trades {fold.TestAverageR,7}R {fold.TestNetProfit,8} {currency}");
        Console.WriteLine($"  VERDICT: {report.Verdict.ToString().ToUpperInvariant()}");
        foreach (var reason in report.Reasons) Console.WriteLine($"    - {reason}");
    }

    /// <summary>
    /// External data (spec 012): --binance &lt;dir&gt; with fundingRate zips in fr/ and metrics zips in m/
    /// (from data.binance.vision, not committed), and --events &lt;macro calendar csv&gt;.
    /// </summary>
    private static ExternalMarketData LoadExternalData(Dictionary<string, string> options, BrokerServerClock clock)
    {
        TimedSeries? funding = null, openInterest = null, ratio = null;
        if (options.TryGetValue("binance", out var directory))
        {
            funding = new TimedSeries(ZipLines(Path.Combine(directory, "fr")).SelectMany(lines => ExternalDataReaders.FundingRates(lines, clock)).ToArray());
            var metrics = ZipLines(Path.Combine(directory, "m")).SelectMany(lines => ExternalDataReaders.Metrics(lines, clock)).ToArray();
            openInterest = new TimedSeries(metrics.Select(item => item.OpenInterest));
            ratio = new TimedSeries(metrics.Select(item => item.RetailRatio));
            Console.WriteLine($"  External data: {funding.Count} funding settlements, {openInterest.Count} open-interest snapshots.");
        }

        IReadOnlyList<MacroEvent>? events = options.TryGetValue("events", out var eventsPath)
            ? ExternalDataReaders.MacroEvents(File.ReadLines(eventsPath), clock)
            : null;
        var kronos = options.TryGetValue("kronos", out var kronosPath)
            ? new TimedSeries(ExternalDataReaders.KronosForecasts(File.ReadLines(kronosPath), clock))
            : null;
        IReadOnlyList<HistoricalBar>? reference = null;
        if (options.TryGetValue("reference", out var referencePath))
        {
            var referenceSet = Mt5DatasetReader.ReadBars(referencePath);
            reference = referenceSet.Bars;
            Console.WriteLine($"  Reference market: {referenceSet.Manifest.Instrument}, {reference.Count} bars.");
        }

        return new ExternalMarketData(funding, openInterest, ratio, events, kronos, reference);
    }

    private static IEnumerable<string[]> ZipLines(string directory)
    {
        if (!Directory.Exists(directory)) yield break;
        foreach (var path in Directory.EnumerateFiles(directory, "*.zip").Order(StringComparer.Ordinal))
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                yield return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }
    }

    /// <summary>Start of the reserved final period, in server time (spec 011, research protocol proposed on 2026-12-29).</summary>
    private const string DefaultHoldoutFrom = "2026-09-01";

    private static long ServerDay(string text) =>
        new DateTimeOffset(DateTime.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture), TimeSpan.Zero).ToUnixTimeSeconds();

    private static decimal Number(Dictionary<string, string> options, string name, decimal fallback) =>
        options.TryGetValue(name, out var text) ? decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture) : fallback;

    private static Dictionary<string, string>? ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length) return null;
            options[args[index][2..]] = args[index + 1];
        }

        return options;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            Usage:
              trademind-backtest [validate|confirm|walk-forward|holdout] --bars <bars.manifest.json> --spec <SYMBOL_spec.json>
                                 [--strategy donchian|opening-range|ema-pullback|random] [--seed 1] [--timeframe 15]
                                 [--capital 300] [--spread <points>] [--commission 0] [--out result.json]
            validate: tunes the strategy's parameter grid on the first 60% (--split), runs the best variant once on the
            rest, and compares it with random entries (--random-runs 200) and a bootstrap interval (--min-trades 30).
            confirm: runs one frozen variant (--variant "<label>") on the whole window, same criteria, no tuning;
            --restart monthly (validate or confirm) starts each calendar month again from the same capital and pools the trades.
            walk-forward: tunes on --train 6 months, tests the next --test 2, rolls forward; months restart from the capital.
            robustness: one frozen --variant with costs doubled, entry one bar later and settings at 50%/150%; all must stay profitable.
            holdout: one frozen --variant on the reserved period (from --holdout-from, default 2026-09-01), recorded in
            --ledger after a passed --robustness-report; global trial n must reach p < 0.05/(n*(n+1)). The fixed reserved boundary cannot be overridden. Other research commands exclude it.
            forward: one --variant registered in --plan <forward-plan.json>, on bars from the plan's start only (spec 016);
            the verdict counts once the plan's trade count or decision date is reached (exit 9 while in progress). No order is sent.
            --from/--to yyyy-MM-dd (server time, --to exclusive) restrict the data.
            Defaults: 300 in the account currency, 1% risk per trade (risk engine profile), decisions on 15-minute
            bars, spread = 99th percentile of the bar spreads unless given (use the tick spread when known).
            """);
        return 1;
    }
}
