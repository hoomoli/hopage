using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Hopage.Api.Auth;

public sealed record LocalAdministrator(string Username, string SecurityStamp);

public sealed class LocalAdministratorStore
{
    private const int MinUsernameCharacters = 3;
    private const int MaxUsernameCharacters = 64;
    private const int MinPasswordCharacters = 12;
    private const int MaxPasswordCharacters = 128;
    private readonly string connectionString;
    private readonly PasswordHasher<string> passwordHasher = new();
    private readonly string dummyPasswordHash;
    private LocalAdministrator? currentAdministrator;

    public LocalAdministratorStore(string databasePath)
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
        dummyPasswordHash = passwordHasher.HashPassword(string.Empty, "not a real password");
        Initialize();
    }

    public bool IsInitialized => Volatile.Read(ref currentAdministrator) is not null;

    public bool TryCreate(string username, string password) =>
        TryCreate(username, password, out _);

    public bool TryCreate(
        string username,
        string password,
        out LocalAdministrator? administrator)
    {
        var normalizedUsername = ValidateUsername(username);
        ValidatePassword(password);
        var passwordHash = passwordHasher.HashPassword(normalizedUsername, password);
        var securityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        // Keep the slow password hash outside the write lock; the immediate transaction and
        // singleton key then make concurrent setup requests resolve to one winner and one conflict.
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO local_administrator (
                singleton, username, password_hash, security_stamp)
            VALUES (1, $username, $passwordHash, $securityStamp);
            """;
        command.Parameters.AddWithValue("$username", normalizedUsername);
        command.Parameters.AddWithValue("$passwordHash", passwordHash);
        command.Parameters.AddWithValue("$securityStamp", securityStamp);
        try
        {
            command.ExecuteNonQuery();
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            transaction.Rollback();
            administrator = null;
            return false;
        }

        transaction.Commit();
        administrator = new LocalAdministrator(normalizedUsername, securityStamp);
        Volatile.Write(ref currentAdministrator, administrator);
        return true;
    }

    public bool TryAuthenticate(
        string? username,
        string? password,
        out LocalAdministrator? administrator)
    {
        if (username is null ||
            password is null ||
            username.Length > MaxUsernameCharacters ||
            password.Length > MaxPasswordCharacters ||
            username.Any(char.IsControl))
        {
            administrator = null;
            return false;
        }

        var suppliedUsername = username;
        var suppliedPassword = password;
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT username, password_hash, security_stamp
            FROM local_administrator
            WHERE singleton = 1;
            """;
        using var reader = command.ExecuteReader();
        var hasStoredAdministrator = reader.Read();
        var storedUsername = hasStoredAdministrator ? reader.GetString(0) : string.Empty;
        var passwordHash = hasStoredAdministrator ? reader.GetString(1) : dummyPasswordHash;
        var securityStamp = hasStoredAdministrator ? reader.GetString(2) : string.Empty;
        reader.Close();
        // Verify a real or dummy hash on every attempt so a missing account has no cheap path.
        var passwordResult = passwordHasher.VerifyHashedPassword(
            storedUsername,
            passwordHash,
            suppliedPassword);

        if (!hasStoredAdministrator ||
            !storedUsername.Equals(suppliedUsername, StringComparison.Ordinal) ||
            passwordResult == PasswordVerificationResult.Failed)
        {
            administrator = null;
            return false;
        }

        if (passwordResult == PasswordVerificationResult.SuccessRehashNeeded)
        {
            using var update = connection.CreateCommand();
            update.CommandText = """
                UPDATE local_administrator
                SET password_hash = $passwordHash
                WHERE singleton = 1 AND security_stamp = $securityStamp;
                """;
            update.Parameters.AddWithValue(
                "$passwordHash",
                passwordHasher.HashPassword(storedUsername, suppliedPassword));
            update.Parameters.AddWithValue("$securityStamp", securityStamp);
            update.ExecuteNonQuery();
        }

        administrator = new LocalAdministrator(storedUsername, securityStamp);
        return true;
    }

    public bool IsCurrentAdministrator(ClaimsPrincipal principal)
    {
        var administrator = Volatile.Read(ref currentAdministrator);
        if (administrator is null)
        {
            return false;
        }

        return principal.Identities.Any(identity =>
            identity.IsAuthenticated &&
            identity.AuthenticationType == AuthenticationModule.LocalAdministratorAuthenticationType &&
            identity.HasClaim("iss", AuthenticationModule.LocalAdministratorIssuer) &&
            identity.HasClaim("sub", AuthenticationModule.LocalAdministratorSubject) &&
            identity.HasClaim("provider", AuthenticationModule.LocalAdministratorProvider) &&
            identity.HasClaim(AuthenticationModule.LocalAdministratorClaim, "true") &&
            identity.HasClaim(AuthenticationModule.LocalAdministratorSecurityStampClaim, administrator.SecurityStamp));
    }

    private void Initialize()
    {
        using var connection = OpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS local_administrator (
                    singleton INTEGER NOT NULL PRIMARY KEY CHECK (singleton = 1),
                    username TEXT NOT NULL,
                    password_hash TEXT NOT NULL,
                    security_stamp TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
        }

        using var read = connection.CreateCommand();
        read.CommandText = """
            SELECT username, security_stamp
            FROM local_administrator
            WHERE singleton = 1;
            """;
        using var reader = read.ExecuteReader();
        if (reader.Read())
        {
            currentAdministrator = new LocalAdministrator(reader.GetString(0), reader.GetString(1));
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static string ValidateUsername(string username)
    {
        ArgumentNullException.ThrowIfNull(username);
        var normalized = username.Trim();
        if (normalized.Length is < MinUsernameCharacters or > MaxUsernameCharacters ||
            normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                $"Username must contain {MinUsernameCharacters} to {MaxUsernameCharacters} non-control characters.",
                nameof(username));
        }

        return normalized;
    }

    private static void ValidatePassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length is < MinPasswordCharacters or > MaxPasswordCharacters ||
            string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException(
                $"Password must contain {MinPasswordCharacters} to {MaxPasswordCharacters} characters.",
                nameof(password));
        }
    }
}
