using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Options;
using TradeMind.Api.Authorization;
using TradeMind.Identity.Application;
using TradeMind.Identity.Application.Abstractions;
using TradeMind.Identity.Domain.Permissions;
using TradeMind.Identity.Infrastructure;
using TradeMind.Identity.Infrastructure.Authentication.Jwt;
using TradeMind.Api.Errors;
using TradeMind.Observability.Abstractions;

namespace TradeMind.Api.Authentication;

public static class IdentityServiceRegistration
{
    public static IServiceCollection AddTradeMindIdentity(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        services.AddTradeMindIdentityApplication(configuration);
        services.AddTradeMindIdentityInfrastructure(configuration);
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentActor, HttpContextCurrentActor>();
        services.AddScoped<ICurrentTenant, HttpContextCurrentTenant>();

        var identity = configuration.GetSection(IdentityOptions.SectionName).Get<IdentityOptions>() ?? new IdentityOptions();
        if (environment.IsProduction() && (!identity.Enabled || identity.Development.EnableTestAuthentication || identity.Development.EnableSignedDeveloperTokens))
            throw new InvalidOperationException("Production requires real identity authentication and forbids development authentication.");
        var singleUser = identity.SingleUser;
        if (singleUser.Enabled)
            services.AddSingleton(CreateSingleUserCredential(identity, configuration, environment));
        if (identity.Enabled && identity.ApiKeys.Enabled && !singleUser.Enabled && string.IsNullOrWhiteSpace(configuration.GetConnectionString("Identity")) && !environment.IsEnvironment("Test"))
            throw new InvalidOperationException("An Identity PostgreSQL connection string is required when API key authentication is enabled.");

        var authentication = services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = IdentityAuthenticationDefaults.PolicyScheme;
            options.DefaultChallengeScheme = IdentityAuthenticationDefaults.PolicyScheme;
        })
        .AddPolicyScheme(IdentityAuthenticationDefaults.PolicyScheme, "TradeMind identity", options =>
        {
            options.ForwardDefaultSelector = context => singleUser.Enabled
                ? identity.Development.EnableTestAuthentication && context.Request.Headers.ContainsKey("X-TradeMind-Test-Actor")
                    ? "TradeMind.Test"
                    : IdentityAuthenticationDefaults.SingleUserScheme
                : context.Request.Headers.ContainsKey(identity.ApiKeys.HeaderName)
                    ? IdentityAuthenticationDefaults.ApiKeyScheme
                : identity.Development.EnableTestAuthentication && context.Request.Headers.ContainsKey("X-TradeMind-Test-Actor")
                    ? "TradeMind.Test"
                : IdentityAuthenticationDefaults.JwtScheme;
        })
        .AddJwtBearer(IdentityAuthenticationDefaults.JwtScheme, options => ConfigureJwt(options, identity))
        .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(IdentityAuthenticationDefaults.ApiKeyScheme, _ => { });
        if (environment.IsEnvironment("Test") && identity.Development.EnableTestAuthentication)
            authentication.AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>("TradeMind.Test", _ => { });
        if (singleUser.Enabled)
            authentication.AddScheme<SingleUserAuthenticationOptions, SingleUserAuthenticationHandler>(IdentityAuthenticationDefaults.SingleUserScheme, _ => { });

        services.AddAuthorization(options =>
        {
            foreach (var permission in TradeMindPermissions.All)
            {
                options.AddPolicy(IdentityPolicies.ForPermission(permission), policy =>
                {
                    policy.AddAuthenticationSchemes(IdentityAuthenticationDefaults.PolicyScheme);
                    policy.AddRequirements(new PermissionRequirement(permission));
                });
            }
        });
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.RequestServices.GetService<ITradeMindMetrics>()?.IncrementCounter(
                    TelemetryMetricNames.RateLimitRejections, 1, new MetricDimensions(Outcome: "Rejected"));
                context.HttpContext.Response.Headers.RetryAfter = identity.RateLimiting.WindowSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await ApiProblemDetails.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, "Too many requests", "The request rate limit was exceeded.").ConfigureAwait(false);
            };
            options.AddPolicy("identity", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("tm_api_key_id")?.Value
                    ?? context.User.FindFirst("sub")?.Value
                    ?? context.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = identity.RateLimiting.PermitLimit,
                        Window = TimeSpan.FromSeconds(identity.RateLimiting.WindowSeconds),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
            if (identity.RateLimiting.Enabled)
            {
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.User.FindFirst("tm_api_key_id")?.Value
                            ?? context.User.FindFirst("sub")?.Value
                            ?? context.Connection.RemoteIpAddress?.ToString()
                            ?? "anonymous", _ => new FixedWindowRateLimiterOptions
                            {
                                PermitLimit = identity.RateLimiting.PermitLimit,
                                Window = TimeSpan.FromSeconds(identity.RateLimiting.WindowSeconds),
                                QueueLimit = 0,
                                AutoReplenishment = true
                            }));
            }
        });
        return services;
    }

    // Spec 006: single-user mode is for a local machine only, must keep authorization on, and needs a strong local key.
    private static SingleUserCredential CreateSingleUserCredential(IdentityOptions identity, IConfiguration configuration, IWebHostEnvironment environment)
    {
        var singleUser = identity.SingleUser;
        if (environment.IsProduction())
            throw new InvalidOperationException("Single-user mode is for local use and is not allowed in Production.");
        if (!identity.Enabled)
            throw new InvalidOperationException("Single-user mode requires TradeMind:Identity:Enabled=true so that every endpoint stays protected.");
        if (string.IsNullOrWhiteSpace(singleUser.ApiKeyConfigurationKey))
            throw new InvalidOperationException("TradeMind:Identity:SingleUser:ApiKeyConfigurationKey must name the configuration entry that holds the local API key.");
        var key = configuration[singleUser.ApiKeyConfigurationKey];
        if (string.IsNullOrWhiteSpace(key) || key.Trim().Length < SingleUserIdentityOptions.MinimumApiKeyLength)
            throw new InvalidOperationException($"Single-user mode needs a local API key of at least {SingleUserIdentityOptions.MinimumApiKeyLength} characters in '{singleUser.ApiKeyConfigurationKey}' (user-secrets or environment variable).");
        foreach (var value in new[] { singleUser.ActorId, singleUser.OrganizationId, singleUser.TenantId, singleUser.DisplayName })
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException("Single-user actor, organization, tenant and display name must be set.");
        }

        return new SingleUserCredential(key);
    }

    private static void ConfigureJwt(JwtBearerOptions options, IdentityOptions identity)
    {
        options.Authority = identity.Jwt.Authority;
        options.Audience = identity.Jwt.Audience;
        options.RequireHttpsMetadata = identity.Jwt.RequireHttpsMetadata;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = identity.Jwt.ValidateIssuer,
            ValidateAudience = identity.Jwt.ValidateAudience,
            ValidateLifetime = identity.Jwt.ValidateLifetime,
            ClockSkew = TimeSpan.FromSeconds(identity.Jwt.ClockSkewSeconds),
            NameClaimType = identity.Jwt.NameClaimType,
            RoleClaimType = identity.Jwt.RoleClaimType
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (!identity.Jwt.Enabled)
                    context.NoResult();
                return Task.CompletedTask;
            },
            OnTokenValidated = context =>
            {
                try
                {
                    var mapper = context.HttpContext.RequestServices.GetRequiredService<IJwtClaimMapper>();
                    var actor = mapper.Map(context.Principal!);
                    context.HttpContext.Items[IdentityHttpContextKeys.Actor] = actor;
                    return Task.CompletedTask;
                }
                catch (IdentityAuthenticationException exception)
                {
                    context.Fail(exception.Message);
                    return Task.CompletedTask;
                }
            },
            OnAuthenticationFailed = context =>
            {
                context.HttpContext.Items["TradeMind.Identity.AuthenticationFailed"] = true;
                return Task.CompletedTask;
            }
        };
    }
}
