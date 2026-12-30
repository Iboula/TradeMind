using System.Text.Json;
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
            }
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidOperationException or JsonException or FormatException or UnauthorizedAccessException or InvalidDataException or TradeMind.MarketHistory.Domain.MarketDatasetException)
        {
            Console.Error.WriteLine($"EXPERIMENT REFUSED: {exception.Message}");
            return 1;
        }
    }
}
