using System.Globalization;
using System.Text.Json;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>One frozen strategy variant registered for the forward test.</summary>
public sealed record ForwardCandidate(string Strategy, string Variant);

/// <summary>
/// Pre-registered forward test (spec 016): frozen variants judged on bars that did not exist when they were chosen.
/// Only bars from <see cref="StartServerDay"/> are read. The verdict counts only once the decision is due, so
/// looking at the progress every week does not turn into repeated testing. No order is ever sent.
/// </summary>
public sealed record ForwardPlan(
    string Instrument,
    string StartServerDay,
    string DecisionServerDay,
    int MinimumTrades,
    decimal Significance,
    decimal Capital,
    long SpreadPoints,
    IReadOnlyList<ForwardCandidate> Candidates,
    string RegisteredOn,
    string Rationale)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static ForwardPlan Read(string path)
    {
        var plan = JsonSerializer.Deserialize<ForwardPlan>(File.ReadAllText(path), Json) ?? throw new FormatException("The forward plan is empty.");
        return plan.Checked();
    }

    /// <summary>The start must come after the registration: a forward test reads only bars that did not exist when it was registered.</summary>
    public ForwardPlan Checked()
    {
        if (Candidates is not { Count: > 0 }) throw new FormatException("The forward plan registers no candidate.");
        if (Significance is <= 0 or >= 1) throw new FormatException("The forward plan significance must be between 0 and 1.");
        if (ServerDay(StartServerDay) <= ServerDay(RegisteredOn)) throw new FormatException("The forward start must come after the registration date; earlier bars were already available.");
        if (ServerDay(DecisionServerDay) <= ServerDay(StartServerDay)) throw new FormatException("The decision date must come after the start.");
        return this;
    }

    public long StartServerTime => ServerDay(StartServerDay);

    public long DecisionServerTime => ServerDay(DecisionServerDay);

    /// <summary>The registered candidate, or an error: a variant that was not registered cannot be judged forward.</summary>
    public ForwardCandidate Candidate(string strategy, string variant) =>
        Candidates.FirstOrDefault(item => item.Strategy == strategy && item.Variant == variant)
        ?? throw new ArgumentException($"{strategy} ({variant}) is not registered in the forward plan. Registered: {string.Join(" | ", Candidates.Select(item => $"{item.Strategy} ({item.Variant})"))}");

    /// <summary>The verdict counts once enough trades are in or the decision date is reached, whichever comes first.</summary>
    public bool IsDecisionDue(int trades, long lastBarServerTime) => trades >= MinimumTrades || lastBarServerTime >= DecisionServerTime;

    private static long ServerDay(string text) =>
        new DateTimeOffset(DateTime.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture), TimeSpan.Zero).ToUnixTimeSeconds();
}
