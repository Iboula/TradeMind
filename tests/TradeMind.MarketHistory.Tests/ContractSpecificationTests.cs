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
}
