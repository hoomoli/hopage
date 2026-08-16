using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using System.Net;
using System.Threading.RateLimiting;
using Hopage.Api.Auth;
using Hopage.Api.Backups;
using Hopage.Api.Data;
using Hopage.Api.Endpoints;
using Hopage.Api.Services;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
var trustForwardedHeaders = GetBoolean(
    builder.Configuration,
    "TRUST_FORWARDED_HEADERS",
    false);
var knownForwardedProxies = ParseKnownProxies(
    builder.Configuration["FORWARDED_HEADERS_KNOWN_PROXIES"]);
var knownForwardedNetworks = ParseKnownNetworks(
    builder.Configuration["FORWARDED_HEADERS_KNOWN_NETWORKS"]);

if (trustForwardedHeaders)
{
    if (knownForwardedProxies.Count == 0 && knownForwardedNetworks.Count == 0)
    {
        throw new InvalidOperationException(
            "TRUST_FORWARDED_HEADERS requires FORWARDED_HEADERS_KNOWN_PROXIES or " +
            "FORWARDED_HEADERS_KNOWN_NETWORKS.");
    }

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor |
                                   ForwardedHeaders.XForwardedProto |
                                   ForwardedHeaders.XForwardedHost;
        foreach (var proxy in knownForwardedProxies)
        {
            options.KnownProxies.Add(proxy);
        }
        foreach (var network in knownForwardedNetworks)
        {
            options.KnownIPNetworks.Add(network);
        }
    });
}

if (builder.Configuration["DATA_PROTECTION_KEYS_PATH"] is { Length: > 0 } keysPath)
{
    Directory.CreateDirectory(keysPath);
    builder.Services
        .AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

var databasePath = GetDatabasePath(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(_ => new DashboardWorkspace(
    databasePath,
    GetLegacyServicesPath(builder.Configuration, builder.Environment)));
builder.Services.AddSingleton(_ => new LocalAdministratorStore(databasePath));
builder.Services
    .AddHttpClient("reachability-public", client =>
    {
        client.Timeout = TimeSpan.FromSeconds(3);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Hopage/1.0");
    })
    .ConfigurePrimaryHttpMessageHandler(HttpServiceReachabilityProbe.CreatePublicHttpMessageHandler);
builder.Services
    .AddHttpClient("reachability-trusted", client =>
    {
        client.Timeout = TimeSpan.FromSeconds(3);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Hopage/1.0");
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        UseProxy = false
    });
builder.Services.AddSingleton(services =>
    new HttpServiceReachabilityProbe(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("reachability-public"),
        services.GetRequiredService<IHttpClientFactory>().CreateClient("reachability-trusted")));
builder.Services.AddSingleton<S3DashboardBackupStore>();
builder.Services.AddProblemDetails();
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("local-auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
AuthenticationModule.Add(builder.Services, builder.Configuration);

var app = builder.Build();

// Initialize storage before Kestrel starts so /health never reports a process with unusable data.
_ = app.Services.GetRequiredService<DashboardWorkspace>();
_ = app.Services.GetRequiredService<LocalAdministratorStore>();

if (trustForwardedHeaders)
{
    app.UseForwardedHeaders();
}

app.Use(async (context, next) =>
{
    context.Response.OnStarting(static state =>
    {
        var headers = ((HttpContext)state).Response.Headers;
        headers["Content-Security-Policy"] =
            "default-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'; " +
            "object-src 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; " +
            "script-src 'self'; connect-src 'self'";
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["X-Frame-Options"] = "DENY";
        return Task.CompletedTask;
    }, context);

    await next(context);
});
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception is ArgumentException
        ? StatusCodes.Status400BadRequest
        : StatusCodes.Status500InternalServerError
});
app.UseResponseCompression();
// Dashboard and session responses depend on the authentication cookie and must never enter a shared cache.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
    }

    await next(context);
});
var staticFileOptions = new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl =
            context.Context.Request.Path.StartsWithSegments(
                "/assets",
                StringComparison.OrdinalIgnoreCase)
                ? "public,max-age=31536000,immutable"
                : "no-cache";
    }
};
app.UseDefaultFiles();
app.UseStaticFiles(staticFileOptions);
app.UseRouting();
// OAuth callbacks are handled inside authentication middleware, so setup must gate them first.
app.Use(async (context, next) =>
{
    var administrators = context.RequestServices.GetRequiredService<LocalAdministratorStore>();
    if (!administrators.IsInitialized && RequiresCompletedSetup(context.Request.Path))
    {
        await Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Initial setup required.",
                detail: "Create the local administrator before using Hopage.")
            .ExecuteAsync(context);
        return;
    }

    await next(context);
});
app.UseRateLimiter();
app.UseAuthentication();
// SameSite is site-scoped rather than origin-scoped, so a compromised sibling host could still
// submit cookie-authenticated forms to no-body mutation endpoints such as reset and restore.
app.Use(async (context, next) =>
{
    if (RequiresSameOriginCheck(context) && !HasSameOriginSource(context.Request))
    {
        await Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Cross-site request blocked.",
                detail: "Authenticated API writes require a same-origin Origin or Referer header.")
            .ExecuteAsync(context);
        return;
    }

    await next(context);
});
app.UseAuthorization();
app.MapHopageEndpoints();
app.Map("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html", staticFileOptions);

app.Run();

static string GetDatabasePath(
    IConfiguration configuration,
    IWebHostEnvironment environment) =>
    configuration["DATABASE_PATH"] is { Length: > 0 } databasePath
        ? databasePath
        : Path.Combine(environment.ContentRootPath, "Data", "navigation.db");

static string GetLegacyServicesPath(
    IConfiguration configuration,
    IWebHostEnvironment environment) =>
    configuration["LEGACY_SERVICES_PATH"] is { Length: > 0 } servicesPath
        ? servicesPath
        : Path.Combine(environment.ContentRootPath, "Data", "services.json");

static bool GetBoolean(
    IConfiguration configuration,
    string key,
    bool fallback) =>
    configuration[key]?.Trim().ToLowerInvariant() switch
    {
        "1" or "true" or "yes" or "on" => true,
        "0" or "false" or "no" or "off" => false,
        _ => fallback
    };

static IReadOnlyList<IPAddress> ParseKnownProxies(string? value) =>
    SplitConfigurationList(value)
        .Select(item => IPAddress.TryParse(item, out var address)
            ? address
            : throw new InvalidOperationException(
                $"FORWARDED_HEADERS_KNOWN_PROXIES contains invalid IP address '{item}'."))
        .ToArray();

static IReadOnlyList<System.Net.IPNetwork> ParseKnownNetworks(string? value) =>
    SplitConfigurationList(value)
        .Select(item => System.Net.IPNetwork.TryParse(item, out var network)
            ? network
            : throw new InvalidOperationException(
                $"FORWARDED_HEADERS_KNOWN_NETWORKS contains invalid CIDR network '{item}'."))
        .ToArray();

static IEnumerable<string> SplitConfigurationList(string? value) =>
    string.IsNullOrWhiteSpace(value)
        ? []
        : value.Split(
            new[] { ',', ';' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

static bool RequiresSameOriginCheck(HttpContext context) =>
    IsApiWrite(context) &&
    (context.User.Identity?.IsAuthenticated == true ||
     context.Request.Path.Equals("/api/setup", StringComparison.OrdinalIgnoreCase) ||
     context.Request.Path.Equals("/api/auth/local/login", StringComparison.OrdinalIgnoreCase));

static bool IsApiWrite(HttpContext context) =>
    context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) &&
    !HttpMethods.IsGet(context.Request.Method) &&
    !HttpMethods.IsHead(context.Request.Method) &&
    !HttpMethods.IsOptions(context.Request.Method) &&
    !HttpMethods.IsTrace(context.Request.Method);

static bool RequiresCompletedSetup(PathString path) =>
    (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) &&
     !path.Equals("/api/setup", StringComparison.OrdinalIgnoreCase) &&
     !path.Equals("/api/setup/status", StringComparison.OrdinalIgnoreCase)) ||
    (path.Value?.StartsWith("/signin-", StringComparison.OrdinalIgnoreCase) ?? false);

static bool HasSameOriginSource(HttpRequest request)
{
    var origin = request.Headers.Origin.ToString();
    if (!string.IsNullOrWhiteSpace(origin))
    {
        return IsSameOrigin(request, origin);
    }

    var referer = request.Headers.Referer.ToString();
    return !string.IsNullOrWhiteSpace(referer) && IsSameOrigin(request, referer);
}

static bool IsSameOrigin(HttpRequest request, string source)
{
    if (!Uri.TryCreate(source.Trim(), UriKind.Absolute, out var sourceUri) ||
        !Uri.TryCreate($"{request.Scheme}://{request.Host}", UriKind.Absolute, out var requestUri) ||
        sourceUri.UserInfo.Length > 0)
    {
        return false;
    }

    return sourceUri.Scheme.Equals(requestUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
           sourceUri.IdnHost.Equals(requestUri.IdnHost, StringComparison.OrdinalIgnoreCase) &&
           sourceUri.Port == requestUri.Port;
}

public partial class Program;
