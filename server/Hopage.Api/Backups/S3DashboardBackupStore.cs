using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Hopage.Api.Backups;

public sealed record BackupResult(string ObjectName, long Bytes);

public sealed class S3DashboardBackupStore
{
    private const string DefaultObjectKey = "hopage.json";
    private const int MaxSnapshotBytes = 50 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private readonly IConfiguration configuration;
    private readonly Func<AWSCredentials, AmazonS3Config, IAmazonS3> clientFactory;

    public S3DashboardBackupStore(IConfiguration configuration)
        : this(
            configuration,
            static (credentials, clientConfiguration) =>
                new AmazonS3Client(credentials, clientConfiguration))
    {
    }

    public S3DashboardBackupStore(
        IConfiguration configuration,
        Func<AWSCredentials, AmazonS3Config, IAmazonS3> clientFactory)
    {
        this.configuration = configuration;
        this.clientFactory = clientFactory;
    }

    public bool IsConfigured =>
        Has("S3_ENDPOINT") &&
        Has("S3_BUCKET") &&
        Has("S3_REGION") &&
        Has("S3_ACCESS_KEY_ID") &&
        Has("S3_SECRET_ACCESS_KEY");

    public async Task<BackupResult> BackupAsync(
        string content,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var payloadBytes = Encoding.UTF8.GetByteCount(content);
        if (payloadBytes > MaxSnapshotBytes)
        {
            throw new InvalidDataException(
                $"S3 backup exceeds the {MaxSnapshotBytes}-byte snapshot limit.");
        }

        var payload = Encoding.UTF8.GetBytes(content);
        using var contentStream = new MemoryStream(payload, writable: false);
        using var client = CreateClient();
        await client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = Required("S3_BUCKET"),
                Key = ObjectKey,
                InputStream = contentStream,
                ContentType = "application/json"
            },
            cancellationToken);

        return new BackupResult(ObjectKey, payload.LongLength);
    }

    public async Task<string> RestoreAsync(CancellationToken cancellationToken)
    {
        EnsureConfigured();
        using var client = CreateClient();
        using var response = await client.GetObjectAsync(
            new GetObjectRequest
            {
                BucketName = Required("S3_BUCKET"),
                Key = ObjectKey
            },
            cancellationToken);
        return await ReadUtf8WithLimitAsync(response.ResponseStream, cancellationToken);
    }

    private string ObjectKey =>
        string.IsNullOrWhiteSpace(configuration["S3_OBJECT_KEY"])
            ? DefaultObjectKey
            : configuration["S3_OBJECT_KEY"]!.Trim();

    private IAmazonS3 CreateClient()
    {
        var clientConfiguration = new AmazonS3Config
        {
            ServiceURL = GetEndpoint(),
            AuthenticationRegion = Required("S3_REGION"),
            ForcePathStyle = GetForcePathStyle()
        };
        return clientFactory(CreateCredentials(), clientConfiguration);
    }

    private AWSCredentials CreateCredentials()
    {
        var accessKey = Required("S3_ACCESS_KEY_ID");
        var secretKey = Required("S3_SECRET_ACCESS_KEY");
        var sessionToken = configuration["S3_SESSION_TOKEN"];
        return string.IsNullOrWhiteSpace(sessionToken)
            ? new BasicAWSCredentials(accessKey, secretKey)
            : new SessionAWSCredentials(accessKey, secretKey, sessionToken.Trim());
    }

    private bool GetForcePathStyle()
        => GetBoolean("S3_FORCE_PATH_STYLE", false);

    private string GetEndpoint()
    {
        var value = Required("S3_ENDPOINT").TrimEnd('/');
        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint) ||
            endpoint.UserInfo.Length > 0 ||
            (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("S3_ENDPOINT must be an absolute HTTP or HTTPS URL without credentials.");
        }

        if (endpoint.Scheme == Uri.UriSchemeHttp && !GetBoolean("S3_ALLOW_INSECURE_HTTP", false))
        {
            throw new InvalidOperationException(
                "S3_ENDPOINT must use HTTPS unless S3_ALLOW_INSECURE_HTTP is explicitly enabled.");
        }

        return value;
    }

    private bool GetBoolean(string key, bool fallback)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return bool.TryParse(value, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"{key} must be true or false.");
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("S3 backup is not configured.");
        }
    }

    private string Required(string key) =>
        string.IsNullOrWhiteSpace(configuration[key])
            ? throw new InvalidOperationException($"{key} is required for S3 backup.")
            : configuration[key]!.Trim();

    private bool Has(string key) => !string.IsNullOrWhiteSpace(configuration[key]);

    private static async Task<string> ReadUtf8WithLimitAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        using var destination = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var bytesRead = await source.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (bytesRead == 0)
            {
                break;
            }

            if (destination.Length + bytesRead > MaxSnapshotBytes)
            {
                throw new InvalidDataException(
                    $"S3 backup exceeds the {MaxSnapshotBytes}-byte snapshot limit.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
        }

        try
        {
            return StrictUtf8.GetString(
                destination.GetBuffer(),
                0,
                checked((int)destination.Length));
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("S3 backup is not valid UTF-8.", exception);
        }
    }
}
