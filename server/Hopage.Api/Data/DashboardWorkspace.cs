using Microsoft.Data.Sqlite;
using Hopage.Api.Models;
using System.Text;
using System.Text.Json;

namespace Hopage.Api.Data;

public sealed class DashboardTarget
{
    private DashboardTarget(DashboardIdentity? identity)
    {
        Identity = identity;
    }

    public DashboardIdentity? Identity { get; }
    public bool IsDefault => Identity is null;

    public static DashboardTarget Default { get; } = new(null);

    public static DashboardTarget Personal(DashboardIdentity identity) =>
        new(identity ?? throw new ArgumentNullException(nameof(identity)));
}

public sealed class DashboardWorkspace
{
    private const int CurrentDocumentVersion = 2;
    private const string DefaultTitle = "Hopage";
    private const int MaxServicesPerDocument = 256;
    private const int MaxPersonalDashboards = 1000;
    private const int MaxDocumentBytes = 8 * 1024 * 1024;
    private const int MaxWorkspaceBytes = 40 * 1024 * 1024;
    private const int MaxArchiveBytes = 50 * 1024 * 1024;
    private const int MaxBookmarkImportBytes = 5 * 1024 * 1024;
    private const int MaxBookmarkLinks = 1024;
    private const int MaxTitleCharacters = 80;
    private const int MaxNameCharacters = 120;
    private const int MaxUrlCharacters = 2048;
    private const int MaxGroupCharacters = 120;
    private const int MaxDescriptionCharacters = 1000;
    private const int MaxIconTextCharacters = 4;
    private const int MaxTagsPerService = 32;
    private const int MaxTagCharacters = 64;
    private const int MaxServiceIdCharacters = 128;
    private const int MaxIconBytes = 1024 * 1024;
    private const int MaxIconBase64Characters = ((MaxIconBytes + 2) / 3) * 4;
    private const string PngIconPrefix = "data:image/png;base64,";
    private const string JpegIconPrefix = "data:image/jpeg;base64,";
    private const string WebpIconPrefix = "data:image/webp;base64,";
    private const string GifIconPrefix = "data:image/gif;base64,";
    private static readonly string[] AllowedIconPrefixes =
    [
        PngIconPrefix,
        JpegIconPrefix,
        WebpIconPrefix,
        GifIconPrefix
    ];
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] RiffSignature = [0x52, 0x49, 0x46, 0x46];
    private static readonly byte[] WebpSignature = [0x57, 0x45, 0x42, 0x50];
    private static readonly byte[] Gif87aSignature = [0x47, 0x49, 0x46, 0x38, 0x37, 0x61];
    private static readonly byte[] Gif89aSignature = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string connectionString;

    public DashboardWorkspace(string databasePath, string? legacyServicesPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
            DefaultTimeout = 5
        }.ToString();
        Initialize(legacyServicesPath);
    }

    public DashboardSnapshot Get(DashboardTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var connection = OpenConnection();
        var defaultRow = ReadRow(connection, DashboardTarget.Default)
            ?? throw new InvalidDataException("The default dashboard is missing.");

        if (target.IsDefault)
        {
            return ToSnapshot(defaultRow, "default");
        }

        var personalRow = ReadRow(connection, target);
        return personalRow is null
            ? ToSnapshot(defaultRow, "default")
            : ToSnapshot(personalRow, "personal");
    }

    public ServiceItem CreateService(DashboardTarget target, ServiceItemRequest request)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(request);
        return Mutate(target, document =>
        {
            var ids = new ServiceIdAllocator(document.Services.Select(service => service.Id));
            var stored = ToStoredService(ids.Allocate(request.Name), request);
            return Mutation<ServiceItem>.ChangedTo(
                WithServices(document, [.. document.Services, stored]),
                ToServiceItem(stored));
        });
    }

    public bool DeleteService(DashboardTarget target, string id)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Mutate(target, document =>
        {
            var remaining = document.Services
                .Where(service => !service.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return remaining.Length == document.Services.Count
                ? Mutation<bool>.Unchanged(false)
                : Mutation<bool>.ChangedTo(WithServices(document, remaining), true);
        });
    }

    public ServiceItem? UpdateService(
        DashboardTarget target,
        string id,
        ServiceItemRequest request)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(request);
        return Mutate(target, document =>
        {
            var index = document.Services
                .Select((service, index) => (service, index))
                .FirstOrDefault(item => item.service.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (index.service is null)
            {
                return Mutation<ServiceItem?>.Unchanged(null);
            }

            var updated = ToStoredService(index.service.Id, request);
            if (StoredServicesEqual(index.service, updated))
            {
                return Mutation<ServiceItem?>.Unchanged(ToServiceItem(index.service));
            }

            var services = document.Services.ToArray();
            services[index.index] = updated;
            return Mutation<ServiceItem?>.ChangedTo(
                WithServices(document, services),
                ToServiceItem(updated));
        });
    }

    public DashboardLayout UpdateLayout(DashboardTarget target, DashboardLayout layout)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(layout);
        return Mutate(target, document =>
        {
            var serviceIds = layout.ServiceIds
                ?? throw new ArgumentException("Service IDs are required.", nameof(layout));
            var groupOrder = layout.GroupOrder
                ?? throw new ArgumentException("Group order is required.", nameof(layout));
            var servicesById = document.Services.ToDictionary(
                service => service.Id,
                StringComparer.OrdinalIgnoreCase);
            if (serviceIds.Count != servicesById.Count ||
                serviceIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serviceIds.Count ||
                serviceIds.Any(id => string.IsNullOrWhiteSpace(id) || !servicesById.ContainsKey(id)))
            {
                throw new ArgumentException(
                    "Service IDs must contain every current service exactly once.",
                    nameof(layout));
            }

            var currentGroups = GetServiceGroups(document.Services);
            if (!IsExactGroupOrder(groupOrder, currentGroups))
            {
                throw new ArgumentException(
                    "Group order must contain every current group exactly once.",
                    nameof(layout));
            }

            var services = serviceIds.Select(id => servicesById[id]).ToArray();
            var normalized = document with
            {
                Services = services,
                GroupOrder = groupOrder.ToArray()
            };
            var result = new DashboardLayout(
                services.Select(service => service.Id).ToArray(),
                normalized.GroupOrder);
            return document.Services.Select(service => service.Id).SequenceEqual(result.ServiceIds) &&
                (document.GroupOrder ?? []).SequenceEqual(result.GroupOrder, StringComparer.Ordinal)
                ? Mutation<DashboardLayout>.Unchanged(result)
                : Mutation<DashboardLayout>.ChangedTo(normalized, result);
        });
    }

    public DashboardSettings UpdateSettings(DashboardTarget target, DashboardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(settings);
        var updated = new DashboardSettings(Required(
            settings.Title,
            nameof(settings.Title),
            MaxTitleCharacters));
        return Mutate(target, document => document.Settings == updated
            ? Mutation<DashboardSettings>.Unchanged(document.Settings)
            : Mutation<DashboardSettings>.ChangedTo(
                document with { Settings = updated },
                updated));
    }

    public BookmarkImportResult ImportBookmarks(
        DashboardTarget target,
        BookmarkImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(request);
        var bookmarkContent = request.Content ?? string.Empty;
        if (Encoding.UTF8.GetByteCount(bookmarkContent) > MaxBookmarkImportBytes)
        {
            throw new ArgumentException(
                $"Bookmark import exceeds the {MaxBookmarkImportBytes}-byte limit.",
                nameof(request));
        }
        var bookmarks = BookmarkDocument.Parse(bookmarkContent, MaxBookmarkLinks);

        return Mutate(target, document =>
        {
            var services = document.Services.ToList();
            var ids = new ServiceIdAllocator(services.Select(service => service.Id));
            var imported = 0;
            var skipped = 0;
            var overrideGroup = request.Group?.Trim() ?? string.Empty;
            var importGroups = bookmarks.GroupBy(
                bookmark => string.IsNullOrWhiteSpace(overrideGroup)
                    ? bookmark.Folder
                    : overrideGroup,
                StringComparer.Ordinal);

            foreach (var importGroup in importGroups)
            {
                var groupBookmarks = importGroup.ToArray();
                var existingGroup = services
                    .Where(service => service.Group.Equals(
                        importGroup.Key,
                        StringComparison.Ordinal))
                    .ToArray();
                if (BookmarkGroupsEqual(existingGroup, groupBookmarks))
                {
                    skipped += groupBookmarks.Length;
                    continue;
                }

                foreach (var bookmark in groupBookmarks)
                {
                    if (services.Count >= MaxServicesPerDocument)
                    {
                        throw new ArgumentException(
                            $"A dashboard can contain at most {MaxServicesPerDocument} services.",
                            nameof(request));
                    }

                    var service = ToStoredService(
                        ids.Allocate(bookmark.Title),
                        new ServiceItemRequest(
                            Name: bookmark.Title,
                            Url: bookmark.Url,
                            Group: importGroup.Key,
                            Description: "Imported from browser bookmarks",
                            IconText: BookmarkDocument.CreateIconText(bookmark.Title),
                            Tags: string.IsNullOrWhiteSpace(bookmark.Folder)
                                ? ["imported"]
                                : ["imported", bookmark.Folder]));
                    services.Add(service);
                    imported++;
                }
            }

            var result = new BookmarkImportResult(imported, skipped);
            return imported == 0
                ? Mutation<BookmarkImportResult>.Unchanged(result)
                : Mutation<BookmarkImportResult>.ChangedTo(
                    WithServices(document, services),
                    result);
        });
    }

    public string ExportBookmarks(DashboardTarget target) =>
        BookmarkDocument.Export(Get(target).Services);

    public string ExportArchive()
    {
        using var connection = OpenConnection();
        var rows = ReadAllRows(connection);
        var defaultRow = rows.SingleOrDefault(row => row.Kind == "default")
            ?? throw new InvalidDataException("The default dashboard is missing.");
        var archive = new DashboardArchive(
            Version: 1,
            Default: ParseDocument(defaultRow.DocumentJson),
            Users: rows
                .Where(row => row.Kind == "user")
                .Select(row => new PersonalDashboardArchive(
                    row.Issuer,
                    row.Subject,
                    ParseDocument(row.DocumentJson)))
                .ToArray());
        var serialized = JsonSerializer.Serialize(archive, JsonOptions);
        if (Encoding.UTF8.GetByteCount(serialized) > MaxArchiveBytes)
        {
            throw new InvalidDataException(
                $"Dashboard archive exceeds the {MaxArchiveBytes}-byte limit.");
        }

        return serialized;
    }

    public void RestoreArchive(string archiveJson)
    {
        if (string.IsNullOrWhiteSpace(archiveJson))
        {
            throw new InvalidDataException("Dashboard archive is empty.");
        }

        if (Encoding.UTF8.GetByteCount(archiveJson) > MaxArchiveBytes)
        {
            throw new InvalidDataException(
                $"Dashboard archive exceeds the {MaxArchiveBytes}-byte limit.");
        }

        var archive = JsonSerializer.Deserialize<DashboardArchive>(archiveJson, JsonOptions)
            ?? throw new InvalidDataException("Dashboard archive could not be read.");
        if (archive.Version != 1 || archive.Default is null || archive.Users is null)
        {
            throw new InvalidDataException($"Unsupported dashboard archive version: {archive.Version}.");
        }

        var defaultDocument = ParseDocument(SerializeDocument(archive.Default));
        var users = archive.Users
            .Select(NormalizeArchiveUser)
            .ToArray();
        if (users.Length > MaxPersonalDashboards)
        {
            throw new InvalidDataException(
                $"Dashboard archive exceeds the {MaxPersonalDashboards}-user limit.");
        }
        if (users
            .GroupBy(user => (user.Issuer, user.Subject))
            .Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("Dashboard archive contains duplicate users.");
        }


        EnsureRestoredWorkspaceWithinLimit(defaultDocument, users);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM dashboard_documents;";
            delete.ExecuteNonQuery();
        }

        WriteRow(connection, transaction, new DashboardRow(
            "default",
            string.Empty,
            string.Empty,
            SerializeDocument(defaultDocument)));
        foreach (var user in users)
        {
            WriteRow(connection, transaction, new DashboardRow(
                "user",
                user.Issuer,
                user.Subject,
                SerializeDocument(user.Document)));
        }

        transaction.Commit();
    }

    public bool ResetPersonal(DashboardIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DELETE FROM dashboard_documents
            WHERE kind = 'user' AND issuer = $issuer AND subject = $subject;
            """;
        command.Parameters.AddWithValue("$issuer", identity.Issuer);
        command.Parameters.AddWithValue("$subject", identity.Subject);
        var deleted = command.ExecuteNonQuery() > 0;
        transaction.Commit();
        return deleted;
    }

    private T Mutate<T>(
        DashboardTarget target,
        Func<DashboardDocument, Mutation<T>> mutate)
    {
        using var connection = OpenConnection();
        // Hold one write lock across copy-on-write so concurrent first edits cannot overwrite each other.
        using var transaction = connection.BeginTransaction(deferred: false);
        var defaultRow = ReadRow(connection, DashboardTarget.Default, transaction)
            ?? throw new InvalidDataException("The default dashboard is missing.");
        var existingRow = target.IsDefault
            ? defaultRow
            : ReadRow(connection, target, transaction);
        var row = existingRow ?? new DashboardRow(
                Kind: "user",
                Issuer: target.Identity!.Issuer,
                Subject: target.Identity.Subject,
                DocumentJson: defaultRow.DocumentJson);
        var mutation = mutate(ParsePersistedDocument(row.DocumentJson));
        if (!mutation.Changed)
        {
            return mutation.Result;
        }

        var documentJson = SerializeWritableDocument(mutation.Document!);
        EnsureMutationWithinWorkspaceLimits(
            connection,
            transaction,
            target,
            existingRow,
            documentJson);
        WriteRow(connection, transaction, row with { DocumentJson = documentJson });
        transaction.Commit();
        return mutation.Result;
    }

    private void Initialize(string? legacyServicesPath)
    {
        using var connection = OpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS dashboard_documents (
                    kind TEXT NOT NULL,
                    issuer TEXT NOT NULL,
                    subject TEXT NOT NULL,
                    document_json TEXT NOT NULL,
                    PRIMARY KEY (kind, issuer, subject),
                    CHECK (kind IN ('default', 'user')),
                    CHECK (
                        (kind = 'default' AND issuer = '' AND subject = '') OR
                        (kind = 'user' AND issuer <> '' AND subject <> '')
                    )
                );
                """;
            command.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction(deferred: false);
        if (ReadRow(connection, DashboardTarget.Default, transaction) is not null)
        {
            var rows = ReadAllRows(connection, transaction);
            var normalizedRows = new List<DashboardRow>(rows.Count);
            foreach (var row in rows)
            {
                // Normalize the full stored shape once at startup so ordinary reads can avoid
                // re-decoding icons and never expose null for omitted optional fields.
                var normalizedRow = row with
                {
                    DocumentJson = SerializeDocument(ParseDocument(row.DocumentJson))
                };
                if (!normalizedRow.DocumentJson.Equals(row.DocumentJson, StringComparison.Ordinal))
                {
                    WriteRow(connection, transaction, normalizedRow);
                }
                normalizedRows.Add(normalizedRow);
            }
            EnsureExistingWorkspaceWithinLimit(normalizedRows);

            transaction.Commit();
            return;
        }

        var initialDocument = !string.IsNullOrWhiteSpace(legacyServicesPath) && File.Exists(legacyServicesPath)
            ? ParseDocument(File.ReadAllText(legacyServicesPath))
            : new DashboardDocument(
                CurrentDocumentVersion,
                new DashboardSettings(DefaultTitle),
                [],
                []);
        WriteRow(connection, transaction, new DashboardRow(
            Kind: "default",
            Issuer: string.Empty,
            Subject: string.Empty,
            DocumentJson: SerializeWritableDocument(initialDocument)));
        transaction.Commit();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static DashboardRow? ReadRow(
        SqliteConnection connection,
        DashboardTarget target,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT kind, issuer, subject, document_json
            FROM dashboard_documents
            WHERE kind = $kind AND issuer = $issuer AND subject = $subject;
            """;
        command.Parameters.AddWithValue("$kind", target.IsDefault ? "default" : "user");
        command.Parameters.AddWithValue("$issuer", target.Identity?.Issuer ?? string.Empty);
        command.Parameters.AddWithValue("$subject", target.Identity?.Subject ?? string.Empty);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new DashboardRow(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3));
    }

    private static IReadOnlyList<DashboardRow> ReadAllRows(
        SqliteConnection connection,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT kind, issuer, subject, document_json
            FROM dashboard_documents
            ORDER BY kind, issuer, subject;
            """;
        using var reader = command.ExecuteReader();
        var rows = new List<DashboardRow>();
        while (reader.Read())
        {
            rows.Add(new DashboardRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3)));
        }

        return rows;
    }

    private static void WriteRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DashboardRow row)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO dashboard_documents (
                kind, issuer, subject, document_json)
            VALUES ($kind, $issuer, $subject, $documentJson)
            ON CONFLICT(kind, issuer, subject) DO UPDATE SET
                document_json = excluded.document_json;
            """;
        command.Parameters.AddWithValue("$kind", row.Kind);
        command.Parameters.AddWithValue("$issuer", row.Issuer);
        command.Parameters.AddWithValue("$subject", row.Subject);
        command.Parameters.AddWithValue("$documentJson", row.DocumentJson);
        command.ExecuteNonQuery();
    }

    private static void EnsureMutationWithinWorkspaceLimits(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DashboardTarget target,
        DashboardRow? existingRow,
        string documentJson)
    {
        if (!target.IsDefault && existingRow is null)
        {
            using var count = connection.CreateCommand();
            count.Transaction = transaction;
            count.CommandText = "SELECT COUNT(*) FROM dashboard_documents WHERE kind = 'user';";
            if (Convert.ToInt32(count.ExecuteScalar()) >= MaxPersonalDashboards)
            {
                throw new ArgumentException(
                    $"The workspace already contains {MaxPersonalDashboards} personal dashboards.");
            }
        }

        using var size = connection.CreateCommand();
        size.Transaction = transaction;
        size.CommandText = "SELECT COALESCE(SUM(length(CAST(document_json AS BLOB))), 0) FROM dashboard_documents;";
        var currentBytes = Convert.ToInt64(size.ExecuteScalar());
        var replacedBytes = existingRow is null
            ? 0
            : Encoding.UTF8.GetByteCount(existingRow.DocumentJson);
        var nextBytes = checked(
            currentBytes - replacedBytes + Encoding.UTF8.GetByteCount(documentJson));
        if (nextBytes > MaxWorkspaceBytes)
        {
            throw new ArgumentException(
                $"Workspace data exceeds the {MaxWorkspaceBytes}-byte limit.");
        }
    }

    private static void EnsureExistingWorkspaceWithinLimit(
        IReadOnlyList<DashboardRow> rows)
    {
        var users = rows.Where(row => row.Kind == "user").ToArray();
        if (users.Length > MaxPersonalDashboards)
        {
            throw new InvalidDataException(
                $"Workspace exceeds the {MaxPersonalDashboards}-user limit.");
        }

        foreach (var user in users)
        {
            try
            {
                _ = new DashboardIdentity(user.Issuer, user.Subject);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException("Workspace contains an invalid user identity.", exception);
            }
        }

        var totalBytes = rows.Sum(row => (long)Encoding.UTF8.GetByteCount(row.DocumentJson));
        if (totalBytes > MaxWorkspaceBytes)
        {
            throw new InvalidDataException(
                $"Workspace exceeds the {MaxWorkspaceBytes}-byte limit.");
        }
    }

    private static void EnsureRestoredWorkspaceWithinLimit(
        DashboardDocument defaultDocument,
        IReadOnlyList<PersonalDashboardArchive> users)
    {
        var totalBytes = (long)Encoding.UTF8.GetByteCount(SerializeDocument(defaultDocument));
        totalBytes += users.Sum(user =>
            (long)Encoding.UTF8.GetByteCount(SerializeDocument(user.Document)));
        if (totalBytes > MaxWorkspaceBytes)
        {
            throw new InvalidDataException(
                $"Dashboard archive exceeds the {MaxWorkspaceBytes}-byte workspace limit.");
        }
    }

    private static DashboardSnapshot ToSnapshot(
        DashboardRow selected,
        string source)
    {
        var document = ParsePersistedDocument(selected.DocumentJson);
        return new DashboardSnapshot(
            source,
            document.Settings,
            document.GroupOrder ?? [],
            document.Services.Select(ToServiceItem).ToArray());
    }

    private static string SerializeDocument(DashboardDocument document) =>
        JsonSerializer.Serialize(document, JsonOptions);

    private static string SerializeWritableDocument(DashboardDocument document)
    {
        if (document.Services.Count > MaxServicesPerDocument)
        {
            throw new ArgumentException(
                $"A dashboard can contain at most {MaxServicesPerDocument} services.",
                nameof(document));
        }

        var serialized = SerializeDocument(document);
        if (Encoding.UTF8.GetByteCount(serialized) > MaxDocumentBytes)
        {
            throw new ArgumentException(
                $"Dashboard data exceeds the {MaxDocumentBytes}-byte limit.",
                nameof(document));
        }

        return serialized;
    }

    private static DashboardDocument ParseDocument(string json)
    {
        var document = DeserializeDocument(json);
        if (document.Settings is null || document.Services is null)
        {
            throw new InvalidDataException("Dashboard document must contain settings and services.");
        }

        var title = RequiredStored(
            document.Settings.Title,
            "settings.title",
            MaxTitleCharacters);
        var rawServices = document.Services;
        if (rawServices.Count > MaxServicesPerDocument)
        {
            throw new InvalidDataException(
                $"Dashboard document exceeds the {MaxServicesPerDocument}-service limit.");
        }

        var services = rawServices
            .Select(NormalizeStoredService)
            .ToArray();
        EnsureUniqueServiceIds(services);

        var groups = GetServiceGroups(services);
        var groupOrder = document.Version == CurrentDocumentVersion && document.GroupOrder is not null
            ? ValidateStoredGroupOrder(document.GroupOrder, groups)
            : groups;
        var normalized = new DashboardDocument(
            CurrentDocumentVersion,
            new DashboardSettings(title),
            services,
            groupOrder);
        if (Encoding.UTF8.GetByteCount(SerializeDocument(normalized)) > MaxDocumentBytes)
        {
            throw new InvalidDataException(
                $"Dashboard document exceeds the {MaxDocumentBytes}-byte limit.");
        }

        return normalized;
    }

    private static DashboardDocument ParsePersistedDocument(string json)
    {
        // SQLite rows are normalized before commit; ordinary reads only check the stored shape so
        // uploaded base64 icons are not decoded again on every dashboard refresh.
        var document = DeserializeDocument(json);
        if (document.Settings is null || document.Services is null)
        {
            throw new InvalidDataException("Persisted dashboard data is incomplete.");
        }

        return document;
    }

    private static DashboardDocument DeserializeDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Dashboard document is empty.");
        }

        DashboardDocument document;
        try
        {
            document = JsonSerializer.Deserialize<DashboardDocument>(json, JsonOptions)
                ?? throw new InvalidDataException("Dashboard document could not be read.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Dashboard document could not be read.", exception);
        }
        if (document.Version is not 1 && document.Version != CurrentDocumentVersion)
        {
            throw new InvalidDataException($"Unsupported dashboard document version: {document.Version}.");
        }

        return document;
    }

    private static void EnsureUniqueServiceIds(IReadOnlyList<StoredService> services)
    {
        if (services.GroupBy(service => service.Id, StringComparer.OrdinalIgnoreCase)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidDataException("Dashboard document contains duplicate service IDs.");
        }
    }

    private static DashboardDocument WithServices(
        DashboardDocument document,
        IReadOnlyList<StoredService> services)
    {
        var groups = GetServiceGroups(services);
        var ordered = (document.GroupOrder ?? [])
            .Where(group => groups.Contains(group, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        ordered.AddRange(groups.Where(group => !ordered.Contains(group, StringComparer.Ordinal)));
        return document with
        {
            Version = CurrentDocumentVersion,
            Services = services,
            GroupOrder = ordered
        };
    }

    private static string[] GetServiceGroups(IReadOnlyList<StoredService> services) =>
        services
            .Select(service => service.Group)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static bool BookmarkGroupsEqual(
        IReadOnlyList<StoredService> existing,
        IReadOnlyList<BookmarkLink> imported)
    {
        if (existing.Count != imported.Count)
        {
            return false;
        }

        var unmatched = existing.ToList();
        foreach (var bookmark in imported)
        {
            var match = unmatched.FindIndex(service =>
                service.Name.Equals(bookmark.Title, StringComparison.Ordinal) &&
                service.Url.Equals(bookmark.Url, StringComparison.Ordinal));
            if (match < 0)
            {
                return false;
            }

            unmatched.RemoveAt(match);
        }

        return true;
    }

    private static IReadOnlyList<string> ValidateStoredGroupOrder(
        IReadOnlyList<string> groupOrder,
        IReadOnlyList<string> currentGroups)
    {
        var normalized = groupOrder
            .Select((group, index) => OptionalStored(
                group,
                $"groupOrder[{index}]",
                MaxGroupCharacters))
            .ToArray();
        return IsExactGroupOrder(normalized, currentGroups)
            ? normalized
            : throw new InvalidDataException(
                "Dashboard group order must contain every service group exactly once.");
    }

    private static bool IsExactGroupOrder(
        IReadOnlyList<string> groupOrder,
        IReadOnlyList<string> currentGroups) =>
        groupOrder.Count == currentGroups.Count &&
        groupOrder.Distinct(StringComparer.Ordinal).Count() == groupOrder.Count &&
        groupOrder.All(group => currentGroups.Contains(group, StringComparer.Ordinal));

    private static StoredService ToStoredService(string id, ServiceItemRequest request) =>
        new(
            Required(id, nameof(id), MaxServiceIdCharacters),
            Required(request.Name, nameof(request.Name), MaxNameCharacters),
            RequiredHttpUrl(request.Url, nameof(request.Url)),
            Optional(request.Group, nameof(request.Group), MaxGroupCharacters),
            Optional(
                request.Description,
                nameof(request.Description),
                MaxDescriptionCharacters),
            Optional(request.IconText, nameof(request.IconText), MaxIconTextCharacters)
                .ToUpperInvariant(),
            NormalizeTags(request.Tags),
            NormalizeIconDataUrl(request.IconDataUrl));

    private static IReadOnlyList<string> NormalizeTags(IReadOnlyList<string>? tags)
    {
        var normalized = (tags ?? [])
            .Select(tag => Optional(tag, nameof(tags), MaxTagCharacters))
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return normalized.Length <= MaxTagsPerService
            ? normalized
            : throw new ArgumentException(
                $"A service can contain at most {MaxTagsPerService} tags.",
                nameof(tags));
    }

    private static IReadOnlyList<string> NormalizeStoredTags(
        IReadOnlyList<string>? tags,
        int serviceIndex)
    {
        var normalized = (tags ?? [])
            .Select((tag, tagIndex) => OptionalStored(
                tag,
                $"services[{serviceIndex}].tags[{tagIndex}]",
                MaxTagCharacters))
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return normalized.Length <= MaxTagsPerService
            ? normalized
            : throw new InvalidDataException(
                $"services[{serviceIndex}].tags exceeds the {MaxTagsPerService}-tag limit.");
    }

    private static PersonalDashboardArchive NormalizeArchiveUser(
        PersonalDashboardArchive? user,
        int index)
    {
        if (user is null)
        {
            throw new InvalidDataException($"Dashboard archive user at index {index} is null.");
        }

        DashboardIdentity identity;
        try
        {
            identity = new DashboardIdentity(user.Issuer, user.Subject);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException(
                $"Dashboard archive user at index {index} has an invalid identity.",
                exception);
        }

        if (user.Document is null)
        {
            throw new InvalidDataException(
                $"Dashboard archive user at index {index} has no document.");
        }

        return new PersonalDashboardArchive(
            identity.Issuer,
            identity.Subject,
            ParseDocument(SerializeDocument(user.Document)));
    }

    private static StoredService NormalizeStoredService(StoredService? service, int index)
    {
        if (service is null)
        {
            throw new InvalidDataException($"Dashboard service at index {index} is null.");
        }

        string? iconDataUrl;
        try
        {
            iconDataUrl = NormalizeIconDataUrl(service.IconDataUrl);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException(
                $"Dashboard service at index {index} has an invalid icon.",
                exception);
        }

        return new StoredService(
            RequiredStoredId(service.Id, $"services[{index}].id"),
            RequiredStored(
                service.Name,
                $"services[{index}].name",
                MaxNameCharacters),
            RequiredStoredHttpUrl(service.Url, $"services[{index}].url"),
            OptionalStored(
                service.Group,
                $"services[{index}].group",
                MaxGroupCharacters),
            OptionalStored(
                service.Description,
                $"services[{index}].description",
                MaxDescriptionCharacters),
            OptionalStored(
                    service.IconText,
                    $"services[{index}].iconText",
                    MaxIconTextCharacters)
                .ToUpperInvariant(),
            NormalizeStoredTags(service.Tags, index),
            iconDataUrl);
    }

    private static bool StoredServicesEqual(StoredService left, StoredService right) =>
        left.Id.Equals(right.Id, StringComparison.Ordinal) &&
        left.Name.Equals(right.Name, StringComparison.Ordinal) &&
        left.Url.Equals(right.Url, StringComparison.Ordinal) &&
        left.Group.Equals(right.Group, StringComparison.Ordinal) &&
        left.Description.Equals(right.Description, StringComparison.Ordinal) &&
        left.IconText.Equals(right.IconText, StringComparison.Ordinal) &&
        string.Equals(left.IconDataUrl, right.IconDataUrl, StringComparison.Ordinal) &&
        left.Tags.SequenceEqual(right.Tags, StringComparer.Ordinal);

    private static ServiceItem ToServiceItem(StoredService service) =>
        new(
            service.Id,
            service.Name,
            service.Url,
            service.Group,
            service.Description,
            service.IconText,
            "unknown",
            service.Tags,
            service.IconDataUrl);

    private static string? NormalizeIconDataUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim();
        var prefix = AllowedIconPrefixes.FirstOrDefault(candidate =>
            normalized.StartsWith(candidate, StringComparison.OrdinalIgnoreCase));
        if (prefix is null)
        {
            throw new ArgumentException(
                "IconDataUrl must be a base64 PNG, JPEG, WebP, or GIF image.",
                nameof(value));
        }

        var payload = normalized[prefix.Length..];
        if (payload.Length > MaxIconBase64Characters)
        {
            throw new ArgumentException($"IconDataUrl exceeds the {MaxIconBytes}-byte limit.", nameof(value));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(payload);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException("IconDataUrl contains invalid base64 data.", nameof(value), exception);
        }

        if (bytes.Length > MaxIconBytes)
        {
            throw new ArgumentException($"IconDataUrl exceeds the {MaxIconBytes}-byte limit.", nameof(value));
        }

        if (!HasExpectedImageSignature(prefix, bytes))
        {
            throw new ArgumentException(
                "IconDataUrl contents do not match the declared image format.",
                nameof(value));
        }

        return prefix + Convert.ToBase64String(bytes);
    }

    private static bool HasExpectedImageSignature(string prefix, ReadOnlySpan<byte> bytes) =>
        prefix switch
        {
            PngIconPrefix => bytes.StartsWith(PngSignature),
            JpegIconPrefix => bytes.StartsWith(JpegSignature),
            WebpIconPrefix => bytes.Length >= 12 &&
                              bytes[..4].SequenceEqual(RiffSignature) &&
                              bytes.Slice(8, 4).SequenceEqual(WebpSignature),
            GifIconPrefix => bytes.StartsWith(Gif87aSignature) || bytes.StartsWith(Gif89aSignature),
            _ => false
        };

    private static string Slugify(string value)
    {
        var chars = Required(value, nameof(value), MaxNameCharacters)
            .ToLowerInvariant()
            .Select(character =>
                character is >= 'a' and <= 'z' or >= '0' and <= '9'
                    ? character
                    : '-')
            .ToArray();
        var slug = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(slug) ? "service" : slug;
    }

    private static string Required(string value, string name, int maxCharacters)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{name} is required.", name);
        }

        var normalized = value.Trim();
        return normalized.Length <= maxCharacters
            ? normalized
            : throw new ArgumentException(
                $"{name} exceeds the {maxCharacters}-character limit.",
                name);
    }

    private static string Optional(string? value, string name, int maxCharacters)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= maxCharacters
            ? normalized
            : throw new ArgumentException(
                $"{name} exceeds the {maxCharacters}-character limit.",
                name);
    }

    private static string RequiredHttpUrl(string value, string name)
    {
        var normalized = Required(value, name, MaxUrlCharacters);
        return IsAbsoluteHttpUrl(normalized)
            ? normalized
            : throw new ArgumentException(
                $"{name} must be an absolute HTTP or HTTPS URL.",
                name);
    }

    private static string RequiredStored(string? value, string name, int maxCharacters)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"{name} is required.");
        }

        var normalized = value.Trim();
        return normalized.Length <= maxCharacters
            ? normalized
            : throw new InvalidDataException(
                $"{name} exceeds the {maxCharacters}-character limit.");
    }

    private static string OptionalStored(string? value, string name, int maxCharacters)
    {
        var normalized = value?.Trim() ?? string.Empty;
        return normalized.Length <= maxCharacters
            ? normalized
            : throw new InvalidDataException(
                $"{name} exceeds the {maxCharacters}-character limit.");
    }

    private static string RequiredStoredId(string? value, string name)
    {
        var normalized = RequiredStored(value, name, MaxServiceIdCharacters);
        return IsCanonicalServiceId(normalized)
            ? normalized
            : throw new InvalidDataException(
                $"{name} must contain only lowercase ASCII letters, numbers, and single hyphens.");
    }

    private static string RequiredStoredHttpUrl(string? value, string name)
    {
        var normalized = RequiredStored(value, name, MaxUrlCharacters);
        return IsAbsoluteHttpUrl(normalized)
            ? normalized
            : throw new InvalidDataException(
                $"{name} must be an absolute HTTP or HTTPS URL.");
    }

    private static bool IsAbsoluteHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsCanonicalServiceId(string value) =>
        value.Length > 0 &&
        value[0] != '-' &&
        value[^1] != '-' &&
        !value.Contains("--", StringComparison.Ordinal) &&
        value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private sealed record DashboardDocument(
        int Version,
        DashboardSettings Settings,
        IReadOnlyList<StoredService> Services,
        IReadOnlyList<string>? GroupOrder = null);

    private sealed record StoredService(
        string Id,
        string Name,
        string Url,
        string Group,
        string Description,
        string IconText,
        IReadOnlyList<string> Tags,
        string? IconDataUrl = null);

    private sealed record DashboardRow(
        string Kind,
        string Issuer,
        string Subject,
        string DocumentJson);

    private sealed record DashboardArchive(
        int Version,
        DashboardDocument Default,
        IReadOnlyList<PersonalDashboardArchive> Users);

    private sealed record PersonalDashboardArchive(
        string Issuer,
        string Subject,
        DashboardDocument Document);

    private sealed class ServiceIdAllocator(IEnumerable<string> existingIds)
    {
        private readonly HashSet<string> ids = new(
            existingIds,
            StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> nextSuffix = new(
            StringComparer.OrdinalIgnoreCase);

        public string Allocate(string name)
        {
            var baseId = Slugify(name);
            if (ids.Add(baseId))
            {
                return baseId;
            }

            var suffix = nextSuffix.GetValueOrDefault(baseId, 2);
            string candidate;
            do
            {
                candidate = $"{baseId}-{suffix++}";
            }
            while (!ids.Add(candidate));

            nextSuffix[baseId] = suffix;
            return candidate;
        }
    }

    private sealed record Mutation<T>(DashboardDocument? Document, T Result, bool Changed)
    {
        public static Mutation<T> ChangedTo(DashboardDocument document, T result) =>
            new(document, result, true);

        public static Mutation<T> Unchanged(T result) =>
            new(null, result, false);
    }
}
