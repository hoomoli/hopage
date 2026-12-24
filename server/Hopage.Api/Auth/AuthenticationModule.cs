using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Hopage.Api.Models;
using System.Security.Claims;

namespace Hopage.Api.Auth;

public static class AuthenticationModule
{
    public const string AdminPolicy = "Admin";
    public const string LocalAdministratorAuthenticationType = "Hopage.LocalAdministrator";
    public const string LocalAdministratorIssuer = "hopage:local";
    public const string LocalAdministratorSubject = "administrator";
    public const string LocalAdministratorProvider = "local";
    public const string LocalAdministratorClaim = "hopage_local_administrator";
    public const string LocalAdministratorSecurityStampClaim = "hopage_security_stamp";

    public static void Add(IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "hopage";
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                // Provider claims live inside the cookie, so sliding renewal would keep revoked
                // account and administrator claims alive without consulting the provider again.
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = async context =>
                {
                    var hasLocalIdentity = context.Principal?.Identities.Any(identity =>
                        identity.AuthenticationType == LocalAdministratorAuthenticationType) == true;
                    if (!hasLocalIdentity)
                    {
                        return;
                    }

                    var administrators = context.HttpContext.RequestServices
                        .GetRequiredService<LocalAdministratorStore>();
                    if (!administrators.IsCurrentAdministrator(context.Principal!))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(
                            CookieAuthenticationDefaults.AuthenticationScheme);
                    }
                };
            });

        AddConfiguredProviders(services, configuration);
        services.AddSingleton<IAuthorizationHandler, LocalAdministratorAuthorizationHandler>();
        services.AddAuthorization(options =>
        {
            options.AddPolicy(AdminPolicy, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(LocalAdministratorRequirement.Instance);
            });
        });
    }

    public static IReadOnlyList<string> GetConfiguredProviders(IConfiguration configuration) =>
        GetRequestedProviders(configuration)
            .Where(provider => provider switch
            {
                "authentik" => HasAuthentikConfiguration(configuration),
                "google" => Has(configuration, "GOOGLE_CLIENT_ID") && Has(configuration, "GOOGLE_CLIENT_SECRET"),
                "github" => Has(configuration, "GITHUB_CLIENT_ID") && Has(configuration, "GITHUB_CLIENT_SECRET"),
                _ => false
            })
            .ToArray();

    public static ClaimsPrincipal CreateLocalAdministratorPrincipal(
        LocalAdministrator administrator) =>
        new(new ClaimsIdentity(
        [
            new Claim("iss", LocalAdministratorIssuer),
            new Claim("sub", LocalAdministratorSubject),
            new Claim("provider", LocalAdministratorProvider),
            new Claim(LocalAdministratorClaim, "true"),
            new Claim(LocalAdministratorSecurityStampClaim, administrator.SecurityStamp),
            new Claim(ClaimTypes.Name, administrator.Username)
        ], LocalAdministratorAuthenticationType));

    public static DashboardIdentity? TryGetIdentity(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var subject = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        var issuer = user.FindFirstValue("iss") ?? user.FindFirstValue("provider");
        return string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(issuer)
            ? null
            : new DashboardIdentity(issuer, subject);
    }

    public static DashboardIdentity GetRequiredIdentity(ClaimsPrincipal user) =>
        TryGetIdentity(user)
        ?? throw new InvalidOperationException(
            "The authenticated identity is missing issuer or subject claims.");

    private static void AddConfiguredProviders(
        IServiceCollection services,
        IConfiguration configuration)
    {
        var requestedProviders = GetRequestedProviders(configuration);
        var auth = services.AddAuthentication();

        if (requestedProviders.Contains("authentik", StringComparer.OrdinalIgnoreCase) &&
            HasAuthentikConfiguration(configuration))
        {
            var requireHttpsMetadata = GetBoolean(
                configuration,
                "AUTHENTIK_REQUIRE_HTTPS_METADATA",
                true);
            var allowInsecureHttp = GetBoolean(
                configuration,
                "AUTHENTIK_ALLOW_INSECURE_HTTP",
                false);
            auth.AddOpenIdConnect("authentik", options =>
            {
                options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.Authority = GetAuthentikIssuer(configuration, requireHttpsMetadata);
                options.ClientId = configuration["AUTHENTIK_CLIENT_ID"]!;
                options.ClientSecret = configuration["AUTHENTIK_CLIENT_SECRET"]!;
                options.CallbackPath = "/signin-authentik";
                options.ResponseType = OpenIdConnectResponseType.Code;
                if (allowInsecureHttp)
                {
                    // A top-level query callback lets an explicitly trusted HTTP LAN deployment
                    // retain correlation without weakening the secure default for other deployments.
                    options.ResponseMode = OpenIdConnectResponseMode.Query;
                    options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                    options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    options.NonceCookie.SameSite = SameSiteMode.Lax;
                    options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                }
                options.UsePkce = true;
                options.SaveTokens = false;
                options.GetClaimsFromUserInfoEndpoint = true;
                options.RequireHttpsMetadata = requireHttpsMetadata;
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    NameClaimType = "preferred_username",
                    RoleClaimType = "groups"
                };
                options.Scope.Clear();
                foreach (var scope in SplitScopes(
                             configuration["AUTHENTIK_OAUTH_SCOPES"],
                             ["openid", "profile"]))
                {
                    options.Scope.Add(scope);
                }
                options.Events.OnTokenValidated = context =>
                {
                    if (context.Principal?.Identity is ClaimsIdentity identity)
                    {
                        identity.AddClaim(new Claim("provider", "authentik"));
                    }

                    return Task.CompletedTask;
                };
            });
        }

        if (requestedProviders.Contains("google", StringComparer.OrdinalIgnoreCase) &&
            Has(configuration, "GOOGLE_CLIENT_ID") &&
            Has(configuration, "GOOGLE_CLIENT_SECRET"))
        {
            auth.AddGoogle("google", options =>
            {
                options.ClientId = configuration["GOOGLE_CLIENT_ID"]!;
                options.ClientSecret = configuration["GOOGLE_CLIENT_SECRET"]!;
                options.SaveTokens = false;
                options.Scope.Clear();
                foreach (var scope in SplitScopes(
                             configuration["GOOGLE_OAUTH_SCOPES"],
                             ["openid", "profile"]))
                {
                    options.Scope.Add(scope);
                }
                options.Events.OnCreatingTicket = context =>
                {
                    context.Identity?.AddClaim(new Claim("provider", "google"));
                    return Task.CompletedTask;
                };
            });
        }

        if (requestedProviders.Contains("github", StringComparer.OrdinalIgnoreCase) &&
            Has(configuration, "GITHUB_CLIENT_ID") &&
            Has(configuration, "GITHUB_CLIENT_SECRET"))
        {
            auth.AddOAuth("github", options =>
            {
                options.ClientId = configuration["GITHUB_CLIENT_ID"]!;
                options.ClientSecret = configuration["GITHUB_CLIENT_SECRET"]!;
                options.CallbackPath = "/signin-github";
                options.AuthorizationEndpoint = "https://github.com/login/oauth/authorize";
                options.TokenEndpoint = "https://github.com/login/oauth/access_token";
                options.UserInformationEndpoint = "https://api.github.com/user";
                options.SaveTokens = false;
                foreach (var scope in SplitScopes(
                             configuration["GITHUB_OAUTH_SCOPES"],
                             ["read:user"]))
                {
                    options.Scope.Add(scope);
                }
                options.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "id");
                options.ClaimActions.MapJsonKey(ClaimTypes.Name, "login");
                options.Events.OnCreatingTicket = async context =>
                {
                    using var request = new HttpRequestMessage(
                        HttpMethod.Get,
                        context.Options.UserInformationEndpoint);
                    request.Headers.Accept.ParseAdd("application/json");
                    request.Headers.UserAgent.ParseAdd("Hopage");
                    request.Headers.Authorization =
                        new System.Net.Http.Headers.AuthenticationHeaderValue(
                            "Bearer",
                            context.AccessToken);
                    using var response = await context.Backchannel.SendAsync(
                        request,
                        context.HttpContext.RequestAborted);
                    response.EnsureSuccessStatusCode();
                    using var payload = System.Text.Json.JsonDocument.Parse(
                        await response.Content.ReadAsStringAsync(
                            context.HttpContext.RequestAborted));
                    context.RunClaimActions(payload.RootElement);
                    context.Identity?.AddClaim(new Claim("provider", "github"));
                };
            });
        }
    }

    private static IReadOnlyList<string> GetRequestedProviders(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["AUTH_PROVIDERS"])
            ? []
            : configuration["AUTH_PROVIDERS"]!
                .Split(
                    new[] { ',', ';' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(provider => provider.ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    private static bool Has(IConfiguration configuration, string key) =>
        !string.IsNullOrWhiteSpace(configuration[key]);

    private static bool HasAuthentikConfiguration(IConfiguration configuration) =>
        Has(configuration, "AUTHENTIK_ISSUER") &&
        Has(configuration, "AUTHENTIK_CLIENT_ID") &&
        Has(configuration, "AUTHENTIK_CLIENT_SECRET");

    private static string GetAuthentikIssuer(IConfiguration configuration, bool requireHttps)
    {
        var value = configuration["AUTHENTIK_ISSUER"]!.Trim().TrimEnd('/');
        if (!Uri.TryCreate(value, UriKind.Absolute, out var issuer) ||
            (requireHttps && issuer.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "AUTHENTIK_ISSUER must be an absolute HTTPS URL unless AUTHENTIK_REQUIRE_HTTPS_METADATA=false.");
        }

        return value;
    }

    private static bool GetBoolean(
        IConfiguration configuration,
        string key,
        bool fallback) =>
        configuration[key]?.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => fallback
        };

    private static IReadOnlyList<string> SplitScopes(
        string? value,
        IReadOnlyList<string> defaults) =>
        string.IsNullOrWhiteSpace(value)
            ? defaults
            : value.Split(
                new[] { ',', ';', ' ' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

internal sealed class LocalAdministratorRequirement : IAuthorizationRequirement
{
    public static LocalAdministratorRequirement Instance { get; } = new();
}

internal sealed class LocalAdministratorAuthorizationHandler(
    LocalAdministratorStore administrators)
    : AuthorizationHandler<LocalAdministratorRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        LocalAdministratorRequirement requirement)
    {
        if (administrators.IsCurrentAdministrator(context.User))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
