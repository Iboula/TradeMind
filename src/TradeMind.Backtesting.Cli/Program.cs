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
        if (args.Length > 0 && args[0] is "experiment-init" or "experiment-register" or "experiment-status" or "experiment-checkpoint" or "experiment-verify-anchor")
            return ExperimentCommands.Run(args);
        var command = args.Length > 0 && args[0] is "validate" or "confirm" or "walk-forward" or "holdout" or "robustness" or "forward" ? args[0] : null;
        var validate = command is not null;
        var diagnostic = args.Length > 0 && args[0] == "diagnose";
        var signalAudit = args.Length > 0 && args[0] == "signal-audit";
        var options = ParseOptions(validate || diagnostic || signalAudit ? args[1..] : args);
        if (options is null || !options.TryGetValue("bars", out var barsPath) || !options.TryGetValue("spec", out var specPath))
            return Usage();
        try
        {
            if (diagnostic || signalAudit) ValidateDiagnosticOptions(options);
            if (signalAudit && Number(options, "capital", 0) != 100)
                throw new ArgumentException("signal-audit uses the original 100 EUR baseline options for identity only; no position sizing.");
            // Until experiment registration and atomic trial reservations exist, do not open protected data.
            if (command is "holdout" or "forward")
                throw new ArgumentException("Protected evaluation is temporarily locked until the registered evaluation runner is implemented.");
            if ((command is "confirm" or "robustness") &&
                (options.ContainsKey("kronos") || string.Equals(options.GetValueOrDefault("strategy"), "kronos", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Kronos is diagnostic only until forecast availability and training provenance are verified.");
            var familySize = Number(options, "research-family-size", 1m);
            var randomRuns = Number(options, "random-runs", 200m);
            if (options.ContainsKey("research-family-size") && command != "validate")
                throw new ArgumentException("--research-family-size is for exploratory validate only.");
            if (familySize < 1 || familySize > int.MaxValue || familySize != decimal.Truncate(familySize))
                throw new ArgumentException("Research family size must be a positive integer.");
            if (randomRuns < 1 || randomRuns >= int.MaxValue || randomRuns != decimal.Truncate(randomRuns))
                throw new ArgumentException("Random runs must be a positive integer below Int32.MaxValue.");
            var researchAlpha = 0.05m / familySize;
            if (familySize > 1 && 1m / (randomRuns + 1m) >= researchAlpha)
                throw new ArgumentException("Too few random runs for the declared family threshold (minimum attainable p-value must be strictly below alpha).");
            if (options.TryGetValue("holdout-from", out var requestedHoldout) && requestedHoldout != ResearchDataBoundary.ReservedFromDay)
                throw new ArgumentException($"The reserved period starts on {ResearchDataBoundary.ReservedFromDay}; its boundary cannot be overridden.");
            ResearchEvidenceBundle? evidence = null;
            string? evidenceCommit = null;
            if (options.TryGetValue("evidence-dir", out var evidencePath))
            {
                if (command != "robustness") throw new ArgumentException("--evidence-dir is supported only by robustness.");
                evidence = new ResearchEvidenceBundle(evidencePath);
                evidenceCommit = evidence.CaptureBuild();
            }
            var dataset = ResearchDataBoundary.ReadBars(barsPath, evidence?.Bars("research"));
            // Optional window in broker server time: --from inclusive, --to exclusive (yyyy-MM-dd).
            var from = options.TryGetValue("from", out var fromText) ? ServerDay(fromText) : long.MinValue;
            var to = options.TryGetValue("to", out var toText) ? ServerDay(toText) : long.MaxValue;
            if (from != long.MinValue || to != long.MaxValue)
            {
                dataset = dataset with { Bars = dataset.Bars.Where(bar => bar.Time >= from && bar.Time < to).ToArray() };
                if (dataset.Bars.Count < 2) throw new ArgumentException("The --from/--to window holds fewer than two bars.");
            }

            if (dataset.Bars.Count < 2) throw new ArgumentException("Fewer than two research bars.");
            var contractText = evidence is null
                ? await File.ReadAllTextAsync(specPath).ConfigureAwait(false)
                : ResearchEvidenceBundle.Decode(evidence.Read("contract", specPath));
            var contract = ContractSpecifications.Read(contractText);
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
            if (options.ContainsKey("kronos") && (dataset.Manifest.Instrument != "BTCUSD" || dataset.Manifest.BrokerSymbol != "BTCUSD" || minutes != 15))
                throw new ArgumentException("Kronos replay requires VT Markets BTCUSD and M15 decisions.");
            var strategyFactory = validate
                ? null
                : options.TryGetValue("variant", out var variantLabel)
                    ? ReferenceStrategies.Variants(plainName, LoadExternalData(options, clock, evidence, dataset.Manifest.Sha256)).First(item => item.Label == variantLabel).Factory
                    : ReferenceStrategies.Create(plainName, seed);

            var lookahead = strategyFactory is null ? [] : LookaheadCheck.FindLookaheadAcrossCuts(strategyFactory, dataset.Bars, dataset.Manifest.Point, decisionSeconds, HistoricalTimeframes.Seconds[dataset.Manifest.Timeframe!]);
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
            if (signalAudit)
            {
                var report = SignalDirectionAudit.Run(dataset, plainName, options["variant"], strategyFactory!, settings);
                await using var signalStream = new FileStream(options["out"], FileMode.CreateNew, FileAccess.Write);
                await JsonSerializer.SerializeAsync(signalStream, report, Json).ConfigureAwait(false);
                Console.WriteLine($"Signal audit only: {report.Instrument} {report.Strategy}, {report.Signals} signals; no trades, sizing or edge verdict.");
                return 0;
            }
            if (diagnostic)
            {
                var report = await CapitalDiagnostic.RunAsync(dataset, plainName, options["variant"], strategyFactory!, settings, CancellationToken.None).ConfigureAwait(false);
                await using var diagnosticStream = new FileStream(options["out"], FileMode.CreateNew, FileAccess.Write);
                await JsonSerializer.SerializeAsync(diagnosticStream, report, Json).ConfigureAwait(false);
                Console.WriteLine($"Diagnostic only: {report.Instrument} {report.Strategy}, capital {capital}, {report.OutOfSample.Trades} trades, {report.OutOfSample.RejectedSignals} refused. No edge verdict.");
                return 0;
            }
            if (validate)
            {
                var strategyName = options.GetValueOrDefault("strategy", "donchian");
                var variants = ReferenceStrategies.Variants(strategyName, LoadExternalData(options, clock, evidence, dataset.Manifest.Sha256));
                foreach (var variant in variants)
                {
                    var leak = LookaheadCheck.FindLookaheadAcrossCuts(variant.Factory, dataset.Bars, dataset.Manifest.Point, decisionSeconds);
                    if (leak.Count > 0)
                    {
                        Console.Error.WriteLine($"REFUSED: variant {variant.Label} changes its past decisions when future bars change. First: {leak[0]}");
                        return 6;
                    }
                }

                var validationSettings = new ValidationSettings(
                    InSampleShare: Number(options, "split", 0.6m),
                    RandomRuns: (int)randomRuns,
                    Significance: researchAlpha,
                    MinimumTrades: (int)Number(options, "min-trades", 30m));
                if (command == "robustness")
                {
                    if (options.ContainsKey("restart")) throw new ArgumentException("Robustness always uses continuous capital; --restart is not allowed.");
                    var label = options.GetValueOrDefault("variant") ?? throw new ArgumentException("robustness needs --variant with the frozen variant label.");
                    var variant = variants.FirstOrDefault(item => item.Label == label)
                        ?? throw new ArgumentException($"Unknown variant '{label}'. Known: {string.Join(" | ", variants.Select(item => item.Label))}");
                    var doubled = settings with
                    {
                        Instrument = contract.ToRiskSpecification(commission * 2, spread * 2),
                        Costs = settings.Costs with { SpreadPoints = spread * 2, RoundTripCommissionPerLot = commission * 2 }
                    };
                    var robustness = await new RobustnessCheck(new BacktestEngine()).RunAsync(dataset, strategyName, variant, settings, doubled, CancellationToken.None).ConfigureAwait(false);
                    Console.WriteLine($"{strategyName} ({label}) on {robustness.Instrument}, {robustness.FromUtc:yyyy-MM-dd} to {robustness.ToUtc:yyyy-MM-dd} UTC, continuous capital:");
                    foreach (var item in robustness.Cases)
                        Console.WriteLine($"  {(item.Passed ? "ok  " : "FAIL")} {item.Name,-30} {item.Statistics.Trades,5} trades {item.Statistics.AverageR,8}R {item.Statistics.NetProfit,10} {contract.AccountCurrency}, mark-to-market drawdown {item.Statistics.MarkToMarketDrawdownPercent}%");
                    Console.WriteLine($"  ROBUSTNESS: {(robustness.Passed ? "PASSED" : "FAILED")}");
                    var reportJson = JsonSerializer.Serialize(robustness, Json);
                    if (evidence is not null)
                    {
                        var execution = new ResearchExecutionEvidence(dataset.Manifest.Instrument, strategyName, label, evidenceCommit!,
                            capital, spread, commission, decisionSeconds, seed, validationSettings.MinimumTrades,
                            dataset.Bars[0].Time, dataset.Bars[^1].Time, clock.Name, MonthlyRestart: false);
                        var candidate = evidence.Finish(execution, System.Text.Encoding.UTF8.GetBytes(reportJson));
                        Console.WriteLine($"  Evidence captured: {ExperimentIdentity.CandidateId(candidate)} (registration verifies all stress cases and hashes).");
                    }
                    if (options.TryGetValue("out", out var robustnessPath)) await File.WriteAllTextAsync(robustnessPath, reportJson).ConfigureAwait(false);
                    return robustness.Passed ? 0 : 7;
                }

                var validator = new StrategyValidator(new BacktestEngine());
                ValidationReport report;
                if (command == "walk-forward")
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
            Console.WriteLine($"  Lookahead diagnostic: no differences at the tested cuts (prefix and suffix).");
            Console.WriteLine($"  Capital {s.StartingCapital} {result.Currency} -> {s.FinalEquity} ({s.ReturnPercent:+0.##;-0.##;0}%), max drawdown {s.MaximumDrawdown} ({s.MaximumDrawdownPercent}%).");
            Console.WriteLine($"  Mark-to-market drawdown at observed bar closes: {s.MarkToMarketDrawdown} ({s.MarkToMarketDrawdownPercent}%).");
            Console.WriteLine($"  Trades {s.Trades}: win rate {s.WinRate}%, profit factor {(s.ProfitFactor is { } pf ? pf.ToString(CultureInfo.InvariantCulture) : "n/a")}, expectancy {s.ExpectancyPerTrade} per trade ({s.AverageR}R), worst losing streak {s.MaximumConsecutiveLosses}.");
            Console.WriteLine($"  Costs: spread {s.TotalSpreadCost}, commission {s.TotalCommission}, swap {s.TotalSwap}.");
            Console.WriteLine($"  Signals {s.Signals}: {s.RejectedSignals} refused by the risk engine, {s.SignalsSkippedAfterGap} skipped after a data gap; {s.IncompleteDecisionBars} incomplete decision buckets discarded.");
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
        catch (Exception exception) when (exception is ArgumentException or IOException or FormatException or InvalidOperationException or InvalidDataException or JsonException or KeyNotFoundException or OverflowException)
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
        Console.WriteLine($"  Capital mode: {report.CapitalMode}.");
        if (report.CapitalMode != CapitalReplayMode.Continuous)
            Console.WriteLine("  Diagnostic only: pooled independent accounts; net is a sum, drawdown is the worst individual window, not one portfolio.");
        Console.WriteLine($"  Out of sample ({report.SelectedVariant}): {o.Trades} trades, net {o.NetProfit} {currency}, win rate {o.WinRate}%, realized drawdown {o.MaximumDrawdownPercent}%, mark-to-market {o.MarkToMarketDrawdownPercent}%.");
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
    private static ExternalMarketData LoadExternalData(Dictionary<string, string> options, BrokerServerClock clock, ResearchEvidenceBundle? evidence, string researchPayloadHash)
    {
        TimedSeries? funding = null, openInterest = null, ratio = null;
        if (options.TryGetValue("binance", out var directory))
        {
            var fundingValues = ZipLines(Path.Combine(directory, "fr"), "binance-fr", evidence).SelectMany(lines => ExternalDataReaders.FundingRates(lines, clock)).ToArray();
            ResearchDataBoundary.ValidateExternalTimes(fundingValues.Select(item => item.AvailableAt));
            funding = new TimedSeries(fundingValues);
            var metrics = ZipLines(Path.Combine(directory, "m"), "binance-m", evidence).SelectMany(lines => ExternalDataReaders.Metrics(lines, clock)).ToArray();
            ResearchDataBoundary.ValidateExternalTimes(metrics.Select(item => item.OpenInterest.AvailableAt));
            openInterest = new TimedSeries(metrics.Select(item => item.OpenInterest));
            ratio = new TimedSeries(metrics.Select(item => item.RetailRatio));
            Console.WriteLine($"  External data: {funding.Count} funding settlements, {openInterest.Count} open-interest snapshots.");
        }

        IReadOnlyList<MacroEvent>? events = options.TryGetValue("events", out var eventsPath)
            ? ExternalDataReaders.MacroEvents(EvidenceLines(eventsPath, "external-events", evidence), clock)
            : null;
        if (events is not null) ResearchDataBoundary.ValidateExternalTimes(events.Select(item => item.ServerTime));
        KronosForecastSeries? kronos = null;
        if (options.TryGetValue("kronos", out var kronosPath))
        {
            var bytes = File.ReadAllBytes(kronosPath);
            using var provenance = JsonDocument.Parse(File.ReadAllText(kronosPath + ".provenance.json"));
            var root = provenance.RootElement;
            if (!root.TryGetProperty("schema_version", out var version) || version.GetInt32() != 2 ||
                !root.GetProperty("diagnostic_only").GetBoolean() || root.GetProperty("availability_verified").GetBoolean() ||
                root.GetProperty("instrument").GetString() != "BTCUSD" || root.GetProperty("broker_symbol").GetString() != "BTCUSD" ||
                !string.Equals(root.GetProperty("payload_sha256").GetString(), researchPayloadHash, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(root.GetProperty("forecast_sha256").GetString(), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), StringComparison.Ordinal))
                throw new ArgumentException("Kronos v2 diagnostic provenance or research payload hash mismatch.");
            var rows = System.Text.Encoding.UTF8.GetString(bytes).Split('\n');
            var forecasts = ExternalDataReaders.KronosForecasts(rows.Where(line => line.Length > 0).Select(line => line.TrimEnd('\r')), clock).ToArray();
            var delay = root.GetProperty("replay_delay_minutes").GetInt32();
            if (forecasts.Length != root.GetProperty("forecast_count").GetInt32() ||
                forecasts.Any(item => item.AvailableAt - item.Origin != delay * 60L))
                throw new ArgumentException("Kronos v2 provenance count or replay delay mismatch.");
            ResearchDataBoundary.ValidateExternalTimes(forecasts.SelectMany(item => new[] { item.Origin, item.AvailableAt, item.ExpiresAt }));
            kronos = new KronosForecastSeries(forecasts);
        }
        IReadOnlyList<HistoricalBar>? reference = null;
        if (options.TryGetValue("reference", out var referencePath))
        {
            var referenceSet = ResearchDataBoundary.ReadBars(referencePath, evidence?.Bars("reference"));
            reference = referenceSet.Bars;
            Console.WriteLine($"  Reference market: {referenceSet.Manifest.Instrument}, {reference.Count} bars.");
        }

        return new ExternalMarketData(funding, openInterest, ratio, events, kronos, reference);
    }

    private static IEnumerable<string> EvidenceLines(string path, string role, ResearchEvidenceBundle? evidence)
    {
        if (evidence is null)
        {
            foreach (var line in File.ReadLines(path)) yield return line;
            yield break;
        }
        using var reader = new StringReader(ResearchEvidenceBundle.Decode(evidence.Read(role, path)));
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static IEnumerable<string[]> ZipLines(string directory, string role, ResearchEvidenceBundle? evidence)
    {
        if (!Directory.Exists(directory)) yield break;
        var index = 0;
        foreach (var path in Directory.EnumerateFiles(directory, "*.zip").Order(StringComparer.Ordinal))
        {
            using Stream input = evidence is null ? File.OpenRead(path) : new MemoryStream(evidence.Read($"{role}-{++index:D6}", path));
            using var archive = new System.IO.Compression.ZipArchive(input, System.IO.Compression.ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                yield return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }
    }

    private static void ValidateDiagnosticOptions(Dictionary<string, string> options)
    {
        string[] required = ["bars", "spec", "strategy", "variant", "capital", "spread", "commission", "timeframe", "out"];
        string[] families = ["donchian", "opening-range", "ema-pullback", "squeeze-breakout", "rsi2-pullback", "time-of-day", "rsi2-calm", "ict-liquidity"];
        if (options.Count != required.Length || required.Any(key => !options.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value)))
            throw new ArgumentException("diagnose requires only the explicit baseline options; no external data, custom windows, restarts or evidence.");
        var spread = Number(options, "spread", 0);
        if (!families.Contains(options["strategy"], StringComparer.Ordinal) ||
            Number(options, "timeframe", 0) != 15 ||
            Number(options, "capital", 0) is not (100m or 300m or 1000m or 3000m) ||
            spread <= 0 || spread != decimal.Truncate(spread) ||
            Number(options, "commission", -1) < 0)
            throw new ArgumentException("diagnose requires a fixed price family, M15, an enumerated simulation capital and explicit nonnegative costs.");
    }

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
              trademind-backtest [validate|confirm|walk-forward|robustness|diagnose|signal-audit] --bars <bars.manifest.json> --spec <SYMBOL_spec.json>
                                 [--strategy donchian|opening-range|ema-pullback|random] [--seed 1] [--timeframe 15]
                                 [--capital 300] [--spread <points>] [--commission 0] [--out result.json]
            validate: tunes the strategy's parameter grid on the first 60% (--split), runs the best variant once on the
            rest, and compares it with random entries (--random-runs 200) and a bootstrap interval (--min-trades 30).
            --research-family-size N: exploratory validate only, random benchmark threshold 0.05/N (not a calibrated null).
            diagnose: replay an explicit baseline variant on the same 40% historical window once, with a fixed simulated capital
            (100/300/1000/3000), explicit M15 and costs, and --out <new JSON>. No tuning, random benchmark or edge verdict.
            signal-audit: direction-only diagnostics at fixed 15/60/240 minute horizons on the same 40% window,
            same frozen variant and explicit baseline 100 EUR options. No position sizing, orders, stops or candidate verdict.
            confirm: runs one frozen variant (--variant "<label>") on the whole window, same criteria, no tuning;
            --restart monthly (validate or confirm) pools independent refilled accounts; diagnostic only.
            walk-forward: tunes on --train 6 months, tests the next --test 2, rolls forward; monthly independent accounts, diagnostic only.
            robustness: five stress cases, each on one continuous account, without monthly restarts; all must stay profitable.
            --evidence-dir <new directory> captures research bytes, effective settings, build and report for registration.
            holdout and forward: temporarily locked until the registered evaluation runner is implemented.
            experiment-init --journal <file> --campaign <json>: create a future-only journal.
            experiment-register --journal <file> --definition <json> --evidence <directory>: verify and freeze a research candidate before the campaign starts.
            experiment-status --journal <file>: inspect protocol metadata (no market data or evaluation).
            experiment-checkpoint --journal <file> --out <new JSON>: export the exact journal checkpoint.
            experiment-verify-anchor: verify a detached signature and independently pinned journal/key/checkpoint (spec 024).
            Research requires separate exports ending on or before 2026-09-01 (exclusive), including reference inputs.
            --from/--to yyyy-MM-dd (server time, --to exclusive) restrict the data.
            Defaults: 300 in the account currency, 1% risk per trade (risk engine profile), decisions on 15-minute
            bars, spread = 99th percentile of the bar spreads unless given (use the tick spread when known).
            """);
        return 1;
    }
}
