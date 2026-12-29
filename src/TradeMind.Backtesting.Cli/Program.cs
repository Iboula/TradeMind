using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.Backtesting.Application;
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
        var validate = args.Length > 0 && args[0] == "validate";
        var options = ParseOptions(validate ? args[1..] : args);
        if (options is null || !options.TryGetValue("bars", out var barsPath) || !options.TryGetValue("spec", out var specPath))
            return Usage();
        try
        {
            var dataset = Mt5DatasetReader.ReadBars(barsPath);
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
            var strategyFactory = ReferenceStrategies.Create(options.GetValueOrDefault("strategy", "donchian"), seed);
            var clock = BrokerServerClock.NewYorkPlusSeven;
            var decisionSeconds = minutes * 60;

            var cut = dataset.Bars[dataset.Bars.Count / 2].Time;
            var lookahead = LookaheadCheck.FindLookahead(strategyFactory, dataset.Bars, dataset.Manifest.Point, decisionSeconds, cut);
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
                var variants = ReferenceStrategies.Variants(strategyName);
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
                var report = await new StrategyValidator(new BacktestEngine())
                    .ValidateAsync(dataset, strategyName, variants, settings, validationSettings, CancellationToken.None).ConfigureAwait(false);
                PrintValidation(report, contract.AccountCurrency);
                if (options.TryGetValue("out", out var reportPath))
                {
                    await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, Json)).ConfigureAwait(false);
                    Console.WriteLine($"  Report: {reportPath}");
                }

                return report.Verdict switch { ValidationVerdict.Edge => 0, ValidationVerdict.NoEdge => 7, _ => 8 };
            }

            var result = await new BacktestEngine().RunAsync(dataset, strategyFactory(dataset.Bars), settings, CancellationToken.None).ConfigureAwait(false);

            var s = result.Statistics;
            Console.WriteLine($"{result.Strategy} on {result.Instrument}, {result.DecisionTimeframe} decisions, {result.FromUtc:yyyy-MM-dd} to {result.ToUtc:yyyy-MM-dd} UTC");
            Console.WriteLine($"  Lookahead check: clean (cut at the middle of the data).");
            Console.WriteLine($"  Capital {s.StartingCapital} {result.Currency} -> {s.FinalEquity} ({s.ReturnPercent:+0.##;-0.##;0}%), max drawdown {s.MaximumDrawdown} ({s.MaximumDrawdownPercent}%).");
            Console.WriteLine($"  Trades {s.Trades}: win rate {s.WinRate}%, profit factor {(s.ProfitFactor is { } pf ? pf.ToString(CultureInfo.InvariantCulture) : "n/a")}, expectancy {s.ExpectancyPerTrade} per trade ({s.AverageR}R), worst losing streak {s.MaximumConsecutiveLosses}.");
            Console.WriteLine($"  Costs: spread {s.TotalSpreadCost}, commission {s.TotalCommission}, swap {s.TotalSwap}.");
            Console.WriteLine($"  Signals {s.Signals}: {s.RejectedSignals} refused by the risk engine, {s.SignalsSkippedAfterGap} skipped after a data gap.");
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
        Console.WriteLine($"  Expectancy {ci.Mean}R, 95% interval [{ci.Lower95}R; {ci.Upper95}R].");
        Console.WriteLine($"  Random entries ({b.Runs} runs, same frequency): median {b.MedianAverageR}R and {b.MedianNetProfit} {currency}; as good or better in {b.PValueAverageR:P1} of runs.");
        Console.WriteLine($"  VERDICT: {report.Verdict.ToString().ToUpperInvariant()}");
        foreach (var reason in report.Reasons) Console.WriteLine($"    - {reason}");
    }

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
              trademind-backtest [validate] --bars <bars.manifest.json> --spec <SYMBOL_spec.json>
                                 [--strategy donchian|opening-range|ema-pullback|random] [--seed 1] [--timeframe 15]
                                 [--capital 300] [--spread <points>] [--commission 0] [--out result.json]
            validate: tunes the strategy's parameter grid on the first 60% (--split), runs the best variant once on the
            rest, and compares it with random entries (--random-runs 200) and a bootstrap interval (--min-trades 30).
            Defaults: 300 in the account currency, 1% risk per trade (risk engine profile), decisions on 15-minute
            bars, spread = 99th percentile of the bar spreads unless given (use the tick spread when known).
            """);
        return 1;
    }
}
