using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;
using TradeMind.MarketHistory.Infrastructure;

namespace TradeMind.MarketHistory.Cli;

/// <summary>
/// Loads verified MT5 exports into PostgreSQL. The connection string is read from the
/// TRADEMIND_MARKET_HISTORY_CONNECTION environment variable only, never from a file or an argument.
/// Exit codes: 0 success, 1 usage or configuration error, 2 dataset rejected, 3 conflict with stored bars,
/// 4 quality report needs review, 5 quality report failed.
/// </summary>
public static class Program
{
    public const string ConnectionVariable = "TRADEMIND_MARKET_HISTORY_CONNECTION";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0) return Usage();
        try
        {
            switch (args[0])
            {
                case "check" when args.Length >= 2:
                    foreach (var path in args.Skip(1))
                    {
                        var dataset = Mt5DatasetReader.ReadBars(path);
                        Console.WriteLine($"OK {Path.GetFileName(path)}: {dataset.Manifest.Instrument} {dataset.Manifest.Timeframe}, {dataset.Bars.Count} bars.");
                    }
                    return 0;
                case "spec" when args.Length is 2 or 3 or 4:
                    return Spec(args[1], args.Length >= 3 ? args[2] : null, args.Length == 4 ? args[3] : null);
                case "quality" when args.Length >= 2:
                    return Quality(args.Skip(1).ToArray());
                case "migrate" when args.Length == 1:
                    await using (var context = CreateContext())
                    {
                        if (context is null) return 1;
                        await context.Database.MigrateAsync().ConfigureAwait(false);
                    }

                    Console.WriteLine("Market history schema is up to date.");
                    return 0;
                case "import" when args.Length >= 2:
                    return await ImportAsync(args.Skip(1).ToArray()).ConfigureAwait(false);
                default:
                    return Usage();
            }
        }
        catch (MarketDatasetException exception)
        {
            Console.Error.WriteLine($"REJECTED [{exception.Code}] {exception.Message}");
            return 2;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"ERROR {exception.Message}");
            return 1;
        }
    }

    private static async Task<int> ImportAsync(string[] manifests)
    {
        await using var context = CreateContext();
        if (context is null) return 1;
        var importer = new MarketHistoryImporter(new PostgreSqlMarketHistoryStore(context), TimeProvider.System);
        var exitCode = 0;
        foreach (var manifest in manifests)
        {
            var result = await importer.ImportBarsAsync(manifest, CancellationToken.None).ConfigureAwait(false);
            Console.WriteLine($"{result.Status} {Path.GetFileName(manifest)}: {result.BarsInserted} inserted, {result.BarsAlreadyPresent} already present, {result.ConflictingBars} conflicting.");
            if (result.Status == MarketDatasetImportStatus.Conflict) exitCode = 3;
        }

        return exitCode;
    }

    private static int Spec(string path, string? commission, string? spread)
    {
        var specification = ContractSpecifications.Read(File.ReadAllText(path));
        Console.WriteLine($"{specification.Instrument} ({specification.BrokerSymbol}): point {specification.Point}, tick size {specification.TickSize}, tick value {specification.TickValue} {specification.AccountCurrency}, contract {specification.ContractSize}.");
        Console.WriteLine($"Volumes: min {specification.VolumeMin}, step {specification.VolumeStep}, max {specification.VolumeMax}. Stops level {specification.StopsLevelPoints} points. Spread now {specification.CurrentSpreadPoints} points.");
        if (commission is null)
        {
            Console.WriteLine("Give the round-trip commission per lot (account currency) to see the risk engine specification.");
            return 0;
        }

        if (!decimal.TryParse(commission, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            Console.Error.WriteLine("The commission must be a non-negative number, for example 7.00.");
            return 1;
        }

        decimal? spreadPoints = null;
        if (spread is not null && spread.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var bars = Mt5DatasetReader.ReadBars(spread);
            if (!string.Equals(bars.Manifest.Instrument, specification.Instrument, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"The bars are for {bars.Manifest.Instrument}, the specification for {specification.Instrument}.");
                return 1;
            }

            spreadPoints = ContractSpecifications.SpreadPercentile(bars.Bars, 0.95m);
            Console.WriteLine($"Spread in {bars.Bars.Count} bars: median {ContractSpecifications.SpreadPercentile(bars.Bars, 0.5m)}, 95th percentile {spreadPoints}, 99th {ContractSpecifications.SpreadPercentile(bars.Bars, 0.99m)}, max {bars.Bars.Max(bar => bar.Spread)} points. Using the 95th percentile.");
        }
        else if (spread is not null)
        {
            if (!decimal.TryParse(spread, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            {
                Console.Error.WriteLine("The spread must be a positive number of points, or a bar manifest to measure it from.");
                return 1;
            }

            spreadPoints = parsed;
        }

        var risk = specification.ToRiskSpecification(value, spreadPoints);
        var costs = risk.TradingCosts!;
        Console.WriteLine($"Risk engine: tick size {risk.TickSize}, tick value {risk.TickValue.Amount} {risk.TickValue.Currency.Value}, spread {costs.SpreadTicks} ticks, commission {costs.CommissionPerQuantity.Amount} per lot, quantity {risk.MinimumQuantity}..{risk.MaximumQuantity} step {risk.QuantityStep}.");
        return 0;
    }

    private static readonly JsonSerializerOptions ReportJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    private static int Quality(string[] manifests)
    {
        var analyzer = new DataQualityAnalyzer(BrokerServerClock.NewYorkPlusSeven);
        var exitCode = 0;
        foreach (var manifestPath in manifests)
        {
            var dataset = Mt5DatasetReader.ReadBars(manifestPath);
            var profile = TradingSessionProfile.ForInstrument(dataset.Manifest.Instrument);
            if (profile is null)
            {
                Console.Error.WriteLine($"No trading session profile for {dataset.Manifest.Instrument}.");
                return 1;
            }

            var report = analyzer.Analyze(dataset, profile);
            var reportPath = manifestPath.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase)
                ? string.Concat(manifestPath.AsSpan(0, manifestPath.Length - ".manifest.json".Length), ".quality.json")
                : manifestPath + ".quality.json";
            File.WriteAllText(reportPath, JsonSerializer.Serialize(report, ReportJson));

            var gapCounts = string.Join(", ", report.Gaps.GroupBy(gap => gap.Kind).OrderBy(group => group.Key).Select(group => $"{group.Key} {group.Count()}"));
            Console.WriteLine($"{report.Verdict.ToString().ToUpperInvariant()} {report.Instrument} {report.Timeframe}: {report.Bars} bars, {report.FirstBarUtc:yyyy-MM-dd HH:mm} to {report.LastBarUtc:yyyy-MM-dd HH:mm} UTC (clock {report.ServerClock}, agreement {report.ClockAgreement:P0}).");
            Console.WriteLine($"  Gaps: {(gapCounts.Length == 0 ? "none" : gapCounts)}; {report.MissingBarsInSession} bars missing inside sessions.");
            Console.WriteLine($"  Spread: median {report.Spread.Median}, p95 {report.Spread.Percentile95}, p99 {report.Spread.Percentile99}, max {report.Spread.Maximum} points.");
            foreach (var finding in report.Findings) Console.WriteLine($"  [{finding.Code}] {finding.Message}");
            Console.WriteLine($"  Report: {reportPath}");
            exitCode = Math.Max(exitCode, report.Verdict switch { DataQualityVerdict.Fail => 5, DataQualityVerdict.Review => 4, _ => 0 });
        }

        return exitCode;
    }

    private static MarketHistoryDbContext? CreateContext()
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine($"Set the {ConnectionVariable} environment variable to the PostgreSQL connection string.");
            return null;
        }

        return new MarketHistoryDbContext(new DbContextOptionsBuilder<MarketHistoryDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(MarketHistoryDbContext).Assembly.FullName))
            .Options);
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            Usage:
              trademind-market-history check <manifest.json>...      verify exports without a database
              trademind-market-history spec <SYMBOL_spec.json> [commission_per_lot [spread_points | bars.manifest.json]]
              trademind-market-history quality <manifest.json>...     data quality report (writes <name>.quality.json)
              trademind-market-history migrate                       create or update the tables
              trademind-market-history import <manifest.json>...     load verified exports
            The database connection string is read from TRADEMIND_MARKET_HISTORY_CONNECTION.
            """);
        return 1;
    }
}
