using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Cli;

namespace TradeMind.Backtesting.Tests;

public sealed class ExperimentJournalTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string Digest = new('a', 64);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly TestClock clock = new(Now);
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
        Assert.Throws<InvalidOperationException>(() => journal.Reserve(candidate.Id, Digest));
        clock.Now = Campaign.StartUtc;
        Assert.Throws<InvalidOperationException>(() => journal.Register(Candidate("XAUUSD")));
        clock.Now = Campaign.EndUtc;
        Assert.Equal(1, journal.Reserve(candidate.Id, Digest).Trial);
    }

    [Fact]
    public void PendingReservationConsumesAlphaAfterRestartAcrossInstruments()
    {
        var journal = NewJournal();
        var first = journal.Register(Candidate());
        var second = journal.Register(Candidate("XAUUSD"));
        clock.Now = Campaign.EndUtc;
        Assert.Equal(0.025m, journal.Reserve(first.Id, Digest).Significance);
        // Simulate a process dying after reserving but before completing.
        var restarted = new ExperimentJournal(JournalPath, clock);
        Assert.Throws<InvalidOperationException>(() => restarted.Reserve(first.Id, Digest));
        var next = restarted.Reserve(second.Id, Digest);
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
        Assert.Throws<InvalidOperationException>(() => journal.Complete(candidate.Id, Digest));
        journal.Reserve(candidate.Id, Digest);
        journal.Complete(candidate.Id, Digest);
        Assert.Throws<InvalidOperationException>(() => journal.Complete(candidate.Id, new string('b', 64)));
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
        using var gate = new ManualResetEventSlim(false);
        Task<bool> Attempt() => Task.Run(() =>
        {
            gate.Wait();
            try
            {
                new ExperimentJournal(JournalPath, clock).Reserve(candidate.Id, Digest);
                return true;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException) { return false; }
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

    public void Dispose() => directory.Delete(true);

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
