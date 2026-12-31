using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Application.ExternalData;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Cli;

/// <summary>Copies exactly the bytes supplied to the research parsers into a content-addressed directory.</summary>
public sealed class ResearchEvidenceBundle
{
    private readonly string directory;
    private readonly Dictionary<string, ExperimentArtifact> artifacts = new(StringComparer.Ordinal);
    private readonly HashSet<string> written = new(StringComparer.Ordinal);

    public ResearchEvidenceBundle(string path)
    {
        directory = Path.GetFullPath(path);
        if (Directory.Exists(directory)) throw new IOException("Evidence directory already exists; choose a new path.");
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, "blobs"));
        // Concurrent creators cannot share a bundle.
        WriteNew(Path.Combine(directory, "capture.started"), Encoding.UTF8.GetBytes("research-evidence-v1\n"));
    }

    public void Capture(string role, byte[] bytes)
    {
        var digest = Digest(bytes);
        if (!artifacts.TryAdd(role, new ExperimentArtifact(role, digest)))
            throw new InvalidOperationException($"Evidence role was captured twice: {role}.");
        if (written.Add(digest)) WriteNew(BlobPath(directory, digest), bytes);
    }

    public Action<byte[], byte[]> Bars(string prefix) => (manifest, payload) =>
    {
        Capture(prefix + "-manifest", manifest);
        Capture(prefix + "-payload", payload);
    };

    public byte[] Read(string role, string path)
    {
        var bytes = File.ReadAllBytes(path);
        Capture(role, bytes);
        return bytes;
    }

    public string CaptureBuild()
    {
        var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var commit = version.Split('+').Last();
        if (!version.Contains('+') || (!ExperimentIdentity.IsHex(commit, 40) && !ExperimentIdentity.IsHex(commit, 64)))
            throw new InvalidOperationException("Evidence requires a Git-backed build with a full SourceRevisionId in AssemblyInformationalVersion.");

        var roles = new List<string>();
        foreach (var path in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (name != "trademind-backtest" && !name.StartsWith("trademind.", StringComparison.Ordinal)) continue;
            var role = "build-assembly-" + name;
            Read(role, path);
            roles.Add(role);
        }
        if (!roles.Contains("build-assembly-trademind-backtest", StringComparer.Ordinal)
            || !roles.Contains("build-assembly-trademind.backtesting.application", StringComparer.Ordinal))
            throw new InvalidOperationException("The CLI and application assemblies are required for evidence.");
        Capture("build", Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(new ResearchBuildEvidence(commit, version, roles.Order(StringComparer.Ordinal).ToArray()))));
        return commit;
    }

    public ExperimentDefinition Finish(ResearchExecutionEvidence execution, byte[] reportBytes)
    {
        Capture("execution-settings", Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(execution)));
        Capture("robustness-report", reportBytes);
        var definition = execution.Definition(artifacts.Values.ToArray());
        // The candidate appears last; a crashed capture without it cannot be registered.
        WriteNew(Path.Combine(directory, "candidate.json"), Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(definition)));
        return definition;
    }

    /// <summary>Verify hashes, research boundary, effective inputs, and stress results before registration.</summary>
    public static ExperimentDefinition Verify(string path, ExperimentDefinition requested)
    {
        var directory = Path.GetFullPath(path);
        var definition = ExperimentIdentity.Read<ExperimentDefinition>(File.ReadAllText(Path.Combine(directory, "candidate.json"))).Normalize();
        if (ExperimentIdentity.CandidateId(definition) != ExperimentIdentity.CandidateId(requested))
            throw new InvalidDataException("Requested candidate differs from the captured evidence.");

        var byRole = definition.Artifacts.ToDictionary(item => item.Role, StringComparer.Ordinal);
        byte[] ReadVerified(string role)
        {
            if (!byRole.TryGetValue(role, out var artifact)) throw new InvalidDataException($"Missing evidence role: {role}.");
            var bytes = File.ReadAllBytes(BlobPath(directory, artifact.Sha256));
            if (Digest(bytes) != artifact.Sha256) throw new InvalidDataException($"Evidence hash mismatch: {role}.");
            return bytes;
        }

        HistoricalBarDataset ReadDataset(string prefix)
        {
            var manifest = Mt5DatasetReader.ReadManifest(Decode(ReadVerified(prefix + "-manifest")));
            // Even in a supplied evidence bundle, check metadata before opening the payload blob.
            ResearchDataBoundary.ValidateManifest(manifest);
            var dataset = Mt5DatasetReader.ReadBars(manifest, ReadVerified(prefix + "-payload"));
            return ResearchDataBoundary.ValidateRows(dataset);
        }

        var dataset = ReadDataset("research");
        if (byRole.ContainsKey("reference-manifest") || byRole.ContainsKey("reference-payload"))
            _ = ReadDataset("reference");
        var execution = ExperimentIdentity.Read<ResearchExecutionEvidence>(Decode(ReadVerified("execution-settings")));
        if (ExperimentIdentity.CandidateId(execution.Definition(definition.Artifacts)) != ExperimentIdentity.CandidateId(definition))
            throw new InvalidDataException("Candidate differs from captured execution settings.");
        if (string.Equals(execution.Strategy, "kronos", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Kronos is diagnostic only and cannot be registered.");
        if (!string.Equals(dataset.Manifest.Instrument, execution.Instrument, StringComparison.OrdinalIgnoreCase)
            || !dataset.Bars.Any(bar => bar.Time == execution.FirstBarServerTime)
            || !dataset.Bars.Any(bar => bar.Time == execution.LastBarServerTime)
            || execution.FirstBarServerTime >= execution.LastBarServerTime)
            throw new InvalidDataException("Execution time range or instrument differs from captured research data.");
        var contract = ContractSpecifications.Read(Decode(ReadVerified("contract")));
        if (!string.Equals(contract.Instrument, execution.Instrument, StringComparison.OrdinalIgnoreCase) || contract.Point != dataset.Manifest.Point)
            throw new InvalidDataException("Contract instrument differs from the captured execution.");
        var build = ExperimentIdentity.Read<ResearchBuildEvidence>(Decode(ReadVerified("build")));
        var roles = byRole.Keys.Where(role => role.StartsWith("build-assembly-", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        if (build.GitCommit != definition.GitCommit || !build.InformationalVersion.EndsWith("+" + build.GitCommit, StringComparison.Ordinal)
            || build.AssemblyRoles is null || !roles.SequenceEqual(build.AssemblyRoles)
            || !roles.Contains("build-assembly-trademind-backtest", StringComparer.Ordinal)
            || !roles.Contains("build-assembly-trademind.backtesting.application", StringComparer.Ordinal))
            throw new InvalidDataException("Build descriptor does not match candidate and captured assemblies.");
        var report = ExperimentIdentity.Read<RobustnessReport>(Decode(ReadVerified("robustness-report")));
        var clock = BrokerServerClock.FromName(execution.Clock);
        if (report.FromUtc != clock.ToUtc(execution.FirstBarServerTime) || report.ToUtc != clock.ToUtc(execution.LastBarServerTime))
            throw new InvalidDataException("Report interval differs from the effective execution interval.");
        execution.ValidateReport(report);
        // Recheck external timestamp boundaries as well as bytes; filenames cannot authorize a payload.
        foreach (var role in byRole.Keys.Where(role => role is not "research-manifest" and not "research-payload" and not "reference-manifest" and not "reference-payload"))
        {
            var bytes = ReadVerified(role);
            if (role == "external-events")
                ResearchDataBoundary.ValidateExternalTimes(ExternalDataReaders.MacroEvents(Lines(bytes), clock).Select(item => item.ServerTime));
            else if (role == "external-kronos")
            {
                // A forecast starting in research may nevertheless expire inside the reserved period.
                ResearchDataBoundary.ValidateExternalTimes(ExternalDataReaders.KronosForecasts(Lines(bytes), clock)
                    .SelectMany(item => new[] { item.Origin, item.AvailableAt, item.ExpiresAt }));
                throw new InvalidDataException("Kronos is diagnostic only and cannot be registered as evidence.");
            }
            else if (role.StartsWith("binance-fr-", StringComparison.Ordinal))
                ResearchDataBoundary.ValidateExternalTimes(ZipLines(bytes).SelectMany(lines => ExternalDataReaders.FundingRates(lines, clock)).Select(item => item.AvailableAt));
            else if (role.StartsWith("binance-m-", StringComparison.Ordinal))
                ResearchDataBoundary.ValidateExternalTimes(ZipLines(bytes).SelectMany(lines => ExternalDataReaders.Metrics(lines, clock)).Select(item => item.OpenInterest.AvailableAt));
            else if (role is not "build" and not "execution-settings" and not "robustness-report" and not "contract"
                && !role.StartsWith("build-assembly-", StringComparison.Ordinal))
                throw new InvalidDataException($"Unsupported evidence role: {role}.");
        }
        return definition;
    }

    private static IEnumerable<string> Lines(byte[] bytes)
    {
        using var reader = new StringReader(Decode(bytes));
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static IEnumerable<string[]> ZipLines(byte[] bytes)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            yield return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
    }

    public static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string BlobPath(string path, string digest) => Path.Combine(path, "blobs", ExperimentIdentity.CheckSha256(digest));

    private static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }
}
