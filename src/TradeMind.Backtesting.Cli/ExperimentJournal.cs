using System.Text;
using System.Security.Cryptography;
using TradeMind.Backtesting.Application.Validation;

namespace TradeMind.Backtesting.Cli;

/// <summary>
/// Single-host append-only protocol. All cooperating processes acquire the same exclusive file handle;
/// a reservation is flushed before returning. A pending/crashed trial is never refunded.
/// </summary>
public sealed class ExperimentJournal(string path, TimeProvider? timeProvider = null)
{
    private static readonly UTF8Encoding Encoding = new(false, true);
    private const string Genesis = "trademind-experiment-journal-v1";
    private readonly string fullPath = Path.GetFullPath(path);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public void Initialize(ExperimentCampaign campaign)
    {
        ArgumentNullException.ThrowIfNull(campaign);
        campaign.Validate();
        var now = clock.GetUtcNow();
        if (campaign.StartUtc <= now) throw new ArgumentException("Campaign start must be in the future.");
        // Never implicitly create or reset an existing journal.
        using var stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Append(stream, Genesis, "campaign", new CampaignOpened(campaign, now));
    }

    public RegisteredExperiment Register(ExperimentDefinition definition)
    {
        var normalized = definition.Normalize();
        using var stream = Open();
        var state = ReadState(stream);
        var now = clock.GetUtcNow();
        var registration = new RegisteredExperiment(ExperimentIdentity.CandidateId(normalized), normalized, now);
        state.AddRegistration(registration);
        Append(stream, state.LastHash, "register", registration);
        return registration;
    }

    public ExperimentReservation Reserve(string id, string evaluationInputsSha256, VerifiedJournalAnchor anchor)
    {
        var digest = ExperimentIdentity.CheckSha256(evaluationInputsSha256);
        using var stream = Open();
        var state = ReadState(stream);
        ValidateAnchor(stream, state, anchor);
        var trial = checked(state.Reservations.Count + 1);
        var reservation = new ExperimentReservation(id, trial, ExperimentIdentity.Alpha(trial), digest, clock.GetUtcNow());
        state.AddReservation(reservation);
        Append(stream, state.LastHash, "reserve", reservation);
        return reservation;
    }

    public ExperimentCompletion Complete(string id, string resultSha256, VerifiedJournalAnchor anchor)
    {
        var digest = ExperimentIdentity.CheckSha256(resultSha256);
        using var stream = Open();
        var state = ReadState(stream);
        ValidateAnchor(stream, state, anchor);
        var completion = new ExperimentCompletion(id, digest, clock.GetUtcNow());
        state.AddCompletion(completion);
        Append(stream, state.LastHash, "complete", completion);
        return completion;
    }

    public ExperimentJournalSnapshot Read()
    {
        using var stream = Open();
        var state = ReadState(stream);
        return new(state.Campaign, state.Registered.ToArray(), state.Reservations.ToArray(), state.Completions.ToArray());
    }

    public ExperimentCheckpoint Checkpoint()
    {
        using var stream = Open();
        return CaptureCheckpoint(stream, ReadState(stream));
    }

    public void VerifyAnchor(VerifiedJournalAnchor anchor)
    {
        using var stream = Open();
        ValidateAnchor(stream, ReadState(stream), anchor);
    }

    private static void ValidateAnchor(FileStream stream, State state, VerifiedJournalAnchor anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        if (CaptureCheckpoint(stream, state) != anchor.Checkpoint)
            throw new InvalidDataException("Journal differs from the independently signed current checkpoint; refuse to continue.");
    }

    private static ExperimentCheckpoint CaptureCheckpoint(FileStream stream, State state)
    {
        stream.Seek(0, SeekOrigin.Begin);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return new ExperimentCheckpoint(1, state.Campaign, state.JournalId, state.LastHash, hash,
            stream.Length, state.Registered.Count, state.Reservations.Count, state.Completions.Count);
    }

    private FileStream Open() => new(fullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    private static void Append<T>(FileStream stream, string previous, string kind, T value)
    {
        var body = ExperimentIdentity.Serialize(new EventBody(kind, ExperimentIdentity.Serialize(value)));
        var envelope = new Envelope(previous, body, ExperimentIdentity.Hash(previous + "\n" + body));
        var bytes = Encoding.GetBytes(ExperimentIdentity.Serialize(envelope) + "\n");
        stream.Seek(0, SeekOrigin.End);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static State ReadState(FileStream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var document = reader.ReadToEnd();
        if (document.Length == 0 || document[^1] != '\n')
            throw new InvalidDataException("Empty or incomplete journal; do not reset or resume it automatically.");
        var previous = Genesis;
        State? state = null;
        foreach (var line in document[..^1].Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) throw new InvalidDataException("Empty journal record.");
            var envelope = ExperimentIdentity.Read<Envelope>(line);
            if (envelope.Previous != previous || envelope.Sha256 != ExperimentIdentity.Hash(previous + "\n" + envelope.Body))
                throw new InvalidDataException("The journal hash chain is inconsistent.");
            var body = ExperimentIdentity.Read<EventBody>(envelope.Body);
            if (state is null)
            {
                if (body.Kind != "campaign") throw new InvalidDataException("Missing campaign header.");
                var opened = ExperimentIdentity.Read<CampaignOpened>(body.Value);
                opened.Campaign.Validate();
                if (opened.OpenedUtc >= opened.Campaign.StartUtc) throw new InvalidDataException("Campaign was not opened before its start.");
                state = new State(opened.Campaign, opened.OpenedUtc, envelope.Sha256);
            }
            else
            {
                switch (body.Kind)
                {
                    case "register": state.AddRegistration(ExperimentIdentity.Read<RegisteredExperiment>(body.Value)); break;
                    case "reserve": state.AddReservation(ExperimentIdentity.Read<ExperimentReservation>(body.Value)); break;
                    case "complete": state.AddCompletion(ExperimentIdentity.Read<ExperimentCompletion>(body.Value)); break;
                    default: throw new InvalidDataException("Unexpected journal event.");
                }
            }

            previous = envelope.Sha256;
            state.LastHash = previous;
        }
        return state ?? throw new InvalidDataException("Missing campaign header.");
    }

    private sealed record Envelope(string Previous, string Body, string Sha256);
    private sealed record EventBody(string Kind, string Value);
    private sealed record CampaignOpened(ExperimentCampaign Campaign, DateTimeOffset OpenedUtc);

    private sealed class State(ExperimentCampaign campaign, DateTimeOffset openedUtc, string journalId)
    {
        public ExperimentCampaign Campaign { get; } = campaign;
        public string JournalId { get; } = journalId;
        public string LastHash { get; set; } = Genesis;
        public List<RegisteredExperiment> Registered { get; } = [];
        public List<ExperimentReservation> Reservations { get; } = [];
        public List<ExperimentCompletion> Completions { get; } = [];
        private DateTimeOffset LastUtc { get; set; } = openedUtc;

        private void Advance(DateTimeOffset time)
        {
            if (time < LastUtc) throw new InvalidOperationException("Journal timestamps cannot go backwards.");
            LastUtc = time;
        }

        public void AddRegistration(RegisteredExperiment registration)
        {
            var definition = registration.Definition.Normalize();
            if (registration.RegisteredUtc >= Campaign.StartUtc)
                throw new InvalidOperationException("Registration has closed; the campaign data could already exist.");
            if (registration.Id != ExperimentIdentity.CandidateId(definition))
                throw new InvalidDataException("Candidate identity does not match the frozen definition.");
            if (Registered.Any(item => item.Definition.Instrument == definition.Instrument
                && item.Definition.Strategy == definition.Strategy
                && string.Equals(item.Definition.Variant, definition.Variant, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("This candidate is already registered; changing settings cannot buy another trial.");
            Advance(registration.RegisteredUtc);
            Registered.Add(registration with { Definition = definition });
        }

        public void AddReservation(ExperimentReservation reservation)
        {
            if (reservation.ReservedUtc < Campaign.EndUtc)
                throw new InvalidOperationException("No interim evaluation: wait until the fixed campaign end.");
            if (!Registered.Any(item => item.Id == reservation.Id) || Reservations.Any(item => item.Id == reservation.Id))
                throw new InvalidOperationException("The candidate is not registered or has already consumed its trial.");
            var expected = checked(Reservations.Count + 1);
            if (reservation.Trial != expected || reservation.Significance != ExperimentIdentity.Alpha(expected))
                throw new InvalidDataException("Global alpha allocation is inconsistent.");
            _ = ExperimentIdentity.CheckSha256(reservation.EvaluationInputsSha256);
            Advance(reservation.ReservedUtc);
            Reservations.Add(reservation);
        }

        public void AddCompletion(ExperimentCompletion completion)
        {
            if (!Reservations.Any(item => item.Id == completion.Id) || Completions.Any(item => item.Id == completion.Id))
                throw new InvalidOperationException("Completion must refer to one pending reservation.");
            _ = ExperimentIdentity.CheckSha256(completion.ResultSha256);
            Advance(completion.CompletedUtc);
            Completions.Add(completion);
        }
    }
}
