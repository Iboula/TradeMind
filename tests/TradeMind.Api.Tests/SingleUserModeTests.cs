using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using TradeMind.Api.Authentication;
using TradeMind.Identity.Domain.Permissions;

namespace TradeMind.Api.Tests;

// Spec 006: local single-user mode, one actor, one tenant, a local API key, no JWT and no identity database.
public sealed class SingleUserModeTests
{
    private const string LocalKey = "local-key-for-tests-0123456789abcdef";
    private static readonly object MarketContextRequest = new { schemaVersion = 1, userId = "user", sessionId = "session", instrument = "EURUSD", timeframe = "M15" };

    [Fact]
    public async Task Request_without_the_local_key_returns_401()
    {
        using var factory = new SingleUserApiFactory(LocalKey);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/market-context/build", MarketContextRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Request_with_a_wrong_key_returns_401()
    {
        using var factory = new SingleUserApiFactory(LocalKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(IdentityAuthenticationDefaults.ApiKeyHeader, "wrong-key-wrong-key-wrong-key-wrong");

        var response = await client.PostAsJsonAsync("/api/v1/market-context/build", MarketContextRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Local_key_authenticates_the_single_actor_and_tenant()
    {
        using var factory = new SingleUserApiFactory(LocalKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(IdentityAuthenticationDefaults.ApiKeyHeader, LocalKey);

        var response = await client.PostAsJsonAsync("/api/v1/market-context/build", MarketContextRequest);
        var me = await client.GetStringAsync("/api/v1/identity/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("local", response.Headers.GetValues("X-TradeMind-Tenant-ID").Single());
        Assert.Contains("local-trader", me, StringComparison.Ordinal);
        Assert.DoesNotContain(LocalKey, me, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_tenant_cannot_be_selected()
    {
        using var factory = new SingleUserApiFactory(LocalKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(IdentityAuthenticationDefaults.ApiKeyHeader, LocalKey);
        client.DefaultRequestHeaders.Add("X-TradeMind-Tenant-ID", "someone-else");

        var response = await client.PostAsJsonAsync("/api/v1/market-context/build", MarketContextRequest);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SingleUser_profile_file_enables_the_mode()
    {
        using var factory = new SingleUserApiFactory(LocalKey, environment: "SingleUser", configureMode: false);
        using var anonymous = factory.CreateClient();
        using var local = factory.CreateClient();
        local.DefaultRequestHeaders.Add(IdentityAuthenticationDefaults.ApiKeyHeader, LocalKey);

        var refused = await anonymous.PostAsJsonAsync("/api/v1/market-context/build", MarketContextRequest);
        var accepted = await local.PostAsJsonAsync("/api/v1/market-context/build", MarketContextRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public void Single_user_never_gets_live_execution_or_api_key_administration()
    {
        var permissions = SingleUserCredential.Permissions.Select(permission => permission.Value).ToArray();

        Assert.DoesNotContain(TradeMindPermissions.BrokersExecuteLive, permissions);
        Assert.DoesNotContain(permissions, value => value.StartsWith("TradeMind.ApiKeys.", StringComparison.Ordinal));
        Assert.Contains(TradeMindPermissions.BrokersExecuteDemo, permissions);
        Assert.Contains("TradeMind.Risk.Evaluate", permissions);
    }

    [Theory]
    [InlineData("too-short", "Test", true)]
    [InlineData(null, "Test", true)]
    [InlineData(LocalKey, "Production", true)]
    [InlineData(LocalKey, "Test", false)]
    public void Unsafe_configuration_stops_the_startup(string? key, string environment, bool identityEnabled)
    {
        using var factory = new SingleUserApiFactory(key, environment, identityEnabled: identityEnabled);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var messages = string.Join(" | ", Unwrap(exception).Select(item => item.Message));
        Assert.Contains("ingle-user mode", messages, StringComparison.Ordinal);
    }

    private static IEnumerable<Exception> Unwrap(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    [Fact]
    public void Credential_compares_the_key_without_storing_it()
    {
        var credential = new SingleUserCredential(LocalKey);

        Assert.True(credential.Matches(LocalKey));
        Assert.True(credential.Matches($" {LocalKey} "));
        Assert.False(credential.Matches(LocalKey + "x"));
    }
}

internal sealed class SingleUserApiFactory(string? localKey, string environment = "Test", bool identityEnabled = true, bool configureMode = true) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        var settings = new Dictionary<string, string?>
        {
            ["TradeMind:Api:Security:EnableHttpsRedirection"] = "false",
            ["TradeMind:Identity:RateLimiting:Enabled"] = "false",
            ["ConnectionStrings:KnowledgeHub"] = string.Empty,
            ["ConnectionStrings:MarketConnectors"] = string.Empty,
            ["ConnectionStrings:Identity"] = string.Empty,
            ["TRADEMIND_LOCAL_API_KEY"] = localKey
        };
        if (configureMode)
        {
            settings["TradeMind:Identity:Enabled"] = identityEnabled ? "true" : "false";
            settings["TradeMind:Identity:Jwt:Enabled"] = "false";
            settings["TradeMind:Identity:SingleUser:Enabled"] = "true";
        }

        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
    }
}
