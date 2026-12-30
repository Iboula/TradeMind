using System.Text.Json;
using System.Text.Json.Serialization;
using TradeMind.Backtesting.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>
/// Append-only record of every test on the reserved final period (spec 011). The more candidates are
/// tried there, the more likely one passes by luck. Allocate the global 5% budget across all instruments
/// using alpha_n = 0.05 / (n * (n + 1)); the infinite sum is 0.05. A variant can use the reserved period only once.
/// </summary>
public static class HoldoutLedger
{
    public const decimal FamilyErrorRate = 0.05m;

    /// <summary>
    /// Families that were tuned and judged on September to December 2026 in spec 010: for them the reserved
    /// period is not new, so they may not use it.
    /// </summary>
    public static readonly IReadOnlySet<string> SeenReservedPeriod = new HashSet<string>(StringComparer.Ordinal) { "donchian", "opening-range", "ema-pullback" };

    /// <summary>Instrument and strategy pairs that read the reserved period outside the ledger (spec 016 incident of 2026-12-29).</summary>
    public static readonly IReadOnlySet<(string Instrument, string Strategy)> SeenReservedPeriodOn = new HashSet<(string, string)> { ("NAS100", "rsi2-calm") };

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static IReadOnlyList<HoldoutEntry> Read(string path)
    {
        if (!File.Exists(path)) return [];
        return File.ReadAllLines(path)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize<HoldoutEntry>(line, Json) ?? throw new InvalidDataException($"Unreadable ledger line in {path}."))
            .ToArray();
    }

    /// <summary>The trial number and the significance threshold for the next use of the reserved period.</summary>
    public static (int Trial, decimal Significance) Next(IReadOnlyList<HoldoutEntry> entries, string instrument, string strategy, string variant)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (SeenReservedPeriod.Contains(strategy))
            throw new InvalidOperationException($"{strategy} was tuned and judged on September to December 2026 (spec 010); the reserved period is not new for it.");
        if (SeenReservedPeriodOn.Contains((instrument, strategy)))
            throw new InvalidOperationException($"{strategy} on {instrument} already read the reserved period by mistake on 2026-12-29 (spec 016); it is not new for it.");
        if (entries.Any(entry => entry.Instrument == instrument && entry.Strategy == strategy && entry.Variant == variant))
            throw new InvalidOperationException($"{strategy} ({variant}) on {instrument} has already used the reserved period; it cannot be tested there again.");
        // Legacy or inconsistent ledgers cannot be silently reset or reinterpreted under the new policy.
        for (var index = 0; index < entries.Count; index++)
        {
            var number = index + 1;
            var entry = entries[index];
            if (entry.Trial != number || entry.Significance <= 0 || entry.Significance > Allocation(number))
                throw new InvalidOperationException("The ledger contains a trial outside the global alpha-spending policy. Preserve it and register a new independent holdout before further testing.");
        }

        var trial = checked(entries.Count + 1);
        return (trial, Allocation(trial));
    }

    private static decimal Allocation(int trial) => FamilyErrorRate / ((decimal)trial * (trial + 1m));

    /// <summary>Enough random runs for the smallest achievable p-value to be well below the threshold.</summary>
    public static int RandomRunsFor(decimal significance) => Math.Max(200, (int)Math.Ceiling(10m / significance));

    public static void Append(string path, HoldoutEntry entry)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.AppendAllText(path, JsonSerializer.Serialize(entry, Json) + Environment.NewLine);
    }
}
