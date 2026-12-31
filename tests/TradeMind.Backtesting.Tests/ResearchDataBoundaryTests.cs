using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Tests;

public sealed class ResearchDataBoundaryTests
{
    [Fact]
    public void AManifestEndingAtTheExclusiveBoundaryIsAccepted()
    {
        var dataset = BacktestTestData.Dataset(BacktestTestData.Flat(2, ResearchDataBoundary.ReservedFrom - 120));
        ResearchDataBoundary.ValidateManifest(dataset.Manifest);
    }

    [Fact]
    public void MixedManifestIsRefusedBeforeOpeningEvenAMissingPayload()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = WriteManifest(directory.FullName, ResearchDataBoundary.ReservedFrom + 60, null);
            var error = Assert.Throws<MarketDatasetException>(() => ResearchDataBoundary.ReadBars(path));
            Assert.Equal("RESERVED_PERIOD", error.Code);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void PayloadCannotHideARowAtTheReservedBoundary()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = WriteManifest(directory.FullName, ResearchDataBoundary.ReservedFrom, ResearchDataBoundary.ReservedFrom);
            var error = Assert.Throws<MarketDatasetException>(() => ResearchDataBoundary.ReadBars(path));
            Assert.Equal("RESEARCH_RANGE_MISMATCH", error.Code);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ResearchOnlyPayloadIsAccepted()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = WriteManifest(directory.FullName, ResearchDataBoundary.ReservedFrom, ResearchDataBoundary.ReservedFrom - 60);
            Assert.Single(ResearchDataBoundary.ReadBars(path).Bars);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ExternalDataAtTheBoundaryIsRejected()
    {
        ResearchDataBoundary.ValidateExternalTimes([ResearchDataBoundary.ReservedFrom - 1]);
        Assert.Equal("RESERVED_PERIOD", Assert.Throws<MarketDatasetException>(() =>
            ResearchDataBoundary.ValidateExternalTimes([ResearchDataBoundary.ReservedFrom])).Code);
    }

    [Theory]
    [InlineData("holdout")]
    [InlineData("forward")]
    public async Task ProtectedCommandsAreLockedBeforeReadingManifest(string command)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "invalid.manifest.json");
            File.WriteAllText(path, "not a manifest");
            // If the command reads the manifest it gets exit 2 (dataset rejected), not 1.
            Assert.Equal(1, await TradeMind.Backtesting.Cli.Program.Main([command, "--bars", path, "--spec", "unused.json"]));
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("validate", "16", "200")]
    [InlineData("validate", "0", "999")]
    [InlineData("validate", "1.5", "999")]
    [InlineData("confirm", "16", "999")]
    public async Task InvalidFamilyProtocolRefusedBeforeDataRead(string command, string size, string runs)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "invalid.manifest.json");
            File.WriteAllText(path, "not a manifest");
            Assert.Equal(1, await TradeMind.Backtesting.Cli.Program.Main([command, "--bars", path, "--spec", "unused.json",
                "--research-family-size", size, "--random-runs", runs]));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task ValidFamilyProtocolReachesManifestValidation()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "invalid.manifest.json");
            File.WriteAllText(path, "not a manifest");
            Assert.Equal(2, await TradeMind.Backtesting.Cli.Program.Main(["validate", "--bars", path, "--spec", "unused.json",
                "--research-family-size", "16", "--random-runs", "999"]));
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("confirm")]
    [InlineData("robustness")]
    public async Task KronosCannotEnterConfirmationOrRegistrationEvidence(string command)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "invalid.manifest.json");
            File.WriteAllText(path, "not a manifest");
            Assert.Equal(1, await TradeMind.Backtesting.Cli.Program.Main([command, "--bars", path, "--spec", "unused.json",
                "--strategy", "kronos", "--kronos", "legacy.csv"]));
        }
        finally { directory.Delete(true); }
    }

    private static string WriteManifest(string directory, long end, long? rowTime)
    {
        var hash = new string('0', 64);
        if (rowTime is { } time)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true))
            {
                var csv = Encoding.UTF8.GetBytes($"time,open,high,low,close,tick_volume,spread,real_volume\n{time},100,101,99,100,10,1,0\n");
                gzip.Write(csv);
            }
            var bytes = buffer.ToArray();
            File.WriteAllBytes(Path.Combine(directory, "test.csv.gz"), bytes);
            hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        }

        var manifest = new
        {
            schema_version = 1, dataset = "bars", instrument = "XAUUSD", broker_symbol = "XAUUSD",
            timeframe = "M1",
            requested_from = DateTimeOffset.FromUnixTimeSeconds(ResearchDataBoundary.ReservedFrom - 120),
            requested_to = DateTimeOffset.FromUnixTimeSeconds(end),
            rows = 1, columns = new[] { "time", "open", "high", "low", "close", "tick_volume", "spread", "real_volume" },
            file = "test.csv.gz", sha256 = hash, point = "0.01", price_unit = "points", time_basis = "broker_server_time",
            source = new { server = "Demo", account = "demo" }
        };
        var path = Path.Combine(directory, "test.manifest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest));
        return path;
    }
}
