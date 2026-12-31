using System.Security.Cryptography;
using System.Text;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Cli;

namespace TradeMind.Backtesting.Tests;

public sealed class ExperimentJournalTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string Digest = new('a', 64);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly TestClock clock = new(Now);
    private readonly ECDsa custodian = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string JournalPath => Path.Combine(directory.FullName, "campaign.jsonl");
    private ExperimentCampaign Campaign => new("fresh-window", Now.AddDays(1), Now.AddDays(10));

    [Fact]
    public void RegistrationFreezesNormalizedCandidateAndAllRequiredArtifacts()
    {
        var journal = NewJournal();
        var candidate = Candidate();
        var registered = journal.Register(candidate);
        Assert.Equal(registered.Id, ExperimentIdentity.CandidateId(candidate with { Artifacts = candidate.Artifacts.Reverse().ToArray(), Instrument = " btcusd " }));
        Assert.Equal(registered.Id, Assert.Single(journal.Read().Registered).Id);
        Assert.Throws<InvalidOperationException>(() => journal.Register(candidate with { Capital = 500, Instrument = "btcusd", Variant = " A " }));
        Assert.Throws<ArgumentException>(() => journal.Register(candidate with { Artifacts = [] }));
        Assert.NotEqual(registered.Id, ExperimentIdentity.CandidateId(candidate with { Capital = 500 }));
    }

    [Fact]
    public void RegistrationAndEvaluationHaveFixedTimeBoundaries()
    {
        var journal = NewJournal();
        var candidate = journal.Register(Candidate());
        Assert.Throws<InvalidOperationException>(() => journal.Reserve(candidate.Id, Digest, Anchor(journal)));
        clock.Now = Campaign.StartUtc;
        Assert.Throws<InvalidOperationException>(() => journal.Register(Candidate("XAUUSD")));
        clock.Now = Campaign.EndUtc;
        Assert.Equal(1, journal.Reserve(candidate.Id, Digest, Anchor(journal)).Trial);
    }

    [Fact]
    public void PendingReservationConsumesAlphaAfterRestartAcrossInstruments()
    {
        var journal = NewJournal();
        var first = journal.Register(Candidate());
        var second = journal.Register(Candidate("XAUUSD"));
        clock.Now = Campaign.EndUtc;
        Assert.Equal(0.025m, journal.Reserve(first.Id, Digest, Anchor(journal)).Significance);
        // Simulate a process dying after reserving but before completing.
        var restarted = new ExperimentJournal(JournalPath, clock);
        Assert.Throws<InvalidOperationException>(() => restarted.Reserve(first.Id, Digest, Anchor(restarted)));
        var next = restarted.Reserve(second.Id, Digest, Anchor(restarted));
        Assert.Equal(2, next.Trial);
        Assert.Equal(0.05m / 6m, next.Significance);
        Assert.Equal(2, restarted.Read().Reservations.Count);
        Assert.Empty(restarted.Read().Completions);
    }

    [Fact]
    public void OnlyOneCompletionIsAllowedForAReservation()
    {
        var journal = NewJournal();
        var candidate = journal.Register(Candidate());
        clock.Now = Campaign.EndUtc;
        Assert.Throws<InvalidOperationException>(() => journal.Complete(candidate.Id, Digest, Anchor(journal)));
        journal.Reserve(candidate.Id, Digest, Anchor(journal));
        journal.Complete(candidate.Id, Digest, Anchor(journal));
        Assert.Throws<InvalidOperationException>(() => journal.Complete(candidate.Id, new string('b', 64), Anchor(journal)));
        Assert.Equal(Digest, Assert.Single(journal.Read().Completions).ResultSha256);
    }

    [Fact]
    public void ExistingJournalCannotBeResetAndMissingJournalCannotBeCreatedImplicitly()
    {
        var missing = new ExperimentJournal(JournalPath, clock);
        Assert.Throws<FileNotFoundException>(() => missing.Register(Candidate()));
        Assert.False(File.Exists(JournalPath));
        var journal = NewJournal();
        Assert.Throws<IOException>(() => journal.Initialize(Campaign));
        Assert.Throws<ArgumentException>(() => new ExperimentJournal(Path.Combine(directory.FullName, "past.jsonl"), clock)
            .Initialize(Campaign with { StartUtc = Now }));
    }

    [Fact]
    public void ChangedOrPartiallyWrittenJournalFailsClosed()
    {
        var journal = NewJournal();
        journal.Register(Candidate());
        var original = File.ReadAllText(JournalPath);
        File.WriteAllText(JournalPath, original.Replace("BTCUSD", "ETHUSD", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => journal.Read());
        File.WriteAllText(JournalPath, original + "{");
        Assert.Throws<InvalidDataException>(() => journal.Read());
    }

    [Fact]
    public async Task TwoConcurrentReservationsCannotBothSucceed()
    {
        var journal = NewJournal();
        var candidate = journal.Register(Candidate());
        clock.Now = Campaign.EndUtc;
        var anchor = Anchor(journal);
        using var gate = new ManualResetEventSlim(false);
        Task<bool> Attempt() => Task.Run(() =>
        {
            gate.Wait();
            try
            {
                new ExperimentJournal(JournalPath, clock).Reserve(candidate.Id, Digest, anchor);
                return true;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException) { return false; }
        });
        var first = Attempt();
        var second = Attempt();
        gate.Set();
        Assert.Single(await Task.WhenAll(first, second), success => success);
        Assert.Single(journal.Read().Reservations);
    }

    [Fact]
    public async Task StatusDoesNotRequireAnyMarketFiles()
    {
        NewJournal();
        Assert.Equal(0, await Program.Main(["experiment-status", "--journal", JournalPath]));
        Assert.Equal(1, await Program.Main(["experiment-status", "--journal", JournalPath, "--bars", "protected.csv"]));
    }

    [Fact]
    public void SignedCheckpointCannotAuthorizeASecondMutationOrRolledBackJournal()
    {
        var journal = NewJournal();
        var first = journal.Register(Candidate());
        var second = journal.Register(Candidate("XAUUSD"));
        clock.Now = Campaign.EndUtc;
        var before = File.ReadAllBytes(JournalPath);
        var originalAnchor = Anchor(journal);
        journal.Reserve(first.Id, Digest, originalAnchor);
        Assert.Throws<InvalidDataException>(() => journal.Reserve(second.Id, Digest, originalAnchor));

        // The custodian retains the newer checkpoint. Reverting to a valid old prefix is detected.
        var latest = Anchor(journal);
        File.WriteAllBytes(JournalPath, before);
        Assert.Single(journal.Read().Registered, item => item.Id == first.Id);
        Assert.Throws<InvalidDataException>(() => journal.VerifyAnchor(latest));
        Assert.Throws<InvalidDataException>(() => journal.Reserve(first.Id, Digest, latest));
    }

    [Fact]
    public void WrongKeyJournalSignatureOrLatestDigestIsRejected()
    {
        var journal = NewJournal();
        var checkpoint = journal.Checkpoint();
        var bytes = Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(checkpoint));
        var signature = custodian.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var key = custodian.ExportSubjectPublicKeyInfoPem();
        var pin = Convert.ToHexStringLower(SHA256.HashData(custodian.ExportSubjectPublicKeyInfo()));
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Assert.Throws<InvalidDataException>(() => VerifiedJournalAnchor.Verify(bytes, signature, key, Digest, checkpoint.JournalId, hash));
        Assert.Throws<InvalidDataException>(() => VerifiedJournalAnchor.Verify(bytes, signature, key, pin, Digest, hash));
        Assert.Throws<InvalidDataException>(() => VerifiedJournalAnchor.Verify(bytes, signature, key, pin, checkpoint.JournalId, Digest));
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var wrongSignature = other.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        Assert.Throws<InvalidDataException>(() => VerifiedJournalAnchor.Verify(bytes, wrongSignature, key, pin, checkpoint.JournalId, hash));
    }

    [Fact]
    public async Task CheckpointExportDoesNotOverwriteAndVerificationNeedsIndependentPins()
    {
        var journal = NewJournal();
        var path = Path.Combine(directory.FullName, "checkpoint.json");
        Assert.Equal(0, await Program.Main(["experiment-checkpoint", "--journal", JournalPath, "--out", path]));
        Assert.Equal(1, await Program.Main(["experiment-checkpoint", "--journal", JournalPath, "--out", path]));
        var bytes = File.ReadAllBytes(path);
        var signaturePath = Path.Combine(directory.FullName, "signature.der");
        File.WriteAllBytes(signaturePath, custodian.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        var keyPath = Path.Combine(directory.FullName, "public.pem");
        File.WriteAllText(keyPath, custodian.ExportSubjectPublicKeyInfoPem());
        var pin = Convert.ToHexStringLower(SHA256.HashData(custodian.ExportSubjectPublicKeyInfo()));
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Assert.Equal(0, await Program.Main(["experiment-verify-anchor", "--journal", JournalPath, "--checkpoint", path,
            "--signature", signaturePath, "--public-key", keyPath, "--trusted-key-sha256", pin,
            "--trusted-journal-id", journal.Checkpoint().JournalId, "--trusted-checkpoint-sha256", hash]));
        Assert.Equal(1, await Program.Main(["experiment-verify-anchor", "--journal", JournalPath, "--checkpoint", path]));
        Assert.Empty(journal.Read().Reservations);
    }

    private VerifiedJournalAnchor Anchor(ExperimentJournal journal)
    {
        var checkpoint = journal.Checkpoint();
        var bytes = Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(checkpoint));
        var signature = custodian.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return VerifiedJournalAnchor.Verify(bytes, signature, custodian.ExportSubjectPublicKeyInfoPem(),
            Convert.ToHexStringLower(SHA256.HashData(custodian.ExportSubjectPublicKeyInfo())),
            checkpoint.JournalId, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    private ExperimentJournal NewJournal()
    {
        var journal = new ExperimentJournal(JournalPath, clock);
        journal.Initialize(Campaign);
        return journal;
    }

    private static ExperimentDefinition Candidate(string instrument = "BTCUSD") => new(
        instrument, "squeeze-breakout", "a", new string('f', 40), 300m, 20, 0m, 900, 1, 30,
        new[] { "build", "research-manifest", "research-payload", "contract", "robustness-report", "execution-settings" }
            .Select(role => new ExperimentArtifact(role, Digest)).ToArray());

    public void Dispose()
    {
        custodian.Dispose();
        directory.Delete(true);
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
