using Hopage.Api.Data;
using Hopage.Api.Models;
using Microsoft.Data.Sqlite;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Hopage.Api.Tests;

public sealed class DashboardWorkspaceTests
{
    private const string TinyPngDataUrl = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9Zl2sAAAAASUVORK5CYII=";

    [Fact]
    public void User_without_personal_dashboard_reads_default_without_creating_a_record()
    {
        var databasePath = CreateDatabasePath();
        var workspace = new DashboardWorkspace(databasePath);
        workspace.CreateService(
            DashboardTarget.Default,
            new ServiceItemRequest(
                Name: "Grafana",
                Url: "https://grafana.local",
                Group: "Observability",
                Description: "Metrics dashboards",
                IconText: "GF",
                Tags: ["metrics"]));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        var dashboard = workspace.Get(DashboardTarget.Personal(user));

        Assert.Equal("default", dashboard.Source);
        Assert.Single(dashboard.Services);
        Assert.Equal("Grafana", dashboard.Services[0].Name);

        var reopened = new DashboardWorkspace(databasePath);
        Assert.Equal("default", reopened.Get(DashboardTarget.Personal(user)).Source);
    }

    [Fact]
    public void First_personal_write_copies_the_default_and_keeps_the_default_unchanged()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        workspace.CreateService(
            DashboardTarget.Personal(user),
            Service("Immich", "https://photos.local"));

        var personal = workspace.Get(DashboardTarget.Personal(user));
        var @default = workspace.Get(DashboardTarget.Default);
        Assert.Equal("personal", personal.Source);
        Assert.Equal(["Grafana", "Immich"], personal.Services.Select(service => service.Name));
        Assert.Equal("Grafana", Assert.Single(@default.Services).Name);
    }

    [Fact]
    public void Deleting_every_personal_service_keeps_an_empty_personal_dashboard()
    {
        var databasePath = CreateDatabasePath();
        var workspace = new DashboardWorkspace(databasePath);
        var defaultService = workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        Assert.True(workspace.DeleteService(DashboardTarget.Personal(user), defaultService.Id));

        var dashboard = new DashboardWorkspace(databasePath).Get(DashboardTarget.Personal(user));
        Assert.Equal("personal", dashboard.Source);
        Assert.Empty(dashboard.Services);
    }

    [Fact]
    public void Resetting_personal_dashboard_deletes_it_and_returns_to_the_latest_default()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");
        workspace.CreateService(
            DashboardTarget.Personal(user),
            Service("Immich", "https://photos.local"));
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Prometheus", "https://prometheus.local"));

        Assert.True(workspace.ResetPersonal(user));

        var dashboard = workspace.Get(DashboardTarget.Personal(user));
        Assert.Equal("default", dashboard.Source);
        Assert.Equal(["Grafana", "Prometheus"], dashboard.Services.Select(service => service.Name));
        Assert.False(workspace.ResetPersonal(user));
    }

    [Fact]
    public void Legacy_json_is_imported_only_when_the_database_has_no_default_dashboard()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "navigation.db");
        var legacyPath = Path.Combine(directory, "services.json");
        File.WriteAllText(legacyPath, """
            {
              "version": 1,
              "settings": { "title": "Imported Lab" },
              "services": [
                {
                  "id": "grafana",
                  "name": "Grafana",
                  "url": "https://grafana.local",
                  "group": "Observability",
                  "description": "Metrics",
                  "iconText": "GF",
                  "status": "online",
                  "tags": ["metrics"]
                }
              ]
            }
            """);

        var imported = new DashboardWorkspace(databasePath, legacyPath).Get(DashboardTarget.Default);
        File.WriteAllText(legacyPath, "[]");
        var reopened = new DashboardWorkspace(databasePath, legacyPath).Get(DashboardTarget.Default);

        Assert.Equal("Imported Lab", imported.Settings.Title);
        Assert.Equal("Grafana", Assert.Single(imported.Services).Name);
        Assert.Equal("unknown", imported.Services[0].Status);
        Assert.Equal("Grafana", Assert.Single(reopened.Services).Name);
    }

    [Fact]
    public void Existing_category_data_is_discarded_during_current_shape_normalization()
    {
        var databasePath = CreateDatabasePath();
        CreateDatabaseWithCategoryData(databasePath);

        var dashboard = new DashboardWorkspace(databasePath).Get(DashboardTarget.Default);

        Assert.Equal(string.Empty, Assert.Single(dashboard.Services).Group);
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT document_json FROM dashboard_documents WHERE kind = 'default';";
        using var document = JsonDocument.Parse(Assert.IsType<string>(command.ExecuteScalar()));
        var service = document.RootElement.GetProperty("services")[0];
        Assert.Equal(2, document.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(
            [string.Empty],
            document.RootElement.GetProperty("groupOrder")
                .EnumerateArray()
                .Select(item => item.GetString()));
        Assert.Equal(string.Empty, service.GetProperty("group").GetString());
        Assert.False(service.TryGetProperty("category", out _));
    }

    [Fact]
    public void Version_one_group_document_migrates_service_and_first_seen_group_order()
    {
        var databasePath = CreateDatabasePath();
        _ = new DashboardWorkspace(databasePath);
        WriteDefaultDocument(databasePath, """
            {
              "version": 1,
              "settings": { "title": "Migrated Lab" },
              "services": [
                {
                  "id": "immich",
                  "name": "Immich",
                  "url": "https://photos.local",
                  "group": "Media",
                  "description": "Photos",
                  "iconText": "IM",
                  "tags": []
                },
                {
                  "id": "grafana",
                  "name": "Grafana",
                  "url": "https://grafana.local",
                  "group": "Observability",
                  "description": "Metrics",
                  "iconText": "GF",
                  "tags": []
                },
                {
                  "id": "plex",
                  "name": "Plex",
                  "url": "https://plex.local",
                  "group": "Media",
                  "description": "Video",
                  "iconText": "PX",
                  "tags": []
                }
              ]
            }
            """);

        var dashboard = new DashboardWorkspace(databasePath).Get(DashboardTarget.Default);

        Assert.Equal(["Immich", "Grafana", "Plex"], dashboard.Services.Select(service => service.Name));
        Assert.Equal(["Media", "Observability"], dashboard.GroupOrder);
        Assert.Contains("\"version\":2", ReadDefaultDocument(databasePath), StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_update_persists_complete_service_and_group_permutations()
    {
        var databasePath = CreateDatabasePath();
        var workspace = new DashboardWorkspace(databasePath);
        var grafana = workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local") with { Group = "Observability" });
        var immich = workspace.CreateService(
            DashboardTarget.Default,
            Service("Immich", "https://photos.local") with { Group = "Media" });
        var prometheus = workspace.CreateService(
            DashboardTarget.Default,
            Service("Prometheus", "https://prometheus.local") with { Group = "Observability" });

        var layout = workspace.UpdateLayout(
            DashboardTarget.Default,
            new DashboardLayout(
                [prometheus.Id, immich.Id, grafana.Id],
                ["Media", "Observability"]));

        Assert.Equal([prometheus.Id, immich.Id, grafana.Id], layout.ServiceIds);
        Assert.Equal(["Media", "Observability"], layout.GroupOrder);
        var reopened = new DashboardWorkspace(databasePath).Get(DashboardTarget.Default);
        Assert.Equal(["Prometheus", "Immich", "Grafana"], reopened.Services.Select(service => service.Name));
        Assert.Equal(["Media", "Observability"], reopened.GroupOrder);
    }

    [Fact]
    public void Invalid_layout_permutation_is_rejected_atomically_without_personal_copy()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var grafana = workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local") with { Group = "Observability" });
        var immich = workspace.CreateService(
            DashboardTarget.Default,
            Service("Immich", "https://photos.local") with { Group = "Media" });
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        Assert.Throws<ArgumentException>(() => workspace.UpdateLayout(
            DashboardTarget.Personal(user),
            new DashboardLayout(
                [grafana.Id, grafana.Id],
                ["Observability", "Media"])));
        Assert.Throws<ArgumentException>(() => workspace.UpdateLayout(
            DashboardTarget.Personal(user),
            new DashboardLayout(
                [grafana.Id, immich.Id],
                ["Observability", "Unknown"])));

        var dashboard = workspace.Get(DashboardTarget.Personal(user));
        Assert.Equal("default", dashboard.Source);
        Assert.Equal(["Grafana", "Immich"], dashboard.Services.Select(service => service.Name));
        Assert.Equal(["Observability", "Media"], dashboard.GroupOrder);
    }

    [Fact]
    public void Personal_layout_reorder_copies_default_without_changing_default_order()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var grafana = workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local") with { Group = "Observability" });
        var immich = workspace.CreateService(
            DashboardTarget.Default,
            Service("Immich", "https://photos.local") with { Group = "Media" });
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        workspace.UpdateLayout(
            DashboardTarget.Personal(user),
            new DashboardLayout(
                [immich.Id, grafana.Id],
                ["Media", "Observability"]));

        Assert.Equal(
            ["Immich", "Grafana"],
            workspace.Get(DashboardTarget.Personal(user)).Services.Select(service => service.Name));
        Assert.Equal(
            ["Grafana", "Immich"],
            workspace.Get(DashboardTarget.Default).Services.Select(service => service.Name));
    }

    [Fact]
    public void Service_mutations_remove_stale_groups_and_append_new_groups()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var alpha = workspace.CreateService(
            DashboardTarget.Default,
            Service("Alpha", "https://alpha.local") with { Group = "A" });
        var beta = workspace.CreateService(
            DashboardTarget.Default,
            Service("Beta", "https://beta.local") with { Group = "B" });
        workspace.UpdateLayout(
            DashboardTarget.Default,
            new DashboardLayout([alpha.Id, beta.Id], ["B", "A"]));

        workspace.UpdateService(
            DashboardTarget.Default,
            beta.Id,
            Service("Beta", "https://beta.local") with { Group = "C" });
        Assert.Equal(["A", "C"], workspace.Get(DashboardTarget.Default).GroupOrder);

        var delta = workspace.CreateService(
            DashboardTarget.Default,
            Service("Delta", "https://delta.local") with { Group = "D" });
        Assert.Equal(["A", "C", "D"], workspace.Get(DashboardTarget.Default).GroupOrder);

        Assert.True(workspace.DeleteService(DashboardTarget.Default, alpha.Id));
        Assert.Equal(["C", "D"], workspace.Get(DashboardTarget.Default).GroupOrder);
        Assert.NotNull(workspace.UpdateService(
            DashboardTarget.Default,
            delta.Id,
            Service("Delta", "https://delta.local") with { Group = string.Empty }));
        Assert.Equal(["C", string.Empty], workspace.Get(DashboardTarget.Default).GroupOrder);
    }

    [Fact]
    public void Personal_settings_change_copies_default_settings_without_changing_them()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.UpdateSettings(DashboardTarget.Default, new DashboardSettings("Shared Lab"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        workspace.UpdateSettings(DashboardTarget.Personal(user), new DashboardSettings("My Lab"));

        Assert.Equal("My Lab", workspace.Get(DashboardTarget.Personal(user)).Settings.Title);
        Assert.Equal("Shared Lab", workspace.Get(DashboardTarget.Default).Settings.Title);
    }

    [Fact]
    public void Saving_unchanged_settings_does_not_create_a_personal_dashboard()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        workspace.UpdateSettings(DashboardTarget.Personal(user), new DashboardSettings("Hopage"));

        Assert.Equal("default", workspace.Get(DashboardTarget.Personal(user)).Source);
    }

    [Fact]
    public void Invalid_icon_is_rejected_without_creating_a_personal_dashboard()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        Assert.Throws<ArgumentException>(() => workspace.CreateService(
            DashboardTarget.Personal(user),
            Service("Unsafe", "https://unsafe.local") with
            {
                IconDataUrl = "data:text/html;base64,PHNjcmlwdD4="
            }));

        Assert.Equal("default", workspace.Get(DashboardTarget.Personal(user)).Source);
    }

    [Fact]
    public void Valid_icon_is_canonicalized_and_persisted()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var payload = TinyPngDataUrl[(TinyPngDataUrl.IndexOf(',') + 1)..];

        var created = workspace.CreateService(
            DashboardTarget.Default,
            Service("Portainer", "https://portainer.local") with
            {
                IconDataUrl = $"DATA:IMAGE/PNG;BASE64,{payload[..12]}\n{payload[12..]}"
            });

        Assert.Equal(TinyPngDataUrl, created.IconDataUrl);
        Assert.Equal(TinyPngDataUrl, workspace.Get(DashboardTarget.Default).Services.Single().IconDataUrl);
    }

    [Fact]
    public void Optional_service_fields_can_be_empty()
    {
        var databasePath = CreateDatabasePath();
        var workspace = new DashboardWorkspace(databasePath);

        var created = workspace.CreateService(
            DashboardTarget.Default,
            new ServiceItemRequest(
                Name: "Dokploy",
                Url: "http://192.0.2.41:3000",
                Group: null,
                Description: null,
                IconText: null,
                Tags: null));

        Assert.Equal(string.Empty, created.Group);
        Assert.Equal(string.Empty, created.Description);
        Assert.Equal(string.Empty, created.IconText);
        Assert.Empty(created.Tags);

        var reopened = new DashboardWorkspace(databasePath).Get(DashboardTarget.Default);
        var persisted = Assert.Single(reopened.Services);
        Assert.Equal(string.Empty, persisted.Description);
        Assert.Equal(string.Empty, persisted.IconText);
    }

    [Fact]
    public void Updating_a_service_preserves_its_id_and_isolated_target()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var created = workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        var updated = workspace.UpdateService(
            DashboardTarget.Personal(user),
            created.Id,
            Service("Grafana Labs", "https://grafana.local"));

        Assert.NotNull(updated);
        Assert.Equal(created.Id, updated.Id);
        Assert.Equal("Grafana Labs", workspace.Get(DashboardTarget.Personal(user)).Services.Single().Name);
        Assert.Equal("Grafana", workspace.Get(DashboardTarget.Default).Services.Single().Name);
    }

    [Fact]
    public void Saving_an_unchanged_service_does_not_create_a_personal_dashboard()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var created = workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        var updated = workspace.UpdateService(
            DashboardTarget.Personal(user),
            created.Id,
            new ServiceItemRequest(
                created.Name,
                created.Url,
                created.Group,
                created.Description,
                created.IconText,
                created.Tags,
                created.IconDataUrl));

        Assert.NotNull(updated);
        Assert.Equal("default", workspace.Get(DashboardTarget.Personal(user)).Source);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative")]
    public void Non_http_service_url_is_rejected_without_creating_a_personal_dashboard(string url)
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        Assert.Throws<ArgumentException>(() => workspace.CreateService(
            DashboardTarget.Personal(user),
            Service("Unsafe", url)));

        Assert.Equal("default", workspace.Get(DashboardTarget.Personal(user)).Source);
    }

    [Fact]
    public void Oversized_service_field_is_rejected_without_creating_a_personal_dashboard()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        Assert.Throws<ArgumentException>(() => workspace.CreateService(
            DashboardTarget.Personal(user),
            Service(new string('n', 121), "https://safe.local")));

        Assert.Equal("default", workspace.Get(DashboardTarget.Personal(user)).Source);
    }

    [Fact]
    public void Document_size_limit_rejects_the_write_atomically()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var image = new byte[1024 * 1024];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            .CopyTo(image, 0);
        var iconDataUrl = $"data:image/png;base64,{Convert.ToBase64String(image)}";

        for (var index = 0; index < 5; index++)
        {
            workspace.CreateService(
                DashboardTarget.Default,
                Service($"Service {index}", $"https://service-{index}.local") with
                {
                    IconDataUrl = iconDataUrl
                });
        }

        Assert.Throws<ArgumentException>(() => workspace.CreateService(
            DashboardTarget.Default,
            Service("Too large", "https://too-large.local") with
            {
                IconDataUrl = iconDataUrl
            }));
        Assert.Equal(5, workspace.Get(DashboardTarget.Default).Services.Count);
    }

    [Fact]
    public void Bookmark_import_over_service_limit_is_rejected_atomically()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var bookmarks = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1><DL><p>");
        for (var index = 0; index < 257; index++)
        {
            bookmarks.Append($"<DT><A HREF=\"https://service-{index}.example.com\">Service {index}</A>");
        }
        bookmarks.Append("</DL><p>");

        Assert.Throws<ArgumentException>(() => workspace.ImportBookmarks(
            DashboardTarget.Default,
            new BookmarkImportRequest(bookmarks.ToString(), "Imported")));
        Assert.Empty(workspace.Get(DashboardTarget.Default).Services);
    }

    [Fact]
    public void Bookmark_candidate_limit_is_rejected_without_creating_personal_data()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var user = new DashboardIdentity("https://auth.example.com", "user-1");
        var bookmarks = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1><DL><p>");
        for (var index = 0; index < 1025; index++)
        {
            bookmarks.Append($"<DT><A HREF=\"https://candidate-{index}.example.com\">Candidate {index}</A>");
        }
        bookmarks.Append("</DL><p>");

        Assert.Throws<ArgumentException>(() => workspace.ImportBookmarks(
            DashboardTarget.Personal(user),
            new BookmarkImportRequest(bookmarks.ToString(), "Imported")));
        Assert.Equal("default", workspace.Get(DashboardTarget.Personal(user)).Source);
    }

    [Fact]
    public void Importing_bookmarks_copies_default_and_imports_a_url_from_a_different_group()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local"));
        var user = new DashboardIdentity("https://auth.example.com", "user-1");
        var bookmarks = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <DL><p>
                <DT><A HREF="https://grafana.local">Duplicate Grafana</A>
                <DT><A HREF="https://photos.local">Immich</A>
            </DL><p>
            """;

        var result = workspace.ImportBookmarks(
            DashboardTarget.Personal(user),
            new BookmarkImportRequest(bookmarks, "Apps"));

        Assert.Equal(2, result.Imported);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(
            ["Grafana", "Duplicate Grafana", "Immich"],
            workspace.Get(DashboardTarget.Personal(user)).Services.Select(service => service.Name));
        Assert.Equal("Grafana", workspace.Get(DashboardTarget.Default).Services.Single().Name);
    }

    [Fact]
    public void Importing_bookmarks_skips_a_group_only_when_its_name_and_links_are_identical()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local") with { Group = "Apps" });
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Immich", "https://photos.local") with { Group = "Apps" });
        var bookmarks = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <DL><p>
                <DT><H3>Exported folder name</H3>
                <DL><p>
                    <DT><A HREF="https://grafana.local">Grafana</A>
                    <DT><A HREF="https://photos.local">Immich</A>
                </DL><p>
            </DL><p>
            """;

        var result = workspace.ImportBookmarks(
            DashboardTarget.Default,
            new BookmarkImportRequest(bookmarks, "Apps"));

        Assert.Equal(0, result.Imported);
        Assert.Equal(2, result.Skipped);
        Assert.Equal(2, workspace.Get(DashboardTarget.Default).Services.Count);
    }

    [Fact]
    public void Importing_bookmarks_imports_the_entire_group_when_one_link_differs()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local") with { Group = "Apps" });
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Immich", "https://old-photos.local") with { Group = "Apps" });
        var bookmarks = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <DL><p>
                <DT><A HREF="https://grafana.local">Grafana</A>
                <DT><A HREF="https://photos.local">Immich</A>
            </DL><p>
            """;

        var result = workspace.ImportBookmarks(
            DashboardTarget.Default,
            new BookmarkImportRequest(bookmarks, "Apps"));

        Assert.Equal(2, result.Imported);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(4, workspace.Get(DashboardTarget.Default).Services.Count);
    }

    [Fact]
    public void Importing_bookmarks_imports_a_group_when_a_url_differs_only_by_case()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(
            DashboardTarget.Default,
            Service("Docs", "https://docs.local/Runbook") with { Group = "Apps" });
        var bookmarks = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <DL><p>
                <DT><A HREF="https://docs.local/runbook">Docs</A>
            </DL><p>
            """;

        var result = workspace.ImportBookmarks(
            DashboardTarget.Default,
            new BookmarkImportRequest(bookmarks, "Apps"));

        Assert.Equal(1, result.Imported);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(2, workspace.Get(DashboardTarget.Default).Services.Count);
    }

    [Fact]
    public void Importing_bookmarks_ignores_non_http_urls()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var bookmarks = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <DL><p>
                <DT><A HREF="javascript:alert(1)">Unsafe</A>
                <DT><A HREF="https://safe.local">Safe</A>
            </DL><p>
            """;

        var result = workspace.ImportBookmarks(
            DashboardTarget.Default,
            new BookmarkImportRequest(bookmarks, "Apps"));

        Assert.Equal(1, result.Imported);
        Assert.Equal("Safe", workspace.Get(DashboardTarget.Default).Services.Single().Name);
    }

    [Fact]
    public void Bookmark_export_import_preserves_groups_when_no_override_is_given()
    {
        var source = new DashboardWorkspace(CreateDatabasePath());
        source.CreateService(
            DashboardTarget.Default,
            Service("Grafana", "https://grafana.local") with
            {
                Group = "Observability"
            });
        var target = new DashboardWorkspace(CreateDatabasePath());

        target.ImportBookmarks(
            DashboardTarget.Default,
            new BookmarkImportRequest(
                source.ExportBookmarks(DashboardTarget.Default),
                Group: null));

        Assert.Equal(
            "Observability",
            target.Get(DashboardTarget.Default).Services.Single().Group);
    }

    [Fact]
    public void Archive_round_trip_preserves_default_and_each_personal_dashboard()
    {
        var source = new DashboardWorkspace(CreateDatabasePath());
        source.CreateService(DashboardTarget.Default, Service("Grafana", "https://grafana.local"));
        var user1 = new DashboardIdentity("https://auth.example.com", "user-1");
        var user2 = new DashboardIdentity("https://auth.example.com", "user-2");
        source.CreateService(DashboardTarget.Personal(user1), Service("Immich", "https://photos.local"));
        source.DeleteService(DashboardTarget.Personal(user2), "grafana");

        var target = new DashboardWorkspace(CreateDatabasePath());
        target.RestoreArchive(source.ExportArchive());

        Assert.Equal("Grafana", target.Get(DashboardTarget.Default).Services.Single().Name);
        Assert.Equal(["Grafana", "Immich"], target.Get(DashboardTarget.Personal(user1)).Services.Select(service => service.Name));
        Assert.Empty(target.Get(DashboardTarget.Personal(user2)).Services);
        Assert.Equal("personal", target.Get(DashboardTarget.Personal(user2)).Source);
    }

    [Fact]
    public void Invalid_archive_is_rejected_before_existing_data_is_deleted()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(DashboardTarget.Default, Service("Existing", "https://existing.local"));
        var archive = """
            {
              "version": 1,
              "default": {
                "version": 1,
                "settings": { "title": "Broken" },
                "services": [
                  {
                    "id": "duplicate",
                    "name": "One",
                    "url": "https://one.local",
                    "group": "",
                    "description": "One",
                    "iconText": "ON",
                    "tags": []
                  },
                  {
                    "id": "DUPLICATE",
                    "name": "Two",
                    "url": "https://two.local",
                    "group": "",
                    "description": "Two",
                    "iconText": "TW",
                    "tags": null
                  }
                ]
              },
              "users": []
            }
            """;

        Assert.Throws<InvalidDataException>(() => workspace.RestoreArchive(archive));

        Assert.Equal("Existing", workspace.Get(DashboardTarget.Default).Services.Single().Name);
    }

    [Fact]
    public void Incomplete_archive_is_rejected_before_existing_data_is_deleted()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(DashboardTarget.Default, Service("Existing", "https://existing.local"));
        string[] incompleteArchives =
        [
            """{"version":1,"default":{"version":1,"settings":{"title":"Broken"},"services":[]}}""",
            """{"version":1,"default":{"version":1,"services":[]},"users":[]}""",
            """{"version":1,"default":{"version":1,"settings":{"title":""},"services":[]},"users":[]}""",
            """{"version":1,"default":{"version":1,"settings":{"title":"Broken"}},"users":[]}"""
        ];

        foreach (var archive in incompleteArchives)
        {
            Assert.Throws<InvalidDataException>(() => workspace.RestoreArchive(archive));
            Assert.Equal("Existing", workspace.Get(DashboardTarget.Default).Services.Single().Name);
        }
    }

    [Fact]
    public void Archive_with_non_route_safe_service_id_is_rejected_atomically()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        workspace.CreateService(DashboardTarget.Default, Service("Existing", "https://existing.local"));
        var archive = """
            {
              "version": 1,
              "default": {
                "version": 1,
                "settings": { "title": "Broken" },
                "services": [
                  {
                    "id": "foo/bar",
                    "name": "Unsafe route",
                    "url": "https://safe.local",
                    "group": "",
                    "description": "Unsafe route",
                    "iconText": "UR",
                    "tags": []
                  }
                ]
              },
              "users": []
            }
            """;

        Assert.Throws<InvalidDataException>(() => workspace.RestoreArchive(archive));
        Assert.Equal("Existing", workspace.Get(DashboardTarget.Default).Services.Single().Name);
    }

    [Fact]
    public void Same_subject_from_different_issuers_has_separate_personal_dashboards()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var first = new DashboardIdentity("https://auth-one.example.com", "user-1");
        var second = new DashboardIdentity("https://auth-two.example.com", "user-1");

        workspace.CreateService(DashboardTarget.Personal(first), Service("Grafana", "https://grafana.local"));
        workspace.CreateService(DashboardTarget.Personal(second), Service("Immich", "https://photos.local"));

        Assert.Equal("Grafana", workspace.Get(DashboardTarget.Personal(first)).Services.Single().Name);
        Assert.Equal("Immich", workspace.Get(DashboardTarget.Personal(second)).Services.Single().Name);
    }

    [Fact]
    public async Task Concurrent_first_writes_for_one_user_preserve_both_changes()
    {
        var workspace = new DashboardWorkspace(CreateDatabasePath());
        var user = new DashboardIdentity("https://auth.example.com", "user-1");

        await Task.WhenAll(
            Task.Run(() => workspace.CreateService(
                DashboardTarget.Personal(user),
                Service("Grafana", "https://grafana.local"))),
            Task.Run(() => workspace.CreateService(
                DashboardTarget.Personal(user),
                Service("Immich", "https://photos.local"))));

        Assert.Equal(
            ["Grafana", "Immich"],
            workspace.Get(DashboardTarget.Personal(user)).Services
                .Select(service => service.Name)
                .OrderBy(name => name));
    }

    private static string CreateDatabasePath() => Path.Combine(
        Path.GetTempPath(),
        Guid.NewGuid().ToString("N"),
        "navigation.db");

    private static void CreateDatabaseWithCategoryData(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE dashboard_documents (
                kind TEXT NOT NULL,
                issuer TEXT NOT NULL,
                subject TEXT NOT NULL,
                document_json TEXT NOT NULL,
                PRIMARY KEY (kind, issuer, subject)
            );
            INSERT INTO dashboard_documents (kind, issuer, subject, document_json)
            VALUES ('default', '', '', '{
              "version": 1,
              "settings": { "title": "Existing Lab" },
              "services": [{
                "id": "grafana",
                "name": "Grafana",
                "url": "https://grafana.local",
                "category": "Observability",
                "description": "Metrics",
                "iconText": "GF",
                "tags": []
              }]
            }');
            """;
        command.ExecuteNonQuery();
    }

    private static void WriteDefaultDocument(string databasePath, string documentJson)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE dashboard_documents
            SET document_json = $document
            WHERE kind = 'default' AND issuer = '' AND subject = '';
            """;
        command.Parameters.AddWithValue("$document", documentJson);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static string ReadDefaultDocument(string databasePath)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT document_json
            FROM dashboard_documents
            WHERE kind = 'default' AND issuer = '' AND subject = '';
            """;
        return Assert.IsType<string>(command.ExecuteScalar());
    }

    private static ServiceItemRequest Service(string name, string url) => new(
        Name: name,
        Url: url,
        Group: string.Empty,
        Description: name,
        IconText: name[..Math.Min(2, name.Length)],
        Tags: []);
}
