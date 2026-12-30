using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Application;

/// <summary>
/// Reads a bar dataset exported by the MT5 data service and refuses anything it cannot verify:
/// hash, row count, columns, demo source, units, bar consistency and time order (spec 007 part 2).
/// </summary>
public static class Mt5DatasetReader
{
    public const int SupportedSchemaVersion = 1;
    public static readonly IReadOnlyList<string> BarColumns = ["time", "open", "high", "low", "close", "tick_volume", "spread", "real_volume"];

    public static MarketDatasetManifest ReadManifest(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var source = root.GetProperty("source");
            return new MarketDatasetManifest(
                root.GetProperty("schema_version").GetInt32(),
                root.GetProperty("dataset").GetString() ?? string.Empty,
                root.GetProperty("instrument").GetString() ?? string.Empty,
                root.GetProperty("broker_symbol").GetString() ?? string.Empty,
                root.TryGetProperty("timeframe", out var timeframe) && timeframe.ValueKind == JsonValueKind.String ? timeframe.GetString() : null,
                DateTimeOffset.Parse(root.GetProperty("requested_from").GetString()!, CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(root.GetProperty("requested_to").GetString()!, CultureInfo.InvariantCulture),
                root.GetProperty("rows").GetInt32(),
                root.GetProperty("columns").EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray(),
                root.GetProperty("file").GetString() ?? string.Empty,
                root.GetProperty("sha256").GetString() ?? string.Empty,
                decimal.Parse(root.GetProperty("point").GetString()!, NumberStyles.Number, CultureInfo.InvariantCulture),
                root.GetProperty("price_unit").GetString() ?? string.Empty,
                root.GetProperty("time_basis").GetString() ?? string.Empty,
                source.GetProperty("server").GetString() ?? string.Empty,
                source.GetProperty("account").GetString() ?? string.Empty);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
        {
            throw new MarketDatasetException("MANIFEST_INVALID", "The manifest is not a valid MT5 dataset manifest.");
        }
    }

    public static HistoricalBarDataset ReadBars(string manifestPath, Action<MarketDatasetManifest>? beforePayload = null, Action<byte[], byte[]>? captureVerifiedBytes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        var manifestBytes = File.ReadAllBytes(manifestPath);
        using var manifestReader = new StreamReader(new MemoryStream(manifestBytes), Encoding.UTF8);
        var manifest = ReadManifest(manifestReader.ReadToEnd());
        var directory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        ValidateManifest(manifest);
        beforePayload?.Invoke(manifest);
        var dataPath = Path.Combine(directory, manifest.File);
        if (!File.Exists(dataPath)) throw new MarketDatasetException("DATA_FILE_MISSING", $"The data file '{manifest.File}' is missing next to the manifest.");
        var payload = File.ReadAllBytes(dataPath);
        var dataset = ReadBars(manifest, payload);
        captureVerifiedBytes?.Invoke(manifestBytes, payload);
        return dataset;
    }

    public static HistoricalBarDataset ReadBars(MarketDatasetManifest manifest, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(data);
        ValidateManifest(manifest);
        var hash = Convert.ToHexStringLower(SHA256.HashData(data));
        if (!string.Equals(hash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new MarketDatasetException("HASH_MISMATCH", "The data file does not match the SHA-256 recorded in its manifest.");

        string[] lines;
        try
        {
            using var input = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            using var reader = new StreamReader(input, Encoding.UTF8);
            lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (InvalidDataException)
        {
            throw new MarketDatasetException("DATA_FILE_INVALID", "The data file is not a gzip CSV.");
        }

        if (lines.Length == 0 || !lines[0].TrimEnd('\r').Split(',').SequenceEqual(BarColumns))
            throw new MarketDatasetException("COLUMNS_MISMATCH", "The data file columns are not the expected bar columns.");
        if (lines.Length - 1 != manifest.Rows)
            throw new MarketDatasetException("ROW_COUNT_MISMATCH", "The data file row count differs from its manifest.");

        var step = HistoricalTimeframes.Seconds[manifest.Timeframe!];
        var bars = new HistoricalBar[manifest.Rows];
        long? previous = null;
        for (var index = 1; index < lines.Length; index++)
        {
            var bar = ParseBar(lines[index], index + 1);
            var problem = bar.Validate();
            if (problem is not null) throw new MarketDatasetException("BAR_INVALID", $"Line {index + 1}: {problem}.");
            if (bar.Time % step != 0) throw new MarketDatasetException("BAR_MISALIGNED", $"Line {index + 1}: time is not aligned to {manifest.Timeframe}.");
            if (previous is { } last && bar.Time <= last) throw new MarketDatasetException("BAR_ORDER", $"Line {index + 1}: times must be strictly increasing.");
            previous = bar.Time;
            bars[index - 1] = bar;
        }

        return new HistoricalBarDataset(manifest, bars);
    }

    private static void ValidateManifest(MarketDatasetManifest manifest)
    {
        if (manifest.SchemaVersion != SupportedSchemaVersion) throw new MarketDatasetException("SCHEMA_UNSUPPORTED", $"Manifest schema version {manifest.SchemaVersion} is not supported.");
        if (manifest.Dataset != "bars") throw new MarketDatasetException("DATASET_UNSUPPORTED", $"Dataset '{manifest.Dataset}' is not a bar dataset.");
        if (manifest.Timeframe is null || !HistoricalTimeframes.Seconds.ContainsKey(manifest.Timeframe)) throw new MarketDatasetException("TIMEFRAME_UNSUPPORTED", "Only M1 and M5 bars are supported.");
        if (manifest.SourceAccount != "demo") throw new MarketDatasetException("SOURCE_NOT_DEMO", "Only datasets exported from a demo account are accepted.");
        if (manifest.PriceUnit != "points" || manifest.Point <= 0) throw new MarketDatasetException("UNITS_UNSUPPORTED", "Prices must be integer points with a positive point size.");
        if (manifest.TimeBasis != "broker_server_time") throw new MarketDatasetException("TIME_BASIS_UNSUPPORTED", "The time basis must be broker server time.");
        if (string.IsNullOrWhiteSpace(manifest.Instrument) || manifest.Instrument.Length > 32) throw new MarketDatasetException("MANIFEST_INVALID", "The instrument is missing or too long.");
        if (string.IsNullOrWhiteSpace(manifest.File) || manifest.File.Contains('/') || manifest.File.Contains('\\') || manifest.File.Contains("..", StringComparison.Ordinal))
            throw new MarketDatasetException("MANIFEST_INVALID", "The data file name must be a plain file name next to the manifest.");
        if (manifest.Sha256.Length != 64) throw new MarketDatasetException("MANIFEST_INVALID", "The SHA-256 must have 64 hexadecimal characters.");
        if (!manifest.Columns.SequenceEqual(BarColumns)) throw new MarketDatasetException("COLUMNS_MISMATCH", "The manifest columns are not the expected bar columns.");
    }

    private static HistoricalBar ParseBar(string line, int lineNumber)
    {
        var fields = line.TrimEnd('\r').Split(',');
        if (fields.Length != BarColumns.Count) throw new MarketDatasetException("BAR_INVALID", $"Line {lineNumber}: expected {BarColumns.Count} fields.");
        try
        {
            long Field(int index) => long.Parse(fields[index], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            return new HistoricalBar(Field(0), Field(1), Field(2), Field(3), Field(4), Field(5), checked((int)Field(6)), Field(7));
        }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        {
            throw new MarketDatasetException("BAR_INVALID", $"Line {lineNumber}: fields must be integers.");
        }
    }
}
