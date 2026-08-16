using System.Net;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Hopage.Api.Auth;
using Xunit;

namespace Hopage.Api.Tests;

public sealed class AuthenticationTests
{
    private const string AdministratorUsername = "admin";
    private const string AdministratorPassword = "correct horse battery staple";

    [Fact]
    public async Task First_start_blocks_application_until_the_single_local_administrator_is_created()
    {
        using var environment = CreateEnvironment(
            new Dictionary<string, string?>(),
            initializeAdministrator: false);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        AddSameOrigin(client);

        var statusBefore = await client.GetFromJsonAsync<SetupStatusResponse>("/api/setup/status");
        var configBefore = await client.GetAsync("/api/config");
        var dashboardBefore = await client.GetAsync("/api/dashboard");
        var oauthBefore = await client.GetAsync("/api/auth/login/authentik");
        var callbackBefore = await client.GetAsync("/signin-authentik");
        var setup = await client.PostAsJsonAsync("/api/setup", new
        {
            username = AdministratorUsername,
            password = AdministratorPassword
        });
        var statusAfter = await client.GetFromJsonAsync<SetupStatusResponse>("/api/setup/status");
        var session = await client.GetFromJsonAsync<AuthSessionResponse>("/api/auth/me");
        var secondSetup = await client.PostAsJsonAsync("/api/setup", new
        {
            username = "another-admin",
            password = "another secure administrator password"
        });

        Assert.NotNull(statusBefore);
        Assert.True(statusBefore.SetupRequired);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, configBefore.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, dashboardBefore.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, oauthBefore.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, callbackBefore.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, setup.StatusCode);
        Assert.NotNull(statusAfter);
        Assert.False(statusAfter.SetupRequired);
        Assert.NotNull(session);
        Assert.True(session.Authenticated);
        Assert.True(session.IsAdmin);
        Assert.Equal(AdministratorUsername, session.Name);
        Assert.Equal(HttpStatusCode.Conflict, secondSetup.StatusCode);
    }

    [Fact]
    public async Task Concurrent_first_start_requests_create_exactly_one_administrator()
    {
        using var environment = CreateEnvironment(
            new Dictionary<string, string?>(),
            initializeAdministrator: false);
        await using var factory = CreateFactory();
        using var firstClient = factory.CreateClient();
        using var secondClient = factory.CreateClient();
        AddSameOrigin(firstClient);
        AddSameOrigin(secondClient);

        var firstCredentials = new
        {
            username = "first-admin",
            password = "first secure administrator password"
        };
        var secondCredentials = new
        {
            username = "second-admin",
            password = "second secure administrator password"
        };
        var setupResponses = await Task.WhenAll(
            firstClient.PostAsJsonAsync("/api/setup", firstCredentials),
            secondClient.PostAsJsonAsync("/api/setup", secondCredentials));

        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.Conflict],
            setupResponses.Select(response => response.StatusCode).Order().ToArray());

        using var firstLoginClient = factory.CreateClient();
        using var secondLoginClient = factory.CreateClient();
        AddSameOrigin(firstLoginClient);
        AddSameOrigin(secondLoginClient);
        var loginResponses = await Task.WhenAll(
            firstLoginClient.PostAsJsonAsync("/api/auth/local/login", firstCredentials),
            secondLoginClient.PostAsJsonAsync("/api/auth/local/login", secondCredentials));

        Assert.Equal(1, loginResponses.Count(response => response.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(1, loginResponses.Count(response => response.StatusCode == HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task Local_administrator_can_log_in_but_wrong_credentials_use_the_same_unauthorized_response()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        AddSameOrigin(client);

        var wrongUsername = await client.PostAsJsonAsync("/api/auth/local/login", new
        {
            username = "unknown",
            password = AdministratorPassword
        });
        var wrongPassword = await client.PostAsJsonAsync("/api/auth/local/login", new
        {
            username = AdministratorUsername,
            password = "wrong administrator password"
        });
        var login = await client.PostAsJsonAsync("/api/auth/local/login", new
        {
            username = AdministratorUsername,
            password = AdministratorPassword
        });
        var session = await client.GetFromJsonAsync<AuthSessionResponse>("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongUsername.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        var wrongUsernameProblem = await wrongUsername.Content.ReadFromJsonAsync<ProblemResponse>();
        var wrongPasswordProblem = await wrongPassword.Content.ReadFromJsonAsync<ProblemResponse>();
        Assert.NotNull(wrongUsernameProblem);
        Assert.Equal(wrongUsernameProblem, wrongPasswordProblem);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.NotNull(session);
        Assert.True(session.Authenticated);
        Assert.True(session.IsAdmin);
        Assert.Equal(AdministratorUsername, session.Name);
    }

    [Fact]
    public async Task Administrator_cookie_with_an_old_security_stamp_is_rejected_after_restart()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        var databasePath = Environment.GetEnvironmentVariable("DATABASE_PATH")!;
        string cookieHeader;

        await using (var firstFactory = CreateFactory())
        {
            using var loginClient = firstFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                HandleCookies = false
            });
            AddSameOrigin(loginClient);
            var login = await loginClient.PostAsJsonAsync("/api/auth/local/login", new
            {
                username = AdministratorUsername,
                password = AdministratorPassword
            });

            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            var setCookie = login.Headers.GetValues("Set-Cookie").Single(value =>
                value.StartsWith("hopage=", StringComparison.Ordinal));
            cookieHeader = setCookie[..setCookie.IndexOf(';')];
        }

        using (var connection = new SqliteConnection($"Data Source={databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE local_administrator
                SET security_stamp = 'replacement-stamp'
                WHERE singleton = 1;
                """;
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        await using var secondFactory = CreateFactory();
        using var client = secondFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        client.DefaultRequestHeaders.Add("Cookie", cookieHeader);

        var response = await client.GetAsync("/api/auth/me");
        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(session);
        Assert.False(session.Authenticated);
        Assert.False(session.IsAdmin);
        Assert.Null(session.Name);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith("hopage=;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Setup_and_local_login_require_a_same_origin_request()
    {
        using var environment = CreateEnvironment(
            new Dictionary<string, string?>(),
            initializeAdministrator: false);
        await using var factory = CreateFactory();
        using var setupClient = factory.CreateClient();
        var credentials = new
        {
            username = AdministratorUsername,
            password = AdministratorPassword
        };

        var setupWithoutOrigin = await setupClient.PostAsJsonAsync("/api/setup", credentials);
        AddSameOrigin(setupClient);
        var setup = await setupClient.PostAsJsonAsync("/api/setup", credentials);
        using var loginClient = factory.CreateClient();
        var loginWithoutOrigin = await loginClient.PostAsJsonAsync(
            "/api/auth/local/login",
            credentials);

        Assert.Equal(HttpStatusCode.Forbidden, setupWithoutOrigin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, setup.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, loginWithoutOrigin.StatusCode);
    }

    [Fact]
    public async Task Local_login_is_rate_limited_per_source_address()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        AddSameOrigin(client);

        var responses = new List<HttpResponseMessage>();
        for (var attempt = 0; attempt < 11; attempt++)
        {
            responses.Add(await client.PostAsJsonAsync("/api/auth/local/login", new
            {
                username = "unknown",
                password = AdministratorPassword
            }));
        }

        Assert.All(responses.Take(10), response =>
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        Assert.Equal(HttpStatusCode.TooManyRequests, responses[10].StatusCode);
    }

    [Fact]
    public async Task Authentik_group_claim_never_grants_default_configuration_access()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>
        {
            ["AUTHENTIK_ADMIN_GROUP"] = "hopage-admins"
        });
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "oauth-user");
        client.DefaultRequestHeaders.Add("X-Test-Groups", "hopage-admins");
        client.DefaultRequestHeaders.Add("X-Test-Local-Admin", "forged");
        AddSameOrigin(client);

        var session = await client.GetFromJsonAsync<AuthSessionResponse>("/api/auth/me");
        var response = await client.PostAsJsonAsync(
            "/api/admin/dashboard/services",
            ServiceRequest("Forbidden", "https://forbidden.local"));
        var personal = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Personal", "https://personal.local"));

        Assert.NotNull(session);
        Assert.False(session.IsAdmin);
        Assert.Equal("oauth-user", session.Name);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, personal.StatusCode);
    }

    [Fact]
    public async Task Unknown_api_route_returns_404_instead_of_spa_html()
    {
        const string spaMarker = "test-spa-shell";
        var webRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(
            Path.Combine(webRoot, "index.html"),
            $"<!doctype html><html><body>{spaMarker}</body></html>");

        try
        {
            using var environment = CreateEnvironment(new Dictionary<string, string?>());
            await using var factory = CreateFactory().WithWebHostBuilder(builder =>
                builder.UseWebRoot(webRoot));
            using var client = factory.CreateClient();

            var apiResponse = await client.GetAsync("/api/does-not-exist");
            var spaResponse = await client.GetAsync("/does-not-exist");
            var apiBody = await apiResponse.Content.ReadAsStringAsync();
            var spaBody = await spaResponse.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.NotFound, apiResponse.StatusCode);
            Assert.True(apiResponse.Headers.CacheControl?.NoStore);
            Assert.NotEqual("text/html", apiResponse.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain(spaMarker, apiBody);
            Assert.Equal(HttpStatusCode.OK, spaResponse.StatusCode);
            Assert.Equal("text/html", spaResponse.Content.Headers.ContentType?.MediaType);
            Assert.Contains(spaMarker, spaBody);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task All_http_responses_include_browser_security_headers()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "default-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'; " +
            "object-src 'none'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; " +
            "script-src 'self'; connect-src 'self'",
            Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal(
            "nosniff",
            Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(
            "strict-origin-when-cross-origin",
            Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
    }

    [Fact]
    public void Startup_fails_before_health_can_hide_an_unusable_database()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var invalidDatabasePath = Path.Combine(root, "database-is-a-directory");
        Directory.CreateDirectory(invalidDatabasePath);

        try
        {
            using var environment = new EnvironmentVariableScope(new Dictionary<string, string?>
            {
                ["DATABASE_PATH"] = invalidDatabasePath,
                ["LEGACY_SERVICES_PATH"] = Path.Combine(root, "services.json"),
                ["DATA_PROTECTION_KEYS_PATH"] = Path.Combine(root, "keys")
            });
            using var factory = CreateFactory();

            _ = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Anonymous_user_can_read_default_dashboard_but_cannot_write()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>
        {
            ["AUTH_PROVIDERS"] = "authentik",
            ["AUTHENTIK_ISSUER"] = null,
            ["AUTHENTIK_CLIENT_ID"] = null,
            ["AUTHENTIK_CLIENT_SECRET"] = null
        });
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var dashboardResponse = await client.GetAsync("/api/dashboard");
        var createResponse = await client.PostAsJsonAsync("/api/dashboard/services", new
        {
            name = "Grafana",
            url = "https://grafana.example.com",
            group = "Observability",
            description = "Metrics",
            iconText = "GF",
            tags = Array.Empty<string>()
        });
        var configResponse = await client.GetAsync("/api/config");
        var sessionResponse = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, dashboardResponse.StatusCode);
        Assert.True(dashboardResponse.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, createResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, configResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sessionResponse.StatusCode);
    }

    [Fact]
    public async Task Authenticated_user_first_write_creates_only_their_personal_dashboard()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultForbidScheme = TestAuthenticationHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    TestAuthenticationHandler.SchemeName,
                    _ => { });
            }));
        using var userClient = factory.CreateClient();
        userClient.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(userClient);

        var createResponse = await userClient.PostAsJsonAsync("/api/dashboard/services", new
        {
            name = "Grafana",
            url = "https://grafana.example.com",
            group = "Observability",
            description = "Metrics",
            iconText = "GF",
            tags = Array.Empty<string>()
        });
        var personal = await userClient.GetFromJsonAsync<DashboardResponse>("/api/dashboard");
        using var anonymousClient = factory.CreateClient();
        var shared = await anonymousClient.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        Assert.NotNull(personal);
        Assert.Equal("personal", personal.Source);
        Assert.Equal("Grafana", Assert.Single(personal.Services).Name);
        Assert.NotNull(shared);
        Assert.Equal("default", shared.Source);
        Assert.Empty(shared.Services);
    }

    [Fact]
    public async Task Service_API_uses_group_in_requests_and_responses()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(client);

        var createResponse = await client.PostAsJsonAsync("/api/dashboard/services", new
        {
            name = "Grafana",
            url = "https://grafana.example.com",
            group = "Observability",
            description = "Metrics",
            iconText = "GF",
            tags = Array.Empty<string>()
        });
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        using var dashboardResponse = await client.GetAsync("/api/dashboard");
        using var dashboard = JsonDocument.Parse(await dashboardResponse.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        var createdRoot = created.RootElement;
        Assert.Equal("Observability", createdRoot.GetProperty("group").GetString());
        Assert.False(createdRoot.TryGetProperty("category", out _));
        var stored = dashboard.RootElement.GetProperty("services")[0];
        Assert.Equal("Observability", stored.GetProperty("group").GetString());
        Assert.False(stored.TryGetProperty("category", out _));
    }

    [Fact]
    public async Task Authenticated_user_can_persist_personal_service_and_group_order()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(client);

        var grafanaResponse = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Grafana", "https://grafana.local", "Observability"));
        var immichResponse = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Immich", "https://photos.local", "Media"));
        var grafana = await grafanaResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        var immich = await immichResponse.Content.ReadFromJsonAsync<ServiceResponse>();

        var response = await client.PutAsJsonAsync("/api/dashboard/layout", new
        {
            serviceIds = new[] { immich!.Id, grafana!.Id },
            groupOrder = new[] { "Media", "Observability" }
        });
        var layout = await response.Content.ReadFromJsonAsync<LayoutResponse>();
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([immich.Id, grafana.Id], layout!.ServiceIds);
        Assert.Equal(["Media", "Observability"], layout.GroupOrder);
        Assert.Equal("personal", dashboard!.Source);
        Assert.Equal(["Immich", "Grafana"], dashboard.Services.Select(service => service.Name));
        Assert.Equal(["Media", "Observability"], dashboard.GroupOrder);
    }

    [Fact]
    public async Task Layout_routes_enforce_authentication_and_admin_boundaries()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var anonymous = factory.CreateClient();
        AddSameOrigin(anonymous);
        using var user = factory.CreateClient();
        user.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(user);

        var anonymousResponse = await anonymous.PutAsJsonAsync(
            "/api/dashboard/layout",
            new { serviceIds = Array.Empty<string>(), groupOrder = Array.Empty<string>() });
        var adminResponse = await user.PutAsJsonAsync(
            "/api/admin/dashboard/layout",
            new { serviceIds = Array.Empty<string>(), groupOrder = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminResponse.StatusCode);
    }

    [Fact]
    public async Task Invalid_layout_request_returns_bad_request_without_reordering_services()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(client);
        var grafanaResponse = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Grafana", "https://grafana.local", "Observability"));
        var immichResponse = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Immich", "https://photos.local", "Media"));
        var grafana = await grafanaResponse.Content.ReadFromJsonAsync<ServiceResponse>();
        _ = await immichResponse.Content.ReadFromJsonAsync<ServiceResponse>();

        var response = await client.PutAsJsonAsync("/api/dashboard/layout", new
        {
            serviceIds = new[] { grafana!.Id, grafana.Id },
            groupOrder = new[] { "Observability", "Media" }
        });
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Grafana", "Immich"], dashboard!.Services.Select(service => service.Name));
        Assert.Equal(["Observability", "Media"], dashboard.GroupOrder);
    }

    [Fact]
    public async Task Regular_user_cannot_update_dashboard_settings()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(client);

        var response = await client.PutAsJsonAsync(
            "/api/dashboard/settings",
            new { title = "Private title" });
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotNull(dashboard);
        Assert.Equal("default", dashboard.Source);
        Assert.Equal("Hopage", dashboard.Settings.Title);
    }

    [Fact]
    public async Task Only_admin_route_changes_default_while_admin_personal_writes_stay_isolated()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory();
        using var adminClient = factory.CreateClient();
        AddSameOrigin(adminClient);
        var login = await adminClient.PostAsJsonAsync("/api/auth/local/login", new
        {
            username = AdministratorUsername,
            password = AdministratorPassword
        });
        var defaultWrite = await adminClient.PostAsJsonAsync(
            "/api/admin/dashboard/services",
            ServiceRequest("Grafana", "https://grafana.local"));
        var personalWrite = await adminClient.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Immich", "https://photos.local"));
        var personal = await adminClient.GetFromJsonAsync<DashboardResponse>("/api/dashboard");
        using var anonymousClient = factory.CreateClient();
        var shared = await anonymousClient.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, defaultWrite.StatusCode);
        Assert.Equal(HttpStatusCode.OK, personalWrite.StatusCode);
        Assert.Equal(["Grafana"], shared!.Services.Select(service => service.Name));
        Assert.Equal(["Grafana", "Immich"], personal!.Services.Select(service => service.Name));
    }

    [Fact]
    public async Task Reset_endpoint_removes_personal_dashboard_and_returns_to_current_default()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        AddSameOrigin(client);
        await client.PostAsJsonAsync("/api/auth/local/login", new
        {
            username = AdministratorUsername,
            password = AdministratorPassword
        });
        await client.PostAsJsonAsync(
            "/api/admin/dashboard/services",
            ServiceRequest("Grafana", "https://grafana.local"));
        await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Immich", "https://photos.local"));
        await client.PostAsJsonAsync(
            "/api/admin/dashboard/services",
            ServiceRequest("Prometheus", "https://prometheus.local"));

        var reset = await client.PostAsync("/api/dashboard/reset", content: null);
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal("default", dashboard!.Source);
        Assert.Equal(["Grafana", "Prometheus"], dashboard.Services.Select(service => service.Name));
    }

    [Fact]
    public async Task Cookie_session_uses_an_absolute_eight_hour_expiration()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory();

        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);

        Assert.Equal(TimeSpan.FromHours(8), options.ExpireTimeSpan);
        Assert.False(options.SlidingExpiration);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("https://evil.example.com", null)]
    [InlineData(null, "https://evil.example.com/page")]
    [InlineData("https://evil.example.com", "http://localhost/page")]
    public async Task Authenticated_reset_rejects_missing_or_cross_site_source(
        string? origin,
        string? referer)
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(client);
        var create = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Grafana", "https://grafana.local"));
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);

        client.DefaultRequestHeaders.Remove("Origin");
        if (origin is not null)
        {
            client.DefaultRequestHeaders.Add("Origin", origin);
        }
        if (referer is not null)
        {
            client.DefaultRequestHeaders.Referrer = new Uri(referer);
        }

        var reset = await client.PostAsync("/api/dashboard/reset", content: null);
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.Forbidden, reset.StatusCode);
        Assert.Equal("application/problem+json", reset.Content.Headers.ContentType?.MediaType);
        Assert.Equal("personal", dashboard!.Source);
        Assert.Equal("Grafana", Assert.Single(dashboard.Services).Name);
    }

    [Fact]
    public async Task Authenticated_write_accepts_same_origin_referer_without_origin()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        client.DefaultRequestHeaders.Referrer = new Uri("http://localhost/settings");

        var response = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Grafana", "https://grafana.local"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Cross_site_origin_blocks_admin_restore_before_S3_access()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateAuthenticatedFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "admin-1");
        client.DefaultRequestHeaders.Add("Origin", "https://evil.example.com");

        var response = await client.PostAsync(
            "/api/admin/dashboard/backup/restore",
            content: null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Invalid_service_request_returns_bad_request_without_creating_personal_data()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>());
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultForbidScheme = TestAuthenticationHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    TestAuthenticationHandler.SchemeName,
                    _ => { });
            }));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", "user-1");
        AddSameOrigin(client);

        var response = await client.PostAsJsonAsync(
            "/api/dashboard/services",
            ServiceRequest("Unsafe", "javascript:alert(1)"));
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("default", dashboard!.Source);
        Assert.Empty(dashboard.Services);
    }

    [Fact]
    public async Task Authentik_is_exposed_only_when_all_oidc_settings_are_present()
    {
        using var environment = CreateEnvironment(new Dictionary<string, string?>
        {
            ["AUTH_PROVIDERS"] = "authentik",
            ["AUTHENTIK_ISSUER"] = "https://auth.example.com/application/o/hopage/",
            ["AUTHENTIK_CLIENT_ID"] = "client-id",
            ["AUTHENTIK_CLIENT_SECRET"] = "client-secret"
        });
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var config = await client.GetFromJsonAsync<AppConfigResponse>("/api/config");

        Assert.NotNull(config);
        Assert.Equal(["authentik"], config.AuthProviders);
    }

    [Fact]
    public async Task Authentik_login_uses_authorization_code_with_pkce()
    {
        const string issuer = "https://auth.example.com/application/o/hopage";
        using var environment = CreateEnvironment(new Dictionary<string, string?>
        {
            ["AUTH_PROVIDERS"] = "authentik",
            ["AUTHENTIK_ISSUER"] = issuer,
            ["AUTHENTIK_CLIENT_ID"] = "client-id",
            ["AUTHENTIK_CLIENT_SECRET"] = "client-secret"
        });
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<OpenIdConnectOptions>("authentik", options =>
                {
                    var configuration = new OpenIdConnectConfiguration
                    {
                        AuthorizationEndpoint = "https://auth.example.com/application/o/authorize/",
                        TokenEndpoint = "https://auth.example.com/application/o/token/",
                        Issuer = issuer
                    };
                    options.Configuration = configuration;
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                })));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/api/auth/login/authentik");
        var location = response.Headers.Location;

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(location);
        Assert.Equal("https://auth.example.com/application/o/authorize/", location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("client-id", query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrWhiteSpace(query["code_challenge"]));
        Assert.EndsWith("/signin-authentik", query["redirect_uri"].ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task Authentik_insecure_http_compatibility_must_be_explicit(string? setting)
    {
        const string issuer = "https://auth.example.com/application/o/hopage";
        using var environment = CreateEnvironment(new Dictionary<string, string?>
        {
            ["AUTH_PROVIDERS"] = "authentik",
            ["AUTHENTIK_ISSUER"] = issuer,
            ["AUTHENTIK_CLIENT_ID"] = "client-id",
            ["AUTHENTIK_CLIENT_SECRET"] = "client-secret",
            ["AUTHENTIK_ALLOW_INSECURE_HTTP"] = setting
        });
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<OpenIdConnectOptions>("authentik", options =>
                {
                    var configuration = new OpenIdConnectConfiguration
                    {
                        AuthorizationEndpoint = "https://auth.example.com/application/o/authorize/",
                        TokenEndpoint = "https://auth.example.com/application/o/token/",
                        Issuer = issuer
                    };
                    options.Configuration = configuration;
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                })));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/api/auth/login/authentik");
        var location = response.Headers.Location;

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(location);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(OpenIdConnectResponseMode.FormPost, query["response_mode"]);
        AssertSecureCrossSiteCookie(response, ".AspNetCore.Correlation.");
        AssertSecureCrossSiteCookie(response, ".AspNetCore.OpenIdConnect.Nonce.");
    }

    [Fact]
    public async Task Authentik_insecure_http_mode_completes_regular_user_login()
    {
        const string issuer = "https://auth.example.com/application/o/hopage";
        const string clientId = "client-id";
        string? challengeNonce = null;
        using var rsa = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(rsa) { KeyId = "test-signing-key" };
        using var environment = CreateEnvironment(new Dictionary<string, string?>
        {
            ["AUTH_PROVIDERS"] = "authentik",
            ["AUTHENTIK_ISSUER"] = issuer,
            ["AUTHENTIK_CLIENT_ID"] = clientId,
            ["AUTHENTIK_CLIENT_SECRET"] = "client-secret",
            ["AUTHENTIK_ALLOW_INSECURE_HTTP"] = "true"
        });
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.PostConfigure<OpenIdConnectOptions>("authentik", options =>
                {
                    var configuration = new OpenIdConnectConfiguration
                    {
                        AuthorizationEndpoint = "https://auth.example.com/application/o/authorize/",
                        TokenEndpoint = "https://auth.example.com/application/o/token/",
                        Issuer = issuer
                    };
                    configuration.SigningKeys.Add(signingKey);
                    options.Configuration = configuration;
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                    options.GetClaimsFromUserInfoEndpoint = false;
                    options.Events.OnAuthorizationCodeReceived = context =>
                    {
                        context.HandleCodeRedemption(
                            "test-access-token",
                            CreateIdToken(issuer, clientId, challengeNonce!, signingKey));
                        return Task.CompletedTask;
                    };
                })));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var challenge = await client.GetAsync("/api/auth/login/authentik");
        var location = challenge.Headers.Location;

        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        Assert.NotNull(location);
        var challengeQuery = QueryHelpers.ParseQuery(location.Query);
        var authentikOptions = factory.Services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get("authentik");
        Assert.Equal(OpenIdConnectResponseMode.Query, authentikOptions.ResponseMode);
        challengeNonce = challengeQuery["nonce"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(challengeNonce));
        AssertInsecureHttpCompatibilityCookie(challenge, ".AspNetCore.Correlation.");
        AssertInsecureHttpCompatibilityCookie(
            challenge,
            ".AspNetCore.OpenIdConnect.Nonce.");

        var callbackUrl = QueryHelpers.AddQueryString(
            "/signin-authentik",
            new Dictionary<string, string?>
            {
                ["code"] = "test-authorization-code",
                ["state"] = challengeQuery["state"].ToString()
            });
        var callback = await client.GetAsync(callbackUrl);
        var session = await client.GetFromJsonAsync<AuthSessionResponse>("/api/auth/me");
        var admin = await client.GetAsync("/api/admin/dashboard");

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/", callback.Headers.Location?.OriginalString);
        Assert.NotNull(session);
        Assert.True(session.Authenticated);
        Assert.False(session.IsAdmin);
        Assert.Equal("oidc-user", session.Name);
        Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
    }

    private static EnvironmentVariableScope CreateEnvironment(
        IReadOnlyDictionary<string, string?> overrides,
        bool initializeAdministrator = true)
    {
        var servicesPath = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid().ToString("N"),
            "services.json");
        var values = new Dictionary<string, string?>(overrides)
        {
            ["DATABASE_PATH"] = Path.Combine(Path.GetDirectoryName(servicesPath)!, "navigation.db"),
            ["LEGACY_SERVICES_PATH"] = servicesPath,
            ["DATA_PROTECTION_KEYS_PATH"] = Path.Combine(Path.GetDirectoryName(servicesPath)!, "keys")
        };

        var environment = new EnvironmentVariableScope(values);
        if (initializeAdministrator)
        {
            var store = new LocalAdministratorStore(values["DATABASE_PATH"]!);
            Assert.True(store.TryCreate(AdministratorUsername, AdministratorPassword));
        }

        return environment;
    }

    private static WebApplicationFactory<Program> CreateFactory() => new();

    private static WebApplicationFactory<Program> CreateAuthenticatedFactory() =>
        CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultForbidScheme = TestAuthenticationHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    TestAuthenticationHandler.SchemeName,
                    _ => { });
            }));

    private static void AddSameOrigin(HttpClient client) =>
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");

    private static void AssertSecureCrossSiteCookie(
        HttpResponseMessage response,
        string cookieNamePrefix)
    {
        var cookie = GetSetCookie(response, cookieNamePrefix);
        Assert.Contains("; samesite=none", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertInsecureHttpCompatibilityCookie(
        HttpResponseMessage response,
        string cookieNamePrefix)
    {
        var cookie = GetSetCookie(response, cookieNamePrefix);
        Assert.Contains("; samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("; secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetSetCookie(HttpResponseMessage response, string cookieNamePrefix) =>
        response.Headers.GetValues("Set-Cookie").Single(cookie =>
            cookie.StartsWith(cookieNamePrefix, StringComparison.Ordinal));

    private static string CreateIdToken(
        string issuer,
        string clientId,
        string nonce,
        SecurityKey signingKey)
    {
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Audience = clientId,
            Expires = now.AddMinutes(5),
            IssuedAt = now,
            Issuer = issuer,
            NotBefore = now.AddMinutes(-1),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", "oidc-user"),
                new Claim("preferred_username", "oidc-user"),
                new Claim("nonce", nonce)
            ])
        };
        return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
    }

    private static object ServiceRequest(string name, string url, string group = "") => new
    {
        name,
        url,
        group,
        description = name,
        iconText = name[..Math.Min(2, name.Length)],
        tags = Array.Empty<string>()
    };

    private sealed record AppConfigResponse(
        IReadOnlyList<string> AuthProviders,
        bool BackupAvailable);

    private sealed record SetupStatusResponse(bool SetupRequired);

    private sealed record AuthSessionResponse(bool Authenticated, bool IsAdmin, string? Name);

    private sealed record ProblemResponse(string Title, int Status);

    private sealed record DashboardResponse(
        string Source,
        DashboardSettingsResponse Settings,
        IReadOnlyList<string> GroupOrder,
        IReadOnlyList<ServiceResponse> Services);

    private sealed record DashboardSettingsResponse(string Title);

    private sealed record ServiceResponse(string Id, string Name);

    private sealed record LayoutResponse(
        IReadOnlyList<string> ServiceIds,
        IReadOnlyList<string> GroupOrder);

    private sealed class TestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "Test";

        public TestAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Subject", out var subject))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim>
            {
                new("iss", "https://auth.example.com"),
                new("sub", subject.ToString()),
                new("provider", "authentik"),
                new(ClaimTypes.Name, subject.ToString())
            };
            if (Request.Headers.ContainsKey("X-Test-Local-Admin"))
            {
                claims.Add(new Claim("provider", AuthenticationModule.LocalAdministratorProvider));
                claims.Add(new Claim(AuthenticationModule.LocalAdministratorClaim, "true"));
                claims.Add(new Claim(
                    AuthenticationModule.LocalAdministratorSecurityStampClaim,
                    "forged"));
            }
            if (Request.Headers.TryGetValue("X-Test-Groups", out var groups))
            {
                claims.AddRange(groups
                    .ToString()
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(group => new Claim("groups", group)));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }

    private sealed class EnvironmentVariableScope : IDisposable
    {
        private readonly Dictionary<string, string?> previousValues;

        public EnvironmentVariableScope(IReadOnlyDictionary<string, string?> values)
        {
            previousValues = values.Keys.ToDictionary(
                key => key,
                Environment.GetEnvironmentVariable);

            foreach (var (key, value) in values)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }

        public void Dispose()
        {
            foreach (var (key, value) in previousValues)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }
}
