using System.Globalization;
using System.Text.Json;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.Market.Abstractions;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.MarketHistory.Application;

public static class ContractSpecifications
{
    /// <summary>Reads a `&lt;INSTRUMENT&gt;_spec.json` file written by the MT5 data service.</summary>
    public static ContractSpecification Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.GetProperty("schema_version").GetInt32() != Mt5DatasetReader.SupportedSchemaVersion)
                throw new MarketDatasetException("SCHEMA_UNSUPPORTED", "The specification schema version is not supported.");
            if (root.GetProperty("source").GetProperty("account").GetString() != "demo")
                throw new MarketDatasetException("SOURCE_NOT_DEMO", "Only specifications read from a demo account are accepted.");
            var spec = root.GetProperty("specification");
            decimal Number(string name) => decimal.Parse(spec.GetProperty(name).GetString()!, NumberStyles.Number, CultureInfo.InvariantCulture);
            string Text(string name) => spec.GetProperty(name).GetString() ?? string.Empty;
            var specification = new ContractSpecification(
                Text("instrument"), Text("broker_symbol"), spec.GetProperty("digits").GetInt32(),
                Number("point"), Number("tick_size"), Number("tick_value"), Number("contract_size"),
                Number("volume_min"), Number("volume_step"), Number("volume_max"),
                spec.GetProperty("stops_level_points").GetInt32(), spec.GetProperty("freeze_level_points").GetInt32(),
                spec.GetProperty("filling_modes").EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray(),
                Text("profit_currency"), Text("margin_currency"), Text("account_currency"),
                spec.GetProperty("current_spread_points").GetInt32(), spec.GetProperty("spread_is_floating").GetBoolean(),
                Number("swap_long"), Number("swap_short"));
            if (specification.Point <= 0 || specification.TickSize <= 0 || specification.TickValue <= 0 || specification.VolumeMin <= 0 || specification.VolumeStep <= 0 || specification.VolumeMax < specification.VolumeMin)
                throw new MarketDatasetException("SPECIFICATION_INVALID", "Point, tick size, tick value and volumes must be positive and consistent.");
            return specification;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
        {
            throw new MarketDatasetException("SPECIFICATION_INVALID", "The file is not a valid MT5 contract specification.");
        }
    }

    /// <summary>
    /// Builds the risk engine's instrument specification from the real contract. The commission is not
    /// exposed by MT5, so it must be given. The spread defaults to the spread read with the specification;
    /// it should be the widest spread expected (see <see cref="SpreadPercentile"/>). A zero spread is
    /// refused: MT5 reports 0 when the market is closed, and a zero cost would make positions too large.
    /// </summary>
    public static InstrumentRiskSpecification ToRiskSpecification(this ContractSpecification specification, decimal roundTripCommissionPerLot, decimal? spreadPoints = null)
    {
        ArgumentNullException.ThrowIfNull(specification);
        if (roundTripCommissionPerLot < 0) throw new ArgumentOutOfRangeException(nameof(roundTripCommissionPerLot));
        var accountCurrency = new CurrencyCode(specification.AccountCurrency);
        var points = spreadPoints ?? specification.CurrentSpreadPoints;
        if (points < 0) throw new ArgumentOutOfRangeException(nameof(spreadPoints));
        if (points == 0)
            throw new MarketDatasetException("SPREAD_REQUIRED", "The spread is 0 (MT5 reports 0 when the market is closed). Give the widest expected spread in points, for example the 95th percentile of the exported bars.");
        var spreadTicks = points * specification.Point / specification.TickSize;
        return new InstrumentRiskSpecification(
            new Instrument(specification.Instrument),
            new CurrencyCode(specification.ProfitCurrency),
            specification.TickSize,
            new Money(specification.TickValue, accountCurrency),
            specification.VolumeStep,
            specification.VolumeMin,
            specification.VolumeMax,
            exposurePerQuantity: null,
            tradingCosts: new InstrumentTradingCosts(spreadTicks, new Money(roundTripCommissionPerLot, accountCurrency)));
    }

    /// <summary>
    /// Spread in points that the given share of bars does not exceed (nearest-rank method), for example
    /// 0.95 for the 95th percentile of the spreads observed in an export.
    /// </summary>
    public static int SpreadPercentile(IReadOnlyList<HistoricalBar> bars, decimal share)
    {
        ArgumentNullException.ThrowIfNull(bars);
        if (bars.Count == 0) throw new ArgumentException("At least one bar is required.", nameof(bars));
        if (share <= 0 || share > 1) throw new ArgumentOutOfRangeException(nameof(share));
        var spreads = bars.Select(bar => bar.Spread).Order().ToArray();
        var rank = (int)Math.Ceiling(share * spreads.Length);
        return spreads[Math.Max(rank, 1) - 1];
    }
}
