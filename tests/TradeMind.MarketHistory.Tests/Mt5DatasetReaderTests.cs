using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Domain;
using static TradeMind.MarketHistory.Tests.TestDatasets;

namespace TradeMind.MarketHistory.Tests;

public sealed class Mt5DatasetReaderTests
{
    [Fact]
    public void ReadsTheFilesWrittenByThePythonExporter()
    {
        var dataset = Mt5DatasetReader.ReadBars(FixturePath("XAUUSD_M1_20260105_20260106.manifest.json"));

        Assert.Equal("XAUUSD", dataset.Manifest.Instrument);
        Assert.Equal("M1", dataset.Manifest.Timeframe);
        Assert.Equal(0.01m, dataset.Manifest.Point);
        Assert.Equal(5, dataset.Bars.Count);
        Assert.Equal(new HistoricalBar(1767571200, 265010, 265100, 264995, 265037, 120, 20, 0), dataset.Bars[0]);
        Assert.Equal(1767571440, dataset.Bars[^1].Time);
    }

    [Fact]
    public void RejectsADataFileThatDoesNotMatchItsHash()
    {
        var data = Compress(Csv(Series(3)));
        var manifest = Manifest(data, 3);
        data[^5] ^= 0xFF;

        AssertRejected("HASH_MISMATCH", () => Mt5DatasetReader.ReadBars(manifest, data));
    }

    [Fact]
    public void RejectsDataThatDoesNotComeFromADemoAccount()
    {
        var data = Compress(Csv(Series(3)));
        AssertRejected("SOURCE_NOT_DEMO", () => Mt5DatasetReader.ReadBars(Manifest(data, 3, account: "real"), data));
    }

    [Theory]
    [InlineData("../XAUUSD.csv.gz")]
    [InlineData("sub/XAUUSD.csv.gz")]
    [InlineData("C:\\data\\XAUUSD.csv.gz")]
    public void RejectsADataFileOutsideTheManifestFolder(string file)
    {
        var data = Compress(Csv(Series(3)));
        AssertRejected("MANIFEST_INVALID", () => Mt5DatasetReader.ReadBars(Manifest(data, 3, file: file), data));
    }

    [Fact]
    public void RejectsARowCountDifferentFromTheManifest()
    {
        var data = Compress(Csv(Series(3)));
        AssertRejected("ROW_COUNT_MISMATCH", () => Mt5DatasetReader.ReadBars(Manifest(data, 4), data));
    }

    [Fact]
    public void RejectsUnexpectedColumns()
    {
        var data = Compress(Csv(Series(3), header: "time,open,high,low,close,volume,spread,real_volume"));
        AssertRejected("COLUMNS_MISMATCH", () => Mt5DatasetReader.ReadBars(Manifest(data, 3), data));
    }

    [Theory]
    [InlineData(265000, 265010, 265020, 265000, "BAR_INVALID")] // high below low
    [InlineData(265030, 265010, 264990, 265000, "BAR_INVALID")] // open above high
    [InlineData(0, 0, 0, 0, "BAR_INVALID")] // zero prices
    public void RejectsInconsistentBars(long open, long high, long low, long close, string code)
    {
        var bars = Series(3);
        bars[1] = new HistoricalBar(bars[1].Time, open, high, low, close, 1, 10, 0);
        var data = Compress(Csv(bars));
        AssertRejected(code, () => Mt5DatasetReader.ReadBars(Manifest(data, 3), data));
    }

    [Fact]
    public void RejectsANegativeSpread()
    {
        var bars = Series(2);
        bars[1] = bars[1] with { Spread = -1 };
        var data = Compress(Csv(bars));
        AssertRejected("BAR_INVALID", () => Mt5DatasetReader.ReadBars(Manifest(data, 2), data));
    }

    [Fact]
    public void RejectsTimesThatAreNotAlignedToTheTimeframe()
    {
        var bars = Series(2);
        bars[1] = bars[1] with { Time = bars[1].Time + 30 };
        var data = Compress(Csv(bars));
        AssertRejected("BAR_MISALIGNED", () => Mt5DatasetReader.ReadBars(Manifest(data, 2), data));
    }

    [Fact]
    public void RejectsDuplicateOrBackwardTimes()
    {
        var bars = Series(3);
        bars[2] = bars[2] with { Time = bars[1].Time };
        var data = Compress(Csv(bars));
        AssertRejected("BAR_ORDER", () => Mt5DatasetReader.ReadBars(Manifest(data, 3), data));
    }

    [Fact]
    public void AcceptsGapsBetweenBarsSuchAsWeekends()
    {
        var bars = new[] { Bar(Start), Bar(Start + (2 * 86400)) };
        var data = Compress(Csv(bars));

        Assert.Equal(2, Mt5DatasetReader.ReadBars(Manifest(data, 2), data).Bars.Count);
    }

    [Theory]
    [InlineData("bars", "H1", "TIMEFRAME_UNSUPPORTED")]
    [InlineData("ticks", "M1", "DATASET_UNSUPPORTED")]
    public void RejectsUnsupportedDatasets(string dataset, string timeframe, string code)
    {
        var data = Compress(Csv(Series(1)));
        AssertRejected(code, () => Mt5DatasetReader.ReadBars(Manifest(data, 1, timeframe: timeframe, dataset: dataset), data));
    }

    [Fact]
    public void RejectsDataThatIsNotGzip()
    {
        var data = "time,open\n"u8.ToArray();
        AssertRejected("DATA_FILE_INVALID", () => Mt5DatasetReader.ReadBars(Manifest(data, 0), data));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"schema_version\": 1}")]
    public void RejectsAnInvalidManifest(string json) =>
        AssertRejected("MANIFEST_INVALID", () => Mt5DatasetReader.ReadManifest(json));

    [Fact]
    public void RejectsAMissingDataFile()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var manifestPath = Path.Combine(folder.FullName, "XAUUSD.manifest.json");
            File.Copy(FixturePath("XAUUSD_M1_20260105_20260106.manifest.json"), manifestPath);
            AssertRejected("DATA_FILE_MISSING", () => Mt5DatasetReader.ReadBars(manifestPath));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void AssertRejected(string code, Action action)
    {
        var exception = Assert.Throws<MarketDatasetException>(action);
        Assert.Equal(code, exception.Code);
    }
}
