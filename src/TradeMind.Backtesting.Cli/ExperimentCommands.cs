using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using TradeMind.Backtesting.Application.Validation;

namespace TradeMind.Backtesting.Cli;

internal static class ExperimentCommands
{
    public static int Run(string[] args)
    {
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 1; index < args.Length; index += 2)
            {
                if (index + 1 >= args.Length || !args[index].StartsWith("--", StringComparison.Ordinal)
                    || !options.TryAdd(args[index], args[index + 1]))
                    throw new ArgumentException("Invalid or duplicate experiment option.");
            }
            var command = args[0];
            var expected = command switch
            {
                "experiment-init" => new[] { "--journal", "--campaign" },
                "experiment-register" => new[] { "--journal", "--definition", "--evidence" },
                "experiment-status" => new[] { "--journal" },
                "experiment-checkpoint" => new[] { "--journal", "--out" },
                "experiment-verify-anchor" => new[] { "--journal", "--checkpoint", "--signature", "--public-key", "--trusted-key-sha256", "--trusted-journal-id", "--trusted-checkpoint-sha256" },
                _ => throw new ArgumentException("Unknown experiment command.")
            };
            if (options.Count != expected.Length || !expected.All(options.ContainsKey))
                throw new ArgumentException($"Required options: {string.Join(" ", expected)}.");

            var journal = new ExperimentJournal(options["--journal"]);
            switch (command)
            {
                case "experiment-init":
                    journal.Initialize(ExperimentIdentity.Read<ExperimentCampaign>(File.ReadAllText(options["--campaign"])));
                    Console.WriteLine("Future campaign initialized. No market data read.");
                    break;
                case "experiment-register":
                    var requested = ExperimentIdentity.Read<ExperimentDefinition>(File.ReadAllText(options["--definition"]));
                    var verified = ResearchEvidenceBundle.Verify(options["--evidence"], requested);
                    var registered = journal.Register(verified);
                    Console.WriteLine($"Registered {registered.Id}. Research evidence verified; no protected evaluation.");
                    break;
                case "experiment-status":
                    Console.WriteLine(ExperimentIdentity.Serialize(journal.Read()));
                    break;
                case "experiment-checkpoint":
                    var checkpoint = journal.Checkpoint();
                    var bytes = Encoding.UTF8.GetBytes(ExperimentIdentity.Serialize(checkpoint));
                    using (var output = new FileStream(options["--out"], FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        output.Write(bytes);
                        output.Flush(flushToDisk: true);
                    }
                    Console.WriteLine($"Journal ID: {checkpoint.JournalId}");
                    Console.WriteLine($"Checkpoint SHA-256: {Convert.ToHexStringLower(SHA256.HashData(bytes))}");
                    Console.WriteLine("Unsigned checkpoint exported for independent custody. No evaluation authorized.");
                    break;
                case "experiment-verify-anchor":
                    var anchor = VerifiedJournalAnchor.Verify(File.ReadAllBytes(options["--checkpoint"]),
                        File.ReadAllBytes(options["--signature"]), File.ReadAllText(options["--public-key"]),
                        options["--trusted-key-sha256"], options["--trusted-journal-id"], options["--trusted-checkpoint-sha256"]);
                    journal.VerifyAnchor(anchor);
                    Console.WriteLine("Signed checkpoint matches the current journal exactly. No evaluation authorized.");
                    break;
            }
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidOperationException or JsonException or FormatException or UnauthorizedAccessException or InvalidDataException or CryptographicException or TradeMind.MarketHistory.Domain.MarketDatasetException)
        {
            Console.Error.WriteLine($"EXPERIMENT REFUSED: {exception.Message}");
            return 1;
        }
    }
}
