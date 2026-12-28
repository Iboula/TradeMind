using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Tests;

/// <summary>Builds bar datasets in the exporter's format (gzip CSV + manifest with SHA-256).</summary>
public static class TestDatasets
{
    public const long Start = 1767571200; // 2026-01-05T00:00:00 server time

    public static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static HistoricalBar Bar(long time, long close = 265000) => new(time, close, close + 10, close - 10, close, 100, 20, 0);

    public static HistoricalBar[] Series(int count, long start = Start, long close = 265000) =>
        Enumerable.Range(0, count).Select(index => Bar(start + (index * 60L), close + index)).ToArray();

    public static byte[] Compress(string csv)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(csv);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return output.ToArray();
    }

    public static string Csv(IEnumerable<HistoricalBar> bars, string? header = null)
    {
        var builder = new StringBuilder((header ?? string.Join(',', Mt5DatasetReader.BarColumns)) + "\n");
        foreach (var bar in bars)
            builder.Append(FormattableString.Invariant($"{bar.Time},{bar.Open},{bar.High},{bar.Low},{bar.Close},{bar.TickVolume},{bar.Spread},{bar.RealVolume}\n"));
        return builder.ToString();
    }

    public static MarketDatasetManifest Manifest(byte[] data, int rows, string account = "demo", string file = "XAUUSD_M1.csv.gz", string timeframe = "M1", string dataset = "bars") =>
        new(1, dataset, "XAUUSD", "XAUUSD-VIP", timeframe,
            DateTimeOffset.FromUnixTimeSeconds(Start), DateTimeOffset.FromUnixTimeSeconds(Start + 86400),
            rows, Mt5DatasetReader.BarColumns, file, Convert.ToHexStringLower(SHA256.HashData(data)),
            0.01m, "points", "broker_server_time", "Broker-Demo", account);

    public static HistoricalBarDataset Dataset(IReadOnlyList<HistoricalBar> bars)
    {
        var data = Compress(Csv(bars));
        return Mt5DatasetReader.ReadBars(Manifest(data, bars.Count), data);
    }
}
