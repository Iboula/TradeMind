using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TradeMind.Backtesting.Application.ExternalData;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Cli;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Tests;

public sealed class ResearchEvidenceBundleTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string BundlePath => Path.Combine(root.FullName, "evidence");
    private const string Strategy = "squeeze-breakout";
    private const string Variant = "a";
    private static readonly string Commit = new('a', 40);
    private static readonly long First = ResearchDataBoundary.ReservedFrom - 120;
    private static readonly long Last = First + 60;

    [Fact]
    public void EvidenceVerifiesCapturedBytesAndEffectiveConfiguration()
    {
        var candidate = Fixture();
        File.WriteAllText(Path.Combine(root.FullName, "source.manifest.json"), "modified after capture");
        var verified = ResearchEvidenceBundle.Verify(BundlePath, candidate);
        Assert.Equal(ExperimentIdentity.CandidateId(candidate), ExperimentIdentity.CandidateId(verified));
        Assert.Throws<InvalidDataException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate with { Capital = 500 }));
    }

    [Theory]
    [InlineData("research-payload")]
    [InlineData("robustness-report")]
    [InlineData("contract")]
    [InlineData("build-assembly-trademind-backtest")]
    public void AlteredArtifactIsRejected(string role)
    {
        var candidate = Fixture();
        File.WriteAllText(Blob(candidate, role), "changed");
        Assert.Throws<InvalidDataException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
    }

    [Theory]
    [InlineData(false, 30)]
    [InlineData(true, 29)]
    public void FailedOrUnderpoweredRobustnessCannotBeRegistered(bool passed, int trades)
    {
        var candidate = Fixture(passed, trades);
        Assert.Throws<InvalidDataException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
    }

    [Fact]
    public void MonthlyRestartEvidenceCannotBeRegistered()
    {
        var candidate = Fixture(monthlyRestart: true);
        Assert.Throws<InvalidDataException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
    }

    [Fact]
    public void ReservedManifestIsRejectedBeforeMissingPayloadIsOpened()
    {
        var candidate = Fixture(mixed: true);
        File.Delete(Blob(candidate, "research-payload"));
        var error = Assert.Throws<MarketDatasetException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
        Assert.Equal("RESERVED_PERIOD", error.Code);
    }

    [Theory]
    [InlineData(-60)] // expiry exactly at the reserved boundary, origin and availability still research
    [InlineData(0)]   // origin exactly at the reserved boundary
    public void ReservedExternalDataIsRejectedEvenWhenTheHashMatches(int originOffsetMinutes)
    {
        var candidate = Fixture(kronosOriginOffsetMinutes: originOffsetMinutes);
        var error = Assert.Throws<MarketDatasetException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
        Assert.Equal("RESERVED_PERIOD", error.Code);
    }

    [Fact]
    public void ResearchOnlyKronosForecastCannotBeRegisteredEvenWhenHashesMatch()
    {
        var candidate = Fixture(kronosOriginOffsetMinutes: -120);
        var error = Assert.Throws<InvalidDataException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
        Assert.Contains("Kronos is diagnostic only", error.Message);
    }

    [Theory]
    [InlineData("kronos")]
    [InlineData(" Kronos ")]
    public void KronosStrategyCannotBeRegisteredWithoutAnExternalArtifact(string strategy)
    {
        var candidate = Fixture(strategy: strategy);
        var error = Assert.Throws<InvalidDataException>(() => ResearchEvidenceBundle.Verify(BundlePath, candidate));
        Assert.Contains("Kronos is diagnostic only", error.Message);
    }

    [Fact]
    public async Task RegistrationRequiresEvidenceAndDoesNotConsumeTrial()
    {
        var candidate = Fixture();
        var now = DateTimeOffset.UtcNow;
        var journalPath = Path.Combine(root.FullName, "journal.jsonl");
        var journal = new ExperimentJournal(journalPath);
        journal.Initialize(new ExperimentCampaign("synthetic", now.AddDays(1), now.AddDays(2)));
        var definitionPath = Path.Combine(BundlePath, "candidate.json");
        Assert.Equal(1, await Program.Main(["experiment-register", "--journal", journalPath, "--definition", definitionPath]));
        Assert.Empty(journal.Read().Registered);
        Assert.Equal(0, await Program.Main(["experiment-register", "--journal", journalPath, "--definition", definitionPath, "--evidence", BundlePath]));
        Assert.Equal(ExperimentIdentity.CandidateId(candidate), Assert.Single(journal.Read().Registered).Id);
        Assert.Empty(journal.Read().Reservations);
    }

    [Fact]
    public void BundleCannotBeOverwritten()
    {
        _ = Fixture();
        Assert.Throws<IOException>(() => new ResearchEvidenceBundle(BundlePath));
    }

    private ExperimentDefinition Fixture(bool passed = true, int trades = 30, bool mixed = false, int? kronosOriginOffsetMinutes = null, bool monthlyRestart = false, string strategy = Strategy)
    {
        var writer = new ResearchEvidenceBundle(BundlePath);
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes($"time,open,high,low,close,tick_volume,spread,real_volume\n{First},100,101,99,100,10,1,0\n{Last},100,101,99,100,10,1,0\n"));
        var payload = buffer.ToArray();
        var manifest = new
        {
            schema_version = 1, dataset = "bars", instrument = "XAUUSD", broker_symbol = "XAUUSD",
            timeframe = "M1", requested_from = DateTimeOffset.FromUnixTimeSeconds(First),
            requested_to = DateTimeOffset.FromUnixTimeSeconds(ResearchDataBoundary.ReservedFrom + (mixed ? 60 : 0)),
            rows = 2, columns = new[] { "time", "open", "high", "low", "close", "tick_volume", "spread", "real_volume" },
            file = "bars.csv.gz", sha256 = Convert.ToHexStringLower(SHA256.HashData(payload)), point = "0.01",
            price_unit = "points", time_basis = "broker_server_time", source = new { server = "Demo", account = "demo" }
        };
        var manifestPath = Path.Combine(root.FullName, "source.manifest.json");
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        File.WriteAllBytes(manifestPath, manifestBytes);
        File.WriteAllBytes(Path.Combine(root.FullName, "bars.csv.gz"), payload);
        if (mixed) writer.Bars("research")(manifestBytes, payload); // adversarial fixture; production reader refuses this
        else _ = ResearchDataBoundary.ReadBars(manifestPath, writer.Bars("research"));
        writer.Capture("contract", Encoding.UTF8.GetBytes("""
            {"schema_version":1,"source":{"account":"demo"},"specification":{
            "instrument":"XAUUSD","broker_symbol":"XAUUSD","digits":2,"point":"0.01","tick_size":"0.01",
            "tick_value":"1","contract_size":"100","volume_min":"0.01","volume_step":"0.01","volume_max":"100",
            "stops_level_points":0,"freeze_level_points":0,"filling_modes":["FOK"],"profit_currency":"USD",
            "margin_currency":"USD","account_currency":"USD","current_spread_points":10,"spread_is_floating":true,
            "swap_long":"0","swap_short":"0"}}
            """));
        // Synthetic bytes deliberately stand in for build artifacts in this unit test.
        var roles = new[] { "build-assembly-trademind-backtest", "build-assembly-trademind.backtesting.application" };
        foreach (var role in roles) writer.Capture(role, Encoding.UTF8.GetBytes(role));
        writer.Capture("build", Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(new ResearchBuildEvidence(Commit, "1.0+" + Commit, roles))));
        var clock = BrokerServerClock.NewYorkPlusSeven;
        if (kronosOriginOffsetMinutes is { } offset)
        {
            var origin = clock.ToUtc(ResearchDataBoundary.ReservedFrom).AddMinutes(offset);
            string Timestamp(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            writer.Capture("external-kronos", Encoding.UTF8.GetBytes($"{ExternalDataReaders.KronosHeader}\n{Timestamp(origin)},{Timestamp(origin.AddMinutes(15))},{Timestamp(origin.AddHours(1))},100,101\n"));
        }
        var execution = new ResearchExecutionEvidence("XAUUSD", strategy, Variant, Commit, 300, 10, 0, 900, 1, 30, First, Last, clock.Name, monthlyRestart);
        var statistics = new BacktestStatistics(Trades: trades, Wins: trades, Losses: 0, WinRate: 100, NetProfit: 30, GrossProfit: 30,
            GrossLoss: 0, ProfitFactor: null, ExpectancyPerTrade: 1, AverageR: 1, AverageWin: 1, AverageLoss: 0,
            MaximumDrawdown: 0, MaximumDrawdownPercent: 0, MaximumConsecutiveLosses: 0, TotalSpreadCost: 0,
            TotalCommission: 0, TotalSwap: 0, StartingCapital: 300, FinalEquity: 330, ReturnPercent: 10, Signals: trades,
            RejectedSignals: 0, SignalsSkippedAfterGap: 0);
        var cases = new[] { "as tested", "costs doubled", "entry one decision bar later", "settings at 50%", "settings at 150%" }
            .Select(name => new RobustnessCase(name, statistics, passed)).ToArray();
        var report = new RobustnessReport(strategy, Variant, "XAUUSD", clock.ToUtc(First), clock.ToUtc(Last), cases, passed) { CapitalMode = monthlyRestart ? CapitalReplayMode.IndependentMonthly : CapitalReplayMode.Continuous };
        return writer.Finish(execution, Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(report)));
    }

    private string Blob(ExperimentDefinition candidate, string role) =>
        Path.Combine(BundlePath, "blobs", candidate.Artifacts.Single(item => item.Role == role).Sha256);

    public void Dispose() => root.Delete(true);
}
