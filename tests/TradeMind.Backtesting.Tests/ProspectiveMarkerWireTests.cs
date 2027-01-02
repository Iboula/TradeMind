using System.Text.Json.Nodes;
using TradeMind.Backtesting.Application.Validation;

namespace TradeMind.Backtesting.Tests;

public sealed class ProspectiveMarkerWireTests
{
    [Fact]
    public void SerializedDraftMatchesSharedSyntheticFixture()
    {
        var draft = new ProspectiveMarkerDraft([
            new("XAUUSD", "time-of-day", 60, 33, [new(1799626500, 1)], 2, 1),
            new("BTCUSD", "rsi2-pullback", 240, 1894, [new(1799627400, -1)], 1, 0)
        ]);
        using var stream = typeof(ProspectiveMarkerWireTests).Assembly
            .GetManifestResourceStream("ProspectiveMarkerWireFixture.json")
            ?? throw new InvalidOperationException("Shared wire fixture missing.");
        var expected = JsonNode.Parse(stream);
        var actual = JsonNode.Parse(ProspectiveMarkerWire.SerializeDraft(draft));
        Assert.True(JsonNode.DeepEquals(expected, actual));
    }

    [Fact]
    public void EmptyExtractionKeepsResearchOnlyEnvelope()
    {
        var draft = ProspectiveDirectionMarkers.Extract([], 0.01m, [], 0.01m);
        var bytes = ProspectiveMarkerWire.SerializeDraft(draft);
        var doc = JsonNode.Parse(bytes)?.AsObject()
            ?? throw new InvalidOperationException("Missing draft envelope.");
        Assert.Equal("prospective-causal-marker-draft-v1", doc["protocol"]!.GetValue<string>());
        Assert.True(doc["research_only"]!.GetValue<bool>());
        foreach (var key in new[] { "coverage_verified", "independent_causality_verified",
            "registration_verified", "fixed_end_verified", "evaluation_authorized", "execution_authorized" })
            Assert.False(doc[key]!.GetValue<bool>());
        Assert.All(doc["markets"]!.AsArray(), market =>
        {
            Assert.Empty(market!["markers"]!.AsArray());
            Assert.Equal(0, market!["signals"]!.GetValue<int>());
        });
    }
}
