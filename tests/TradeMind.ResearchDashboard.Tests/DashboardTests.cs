using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using TradeMind.ResearchDashboard;
using Xunit;

namespace TradeMind.ResearchDashboard.Tests;

public sealed class DashboardTests
{
    [Fact]
    public void SnapshotUsesFrozenDraft()
    {
        var snapshot = ResearchSnapshot.LoadDraft();
        Assert.Equal("2027-01-11", snapshot.StartServerDay);
        Assert.Equal("2027-07-12", snapshot.EndExclusiveServerDay);
        Assert.Equal(20, snapshot.MinimumActiveWeeks);
        Assert.Equal(100, snapshot.MinimumObservations);
        Assert.Collection(snapshot.Hypotheses,
            item => Assert.Equal(new Hypothesis("XAUUSD", "time-of-day", 60), item),
            item => Assert.Equal(new Hypothesis("BTCUSD", "rsi2-pullback", 240), item));
    }

    [Fact]
    public async Task HomeShowsDraftAndLockedGate()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/"));
        Assert.Contains("G3 verrouillé", html);
        Assert.Contains("non enregistré", html);
        Assert.Contains("XAUUSD", html);
        Assert.Contains("BTCUSD", html);
        Assert.Contains("2027-01-11", html);
        Assert.DoesNotContain("<form", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/orders")]
    [InlineData("/api/agents")]
    [InlineData("/api/market")]
    public async Task OperationalEndpointsDoNotExist(string route)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var post = await client.PostAsync(route, new StringContent(""));
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }
}
