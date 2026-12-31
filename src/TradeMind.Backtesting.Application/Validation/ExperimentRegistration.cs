using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>One independent, future-only evaluation window, shared across all instruments.</summary>
public sealed record ExperimentCampaign(string Name, DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        if (StartUtc.Offset != TimeSpan.Zero || EndUtc.Offset != TimeSpan.Zero || EndUtc <= StartUtc)
            throw new ArgumentException("The campaign requires an ordered, UTC start and exclusive end.");
    }
}

/// <summary>A content-addressed artifact (name is a logical role, not a path).</summary>
public sealed record ExperimentArtifact(string Role, string Sha256);

/// <summary>Frozen candidate and explicit execution configuration; no future market data is accessed here.</summary>
public sealed record ExperimentDefinition(
    string Instrument, string Strategy, string Variant, string GitCommit,
    decimal Capital, long SpreadPoints, decimal CommissionPerLot, int DecisionTimeframeSeconds,
    int Seed, int MinimumTrades, IReadOnlyList<ExperimentArtifact> Artifacts)
{
    public ExperimentDefinition Normalize()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Instrument);
        ArgumentException.ThrowIfNullOrWhiteSpace(Strategy);
        ArgumentException.ThrowIfNullOrWhiteSpace(Variant);
        if (Capital <= 0 || SpreadPoints < 0 || CommissionPerLot < 0 || DecisionTimeframeSeconds <= 0 || MinimumTrades <= 0)
            throw new ArgumentException("Frozen execution settings are invalid.");
        if (!ExperimentIdentity.IsHex(GitCommit, 40) && !ExperimentIdentity.IsHex(GitCommit, 64))
            throw new ArgumentException("A full Git commit SHA is required.");
        ArgumentNullException.ThrowIfNull(Artifacts);
        var artifacts = Artifacts.Select(item =>
        {
            ArgumentNullException.ThrowIfNull(item);
            ArgumentException.ThrowIfNullOrWhiteSpace(item.Role);
            return new ExperimentArtifact(item.Role.Trim().ToLowerInvariant(), ExperimentIdentity.CheckSha256(item.Sha256));
        }).OrderBy(item => item.Role, StringComparer.Ordinal).ToArray();
        if (artifacts.Select(item => item.Role).Distinct(StringComparer.Ordinal).Count() != artifacts.Length)
            throw new ArgumentException("Artifact roles must be unique.");
        foreach (var role in new[] { "build", "research-manifest", "research-payload", "contract", "robustness-report", "execution-settings" })
            if (!artifacts.Any(item => item.Role == role)) throw new ArgumentException($"Missing required artifact role: {role}.");
        return this with
        {
            Instrument = Instrument.Trim().ToUpperInvariant(),
            Strategy = Strategy.Trim().ToLowerInvariant(),
            Variant = Variant.Trim(),
            GitCommit = GitCommit.ToLowerInvariant(),
            Artifacts = artifacts
        };
    }
}

public static class ExperimentIdentity
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    public static T Read<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, Json) ?? throw new FormatException("Missing experiment document.");

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

    public static string CandidateId(ExperimentDefinition definition) => Hash(Serialize(definition.Normalize()));

    public static string CheckSha256(string value) =>
        IsHex(value, 64) ? value.ToLowerInvariant() : throw new ArgumentException("A SHA-256 digest must have 64 hexadecimal characters.");

    public static bool IsHex(string? value, int length) =>
        value is not null && value.Length == length && value.All(Uri.IsHexDigit);

    public static decimal Alpha(int trial)
    {
        if (trial <= 0) throw new ArgumentOutOfRangeException(nameof(trial));
        return HoldoutLedger.FamilyErrorRate / ((decimal)trial * (trial + 1m));
    }
}

public sealed record RegisteredExperiment(string Id, ExperimentDefinition Definition, DateTimeOffset RegisteredUtc);
public sealed record ExperimentReservation(string Id, int Trial, decimal Significance, string EvaluationInputsSha256, DateTimeOffset ReservedUtc);
public sealed record ExperimentCompletion(string Id, string ResultSha256, DateTimeOffset CompletedUtc);
public sealed record ExperimentJournalSnapshot(ExperimentCampaign Campaign, IReadOnlyList<RegisteredExperiment> Registered,
    IReadOnlyList<ExperimentReservation> Reservations, IReadOnlyList<ExperimentCompletion> Completions);

/// <summary>Exact, replay-validated journal state for independent custody and signing.</summary>
public sealed record ExperimentCheckpoint(int SchemaVersion, ExperimentCampaign Campaign, string JournalId,
    string HeadSha256, string ContentSha256, long ByteLength, int Registrations, int Reservations, int Completions);
