using System.Text.Json;

namespace TradeMind.ResearchDashboard;

public sealed record Hypothesis(string Instrument, string Strategy, int HorizonMinutes);

public sealed record ResearchSnapshot(
    string StartServerDay,
    string EndExclusiveServerDay,
    int MinimumActiveWeeks,
    int MinimumObservations,
    IReadOnlyList<Hypothesis> Hypotheses)
{
    public static ResearchSnapshot LoadDraft()
    {
        using var stream = typeof(ResearchSnapshot).Assembly.GetManifestResourceStream(
            "TradeMind.ResearchDashboard.Proposal.json")
            ?? throw new InvalidOperationException("Frozen proposal not embedded.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("protocol").GetString() != "prospective-signal-proposal-v1"
            || root.GetProperty("status").GetString() != "draft_requires_independent_anchor"
            || !root.GetProperty("research_only").GetBoolean()
            || root.GetProperty("market_access").GetBoolean()
            || root.GetProperty("execution_authorized").GetBoolean()
            || !root.GetProperty("design").GetProperty("no_interim_outcomes").GetBoolean()
            || !root.GetProperty("window").GetProperty("decision_at_end_only").GetBoolean())
            throw new InvalidOperationException("Only the unregistered research draft is supported.");

        var window = root.GetProperty("window");
        var hypotheses = root.GetProperty("hypotheses").EnumerateArray()
            .Select(item => new Hypothesis(
                RequiredString(item, "instrument"),
                RequiredString(item, "strategy"),
                item.GetProperty("horizon_minutes").GetInt32()))
            .ToArray();
        return new ResearchSnapshot(
            RequiredString(window, "start_server_day"),
            RequiredString(window, "end_exclusive_server_day"),
            window.GetProperty("minimum_active_weeks").GetInt32(),
            window.GetProperty("minimum_observations").GetInt32(),
            Array.AsReadOnly(hypotheses));
    }

    private static string RequiredString(JsonElement element, string property) =>
        element.GetProperty(property).GetString()
        ?? throw new InvalidOperationException("Missing proposal value.");
}
