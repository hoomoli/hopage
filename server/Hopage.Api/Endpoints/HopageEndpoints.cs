using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Hopage.Api.Auth;
using Hopage.Api.Backups;
using Hopage.Api.Data;
using Hopage.Api.Models;
using Hopage.Api.Services;

namespace Hopage.Api.Endpoints;

public static class HopageEndpoints
{
    public static void MapHopageEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new
        {
            status = "ok",
            service = "Hopage.Api",
            timestamp = DateTimeOffset.UtcNow
        }));

        var api = app.MapGroup("/api");
        MapBootstrapEndpoints(api);
        MapDashboardEndpoints(api);
    }

    private static void MapBootstrapEndpoints(RouteGroupBuilder api)
    {
        api.MapGet("/setup/status", (LocalAdministratorStore administrators) =>
            Results.Ok(new { setupRequired = !administrators.IsInitialized }));

        api.MapPost("/setup", async (
            HttpContext context,
            LocalAdministratorStore administrators,
            LocalCredentialsRequest credentials) =>
        {
            if (!administrators.TryCreate(
                    credentials.Username,
                    credentials.Password,
                    out var administrator))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Initial setup is already complete.");
            }

            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                AuthenticationModule.CreateLocalAdministratorPrincipal(administrator!));
            return Results.NoContent();
        })
            .RequireRateLimiting("local-auth")
            .WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        api.MapGet("/config", (
            IConfiguration configuration,
            S3DashboardBackupStore backups) => Results.Ok(new
            {
                authProviders = AuthenticationModule.GetConfiguredProviders(configuration),
                backupAvailable = backups.IsConfigured
            }));

        api.MapGet("/auth/me", (
            HttpContext context,
            LocalAdministratorStore administrators) =>
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                return Results.Ok(new { authenticated = false, isAdmin = false, name = (string?)null });
            }

            return Results.Ok(new
            {
                authenticated = true,
                isAdmin = administrators.IsCurrentAdministrator(context.User),
                name = context.User.Identity.Name
                    ?? context.User.FindFirst("preferred_username")?.Value
                    ?? context.User.FindFirst("sub")?.Value
                    ?? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            });
        });

        api.MapPost("/auth/local/login", async (
            HttpContext context,
            LocalAdministratorStore administrators,
            LocalCredentialsRequest credentials) =>
        {
            if (!administrators.TryAuthenticate(
                    credentials.Username,
                    credentials.Password,
                    out var administrator))
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Invalid username or password.");
            }

            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                AuthenticationModule.CreateLocalAdministratorPrincipal(administrator!));
            return Results.NoContent();
        })
            .RequireRateLimiting("local-auth")
            .WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        api.MapGet("/auth/login/{provider}", (
            string provider,
            IConfiguration configuration) =>
        {
            var normalized = provider.Trim().ToLowerInvariant();
            if (!AuthenticationModule
                    .GetConfiguredProviders(configuration)
                    .Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                return Results.NotFound();
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = "/" },
                [normalized]);
        });

        api.MapPost("/auth/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/");
        });
    }

    private static void MapDashboardEndpoints(RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", async (
            HttpContext context,
            DashboardWorkspace workspace,
            HttpServiceReachabilityProbe reachability,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            var identity = AuthenticationModule.TryGetIdentity(context.User);
            var target = identity is null
                ? DashboardTarget.Default
                : DashboardTarget.Personal(identity);
            var dashboard = workspace.Get(target);
            return Results.Ok(await AddReachabilityAsync(
                dashboard,
                dashboard.Source.Equals("default", StringComparison.OrdinalIgnoreCase)
                    ? dashboard
                    : workspace.Get(DashboardTarget.Default),
                reachability,
                configuration,
                cancellationToken));
        });

        var personal = api.MapGroup("/dashboard").RequireAuthorization();
        MapMutations(
            personal,
            static context => DashboardTarget.Personal(
                AuthenticationModule.GetRequiredIdentity(context.User)),
            AuthenticationModule.AdminPolicy);
        personal.MapPost("/reset", (HttpContext context, DashboardWorkspace workspace) =>
        {
            workspace.ResetPersonal(AuthenticationModule.GetRequiredIdentity(context.User));
            return Results.NoContent();
        });

        var admin = api
            .MapGroup("/admin/dashboard")
            .RequireAuthorization(AuthenticationModule.AdminPolicy);
        admin.MapGet("", async (
            DashboardWorkspace workspace,
            HttpServiceReachabilityProbe reachability,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            var dashboard = workspace.Get(DashboardTarget.Default);
            return Results.Ok(await AddReachabilityAsync(
                dashboard,
                dashboard,
                reachability,
                configuration,
                cancellationToken));
        });
        MapMutations(admin, static _ => DashboardTarget.Default);
        admin.MapPost("/backup", async (
            DashboardWorkspace workspace,
            S3DashboardBackupStore backups,
            CancellationToken cancellationToken) =>
            Results.Ok(await backups.BackupAsync(
                workspace.ExportArchive(),
                cancellationToken)));
        admin.MapPost("/backup/restore", async (
            DashboardWorkspace workspace,
            S3DashboardBackupStore backups,
            CancellationToken cancellationToken) =>
        {
            workspace.RestoreArchive(await backups.RestoreAsync(cancellationToken));
            return Results.NoContent();
        });
    }

    private static void MapMutations(
        RouteGroupBuilder routes,
        Func<HttpContext, DashboardTarget> getTarget,
        string? settingsPolicy = null)
    {
        var settingsRoute = routes.MapPut("/settings", (
            HttpContext context,
            DashboardWorkspace workspace,
            DashboardSettings settings) =>
            Results.Ok(workspace.UpdateSettings(getTarget(context), settings)));
        if (settingsPolicy is not null)
        {
            settingsRoute.RequireAuthorization(settingsPolicy);
        }

        routes.MapPut("/layout", (
            HttpContext context,
            DashboardWorkspace workspace,
            DashboardLayout layout) =>
            Results.Ok(workspace.UpdateLayout(getTarget(context), layout)));

        routes.MapPost("/services", (
            HttpContext context,
            DashboardWorkspace workspace,
            ServiceItemRequest request) =>
            Results.Ok(workspace.CreateService(getTarget(context), request)));

        routes.MapPut("/services/{id}", (
            HttpContext context,
            DashboardWorkspace workspace,
            string id,
            ServiceItemRequest request) =>
        {
            var updated = workspace.UpdateService(getTarget(context), id, request);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        });

        routes.MapDelete("/services/{id}", (
            HttpContext context,
            DashboardWorkspace workspace,
            string id) =>
            workspace.DeleteService(getTarget(context), id)
                ? Results.NoContent()
                : Results.NotFound());

        routes.MapPost("/bookmarks/import", (
            HttpContext context,
            DashboardWorkspace workspace,
            BookmarkImportRequest request) =>
            Results.Ok(workspace.ImportBookmarks(getTarget(context), request)));

        routes.MapGet("/bookmarks/export", (
            HttpContext context,
            DashboardWorkspace workspace) =>
            Results.File(
                System.Text.Encoding.UTF8.GetBytes(
                    workspace.ExportBookmarks(getTarget(context))),
                "text/html; charset=utf-8",
                "hopage-bookmarks.html"));
    }

    private static async Task<DashboardSnapshot> AddReachabilityAsync(
        DashboardSnapshot dashboard,
        DashboardSnapshot defaultDashboard,
        HttpServiceReachabilityProbe reachability,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var defaultServiceUrls = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var service in defaultDashboard.Services)
        {
            defaultServiceUrls[service.Id] = service.Url;
        }

        var allowPrivatePersonalProbes = IsEnabled(
            configuration["ALLOW_PRIVATE_PERSONAL_PROBES"]);
        var services = await Task.WhenAll(dashboard.Services.Select(async service =>
            service with
            {
                Status = await reachability.ProbeAsync(
                    service.Url,
                    GetReachabilityScope(
                        dashboard.Source,
                        service,
                        defaultServiceUrls,
                        allowPrivatePersonalProbes),
                    cancellationToken)
            }));
        return dashboard with { Services = services };
    }

    internal static ReachabilityProbeScope GetReachabilityScope(
        string dashboardSource,
        ServiceItem service,
        IReadOnlyDictionary<string, string> defaultServiceUrls,
        bool allowPrivatePersonalProbes)
    {
        if (dashboardSource.Equals("default", StringComparison.OrdinalIgnoreCase) ||
            allowPrivatePersonalProbes)
        {
            return ReachabilityProbeScope.TrustedPrivate;
        }

        return defaultServiceUrls.TryGetValue(service.Id, out var defaultUrl) &&
               service.Url.Equals(defaultUrl, StringComparison.Ordinal)
            ? ReachabilityProbeScope.TrustedPrivate
            : ReachabilityProbeScope.PublicOnly;
    }

    private static bool IsEnabled(string? value) =>
        value?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
}
