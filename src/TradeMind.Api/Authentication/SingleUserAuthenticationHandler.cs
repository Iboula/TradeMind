using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using TradeMind.Identity.Application;
using TradeMind.Identity.Domain.Actors;
using TradeMind.Identity.Domain.Organizations;
using TradeMind.Identity.Domain.Permissions;
using TradeMind.Identity.Domain.Tenancy;
using TradeMind.Observability.Abstractions;

namespace TradeMind.Api.Authentication;

public sealed class SingleUserAuthenticationOptions : AuthenticationSchemeOptions;

/// <summary>Holds only the SHA-256 of the local API key, never the key itself.</summary>
public sealed class SingleUserCredential
{
    private readonly byte[] keyHash;

    public SingleUserCredential(string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        keyHash = SHA256.HashData(Encoding.UTF8.GetBytes(apiKey.Trim()));
    }

    public bool Matches(string candidate) =>
        CryptographicOperations.FixedTimeEquals(keyHash, SHA256.HashData(Encoding.UTF8.GetBytes(candidate.Trim())));

    /// <summary>Every permission except live execution and the API key administration that needs the identity database.</summary>
    public static IReadOnlyList<Permission> Permissions { get; } = TradeMindPermissions.All
        .Where(permission => permission.Value != TradeMindPermissions.BrokersExecuteLive
            && !permission.Value.StartsWith("TradeMind.ApiKeys.", StringComparison.Ordinal))
        .ToArray();
}

#pragma warning disable CS0618
public sealed class SingleUserAuthenticationHandler(
    IOptionsMonitor<SingleUserAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    TimeProvider timeProvider,
    SingleUserCredential credential,
    IOptions<IdentityOptions> identityOptions,
    ITradeMindMetrics metrics) : AuthenticationHandler<SingleUserAuthenticationOptions>(options, logger, encoder, new TimeProviderSystemClock(timeProvider))
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = identityOptions.Value;
        if (!Request.Headers.TryGetValue(identity.ApiKeys.HeaderName, out var values) || string.IsNullOrWhiteSpace(values.SingleOrDefault()))
            return Task.FromResult(AuthenticateResult.NoResult());
        metrics.IncrementCounter(TelemetryMetricNames.AuthenticationAttempts, 1, new MetricDimensions(AuthenticationMethod: "single_user"));
        if (!credential.Matches(values.Single()!))
        {
            metrics.IncrementCounter(TelemetryMetricNames.AuthenticationFailures, 1, new MetricDimensions(AuthenticationMethod: "single_user", Outcome: "Rejected"));
            return Task.FromResult(AuthenticateResult.Fail("Invalid credentials."));
        }

        var singleUser = identity.SingleUser;
        var now = timeProvider.GetUtcNow();
        var actor = new ActorIdentity(singleUser.ActorId, ActorType.HumanUser, new TradeMind.Identity.Domain.Users.UserId(singleUser.ActorId), null,
            new OrganizationId(singleUser.OrganizationId), new TenantId(singleUser.TenantId), singleUser.DisplayName, "single_user", [],
            new PermissionSet(SingleUserCredential.Permissions), null, now, now.AddHours(1), true);
        Context.Items[IdentityHttpContextKeys.Actor] = actor;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, actor.ActorId),
            new("sub", actor.ActorId),
            new("organization_id", singleUser.OrganizationId),
            new("tenant_id", singleUser.TenantId),
            new("tm_actor_type", actor.ActorType.ToString())
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityAuthenticationDefaults.PolicyScheme));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, IdentityAuthenticationDefaults.PolicyScheme)));
    }

    private sealed class TimeProviderSystemClock(TimeProvider timeProvider) : ISystemClock
    {
        public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
    }
}
#pragma warning restore CS0618
