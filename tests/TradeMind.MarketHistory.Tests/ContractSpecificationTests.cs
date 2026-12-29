using TradeMind.MarketHistory.Application;
using TradeMind.MarketHistory.Domain;
using static TradeMind.MarketHistory.Tests.TestDatasets;

namespace TradeMind.MarketHistory.Tests;

public sealed class ContractSpecificationTests
{
    private static string FixtureJson => File.ReadAllText(FixturePath("XAUUSD_spec.json"));

    [Fact]
    public void ReadsTheSpecificationWrittenByThePythonExporter()
    {
        var specification = ContractSpecifications.Read(FixtureJson);

        Assert.Equal("XAUUSD", specification.Instrument);
        Assert.Equal("XAUUSD-VIP", specification.BrokerSymbol);
        Assert.Equal(0.01m, specification.Point);
        Assert.Equal(1m, specification.TickValue);
        Assert.Equal(100m, specification.ContractSize);
        Assert.Equal(0.01m, specification.VolumeMin);
        Assert.Equal(30, specification.StopsLevelPoints);
        Assert.Equal("USD", specification.AccountCurrency);
        Assert.Equal(["IOC", "RETURN"], specification.FillingModes);
    }

    [Fact]
    public void MapsTheRealContractToTheRiskEngineWithCosts()
    {
        var risk = ContractSpecifications.Read(FixtureJson).ToRiskSpecification(roundTripCommissionPerLot: 7m);

        Assert.Equal("XAUUSD", risk.Instrument.Symbol);
        Assert.Equal("USD", risk.QuoteCurrency.Value);
        Assert.Equal(0.01m, risk.TickSize);
        Assert.Equal(1m, risk.TickValue.Amount);
        Assert.Equal("USD", risk.TickValue.Currency.Value);
        Assert.Equal(0.01m, risk.MinimumQuantity);
        Assert.Equal(0.01m, risk.QuantityStep);
        Assert.Equal(50m, risk.MaximumQuantity);
        Assert.Equal(25m, risk.TradingCosts!.SpreadTicks);
        Assert.Equal(7m, risk.TradingCosts.CommissionPerQuantity.Amount);
    }

    [Fact]
    public void UsesTheGivenSpreadAndConvertsPointsToTicks()
    {
        var json = FixtureJson.Replace("\"tick_size\": \"0.01\"", "\"tick_size\": \"0.05\"", StringComparison.Ordinal);

        var risk = ContractSpecifications.Read(json).ToRiskSpecification(0m, spreadPoints: 60m);

        Assert.Equal(12m, risk.TradingCosts!.SpreadTicks);
    }

    [Fact]
    public void RejectsASpecificationFromARealAccount()
    {
        var json = FixtureJson.Replace("\"account\": \"demo\"", "\"account\": \"real\"", StringComparison.Ordinal);
        Assert.Equal("SOURCE_NOT_DEMO", Assert.Throws<MarketDatasetException>(() => ContractSpecifications.Read(json)).Code);
    }

    [Theory]
    [InlineData("\"tick_value\": \"1\"", "\"tick_value\": \"0\"")]
    [InlineData("\"volume_min\": \"0.01\"", "\"volume_min\": \"0\"")]
    [InlineData("\"point\": \"0.01\"", "\"point\": \"abc\"")]
    public void RejectsImpossibleValues(string original, string replacement)
    {
        var json = FixtureJson.Replace(original, replacement, StringComparison.Ordinal);
        Assert.Equal("SPECIFICATION_INVALID", Assert.Throws<MarketDatasetException>(() => ContractSpecifications.Read(json)).Code);
    }

    [Fact]
    public void RejectsANegativeCommission() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ContractSpecifications.Read(FixtureJson).ToRiskSpecification(-1m));

    [Fact]
    public void RefusesAZeroSpreadAsReadWhenTheMarketIsClosed()
    {
        // Real VT Markets demo export, 29 December 2026: current_spread_points was 0 for XAUUSD and BTCUSD.
        var json = FixtureJson.Replace("\"current_spread_points\": 25", "\"current_spread_points\": 0", StringComparison.Ordinal);
        var specification = ContractSpecifications.Read(json);

        Assert.Equal("SPREAD_REQUIRED", Assert.Throws<MarketDatasetException>(() => specification.ToRiskSpecification(7m)).Code);
        Assert.Equal("SPREAD_REQUIRED", Assert.Throws<MarketDatasetException>(() => specification.ToRiskSpecification(7m, spreadPoints: 0m)).Code);
        Assert.Equal(30m, specification.ToRiskSpecification(7m, spreadPoints: 30m).TradingCosts!.SpreadTicks);
    }

    [Fact]
    public void KeepsTheAccountCurrencyOfAnEuroDemoAccount()
    {
        var json = FixtureJson.Replace("\"account_currency\": \"USD\"", "\"account_currency\": \"EUR\"", StringComparison.Ordinal)
            .Replace("\"tick_value\": \"1\"", "\"tick_value\": \"0.9375673876559878\"", StringComparison.Ordinal);

        var risk = ContractSpecifications.Read(json).ToRiskSpecification(7m);

        Assert.Equal("EUR", risk.TickValue.Currency.Value);
        Assert.Equal(0.9375673876559878m, risk.TickValue.Amount);
        Assert.Equal("EUR", risk.TradingCosts!.CommissionPerQuantity.Currency.Value);
        Assert.Equal("USD", risk.QuoteCurrency.Value);
    }

    [Theory]
    [InlineData(0.5, 20)]
    [InlineData(0.95, 40)]
    [InlineData(1.0, 90)]
    public void MeasuresTheSpreadPercentileFromTheBars(decimal share, int expected)
    {
        var bars = Enumerable.Range(0, 20).Select(index => Bar(Start + (index * 60L)) with { Spread = index < 10 ? 10 : index < 19 ? 40 : 90 }).ToArray();
        bars[9] = bars[9] with { Spread = 20 };

        Assert.Equal(expected, ContractSpecifications.SpreadPercentile(bars, share));
    }
}
