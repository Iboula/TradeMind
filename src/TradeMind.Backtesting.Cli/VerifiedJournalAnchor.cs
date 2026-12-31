using System.Security.Cryptography;
using System.Text;
using TradeMind.Backtesting.Application.Validation;

namespace TradeMind.Backtesting.Cli;

/// <summary>
/// Detached ECDSA P-256 signature over the exact checkpoint bytes. The trusted fingerprints and
/// journal identity must come from the independent custodian, never from the research directory.
/// </summary>
public sealed class VerifiedJournalAnchor
{
    private VerifiedJournalAnchor(ExperimentCheckpoint checkpoint) => Checkpoint = checkpoint;

    public ExperimentCheckpoint Checkpoint { get; }

    public static VerifiedJournalAnchor Verify(byte[] checkpointBytes, byte[] signature, string publicKeyPem,
        string trustedKeySha256, string trustedJournalId, string trustedCheckpointSha256)
    {
        ArgumentNullException.ThrowIfNull(checkpointBytes);
        ArgumentNullException.ThrowIfNull(signature);
        var checkpointHash = Convert.ToHexStringLower(SHA256.HashData(checkpointBytes));
        if (checkpointHash != ExperimentIdentity.CheckSha256(trustedCheckpointSha256))
            throw new InvalidDataException("Checkpoint is not the latest digest supplied by the independent custodian.");
        using var key = ECDsa.Create();
        if (publicKeyPem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            throw new ArgumentException("Only the custodian's public key may be supplied.");
        key.ImportFromPem(publicKeyPem);
        var parameters = key.ExportParameters(false);
        if (parameters.Curve.Oid.Value != "1.2.840.10045.3.1.7")
            throw new ArgumentException("Checkpoint signatures require ECDSA P-256.");
        var keyHash = Convert.ToHexStringLower(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
        if (keyHash != ExperimentIdentity.CheckSha256(trustedKeySha256))
            throw new InvalidDataException("Checkpoint key does not match the independently pinned public key.");
        if (!key.VerifyData(checkpointBytes, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new InvalidDataException("Invalid checkpoint signature.");

        var checkpoint = ExperimentIdentity.Read<ExperimentCheckpoint>(new UTF8Encoding(false, true).GetString(checkpointBytes));
        if (checkpoint.SchemaVersion != 1 || checkpoint.JournalId != ExperimentIdentity.CheckSha256(trustedJournalId)
            || checkpoint.ByteLength <= 0 || checkpoint.Registrations < 0 || checkpoint.Reservations < 0 || checkpoint.Completions < 0
            || checkpoint.Reservations > checkpoint.Registrations || checkpoint.Completions > checkpoint.Reservations)
            throw new InvalidDataException("Checkpoint schema, journal identity or counts are invalid.");
        checkpoint.Campaign.Validate();
        _ = ExperimentIdentity.CheckSha256(checkpoint.HeadSha256);
        _ = ExperimentIdentity.CheckSha256(checkpoint.ContentSha256);
        return new VerifiedJournalAnchor(checkpoint);
    }
}
