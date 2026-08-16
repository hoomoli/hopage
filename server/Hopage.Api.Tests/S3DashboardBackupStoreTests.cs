using System.Reflection;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Hopage.Api.Backups;
using Xunit;

namespace Hopage.Api.Tests;

public sealed class S3DashboardBackupStoreTests
{
    [Fact]
    public void Configuration_state_is_reported()
    {
        var configured = CreateStore(CreateConfiguration(), CreateClient((_, _) => null));
        var unconfigured = CreateStore(new ConfigurationBuilder().Build(), CreateClient((_, _) => null));

        Assert.True(configured.IsConfigured);
        Assert.False(unconfigured.IsConfigured);
    }

    [Fact]
    public async Task BackupAsync_uploads_json_with_configured_client_and_object_key()
    {
        PutObjectRequest? capturedRequest = null;
        byte[]? capturedPayload = null;
        var client = CreateClient((method, arguments) =>
        {
            if (method.Name != nameof(IAmazonS3.PutObjectAsync))
            {
                return null;
            }

            capturedRequest = Assert.IsType<PutObjectRequest>(arguments![0]);
            using var payload = new MemoryStream();
            capturedRequest.InputStream.CopyTo(payload);
            capturedPayload = payload.ToArray();
            return Task.FromResult(new PutObjectResponse());
        });
        AWSCredentials? capturedCredentials = null;
        AmazonS3Config? capturedClientConfiguration = null;
        var service = new S3DashboardBackupStore(
            CreateConfiguration(new Dictionary<string, string?>
            {
                ["S3_OBJECT_KEY"] = "backups/navigation.json",
                ["S3_SESSION_TOKEN"] = "session-token",
                ["S3_FORCE_PATH_STYLE"] = "true"
            }),
            (credentials, clientConfiguration) =>
            {
                capturedCredentials = credentials;
                capturedClientConfiguration = clientConfiguration;
                return client;
            });
        const string content = "{\"name\":\"caf\u00e9\"}";

        var result = await service.BackupAsync(content, CancellationToken.None);

        Assert.Equal("backups/navigation.json", result.ObjectName);
        Assert.Equal(Encoding.UTF8.GetByteCount(content), result.Bytes);
        Assert.NotNull(capturedRequest);
        Assert.Equal("navigation", capturedRequest.BucketName);
        Assert.Equal("backups/navigation.json", capturedRequest.Key);
        Assert.Equal("application/json", capturedRequest.ContentType);
        Assert.Equal(content, Encoding.UTF8.GetString(Assert.IsType<byte[]>(capturedPayload)));
        Assert.IsType<SessionAWSCredentials>(capturedCredentials);
        Assert.NotNull(capturedClientConfiguration);
        Assert.Equal("https://s3.example.test/", capturedClientConfiguration.ServiceURL);
        Assert.Equal("us-east-1", capturedClientConfiguration.AuthenticationRegion);
        Assert.True(capturedClientConfiguration.ForcePathStyle);
    }

    [Fact]
    public async Task RestoreAsync_downloads_the_default_json_object()
    {
        GetObjectRequest? capturedRequest = null;
        const string content = "{\"services\":[]}";
        var client = CreateClient((method, arguments) =>
        {
            if (method.Name != nameof(IAmazonS3.GetObjectAsync))
            {
                return null;
            }

            capturedRequest = Assert.IsType<GetObjectRequest>(arguments![0]);
            return Task.FromResult(new GetObjectResponse
            {
                ResponseStream = new MemoryStream(Encoding.UTF8.GetBytes(content))
            });
        });
        var service = CreateStore(CreateConfiguration(), client);

        var restored = await service.RestoreAsync(CancellationToken.None);

        Assert.Equal(content, restored);
        Assert.NotNull(capturedRequest);
        Assert.Equal("navigation", capturedRequest.BucketName);
        Assert.Equal("hopage.json", capturedRequest.Key);
    }

    [Fact]
    public async Task RestoreAsync_rejects_invalid_utf8()
    {
        byte[] invalidUtf8 = [0x7B, 0x22, 0xC3, 0x28, 0x22, 0x7D];
        var client = CreateClient((method, _) =>
            method.Name == nameof(IAmazonS3.GetObjectAsync)
                ? Task.FromResult(new GetObjectResponse
                {
                    ResponseStream = new MemoryStream(invalidUtf8)
                })
                : null);
        var service = CreateStore(CreateConfiguration(), client);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => service.RestoreAsync(CancellationToken.None));

        Assert.Contains("valid UTF-8", exception.Message);
    }

    [Fact]
    public async Task RestoreAsync_rejects_objects_larger_than_fifty_megabytes()
    {
        var oversizedContent = new byte[(50 * 1024 * 1024) + 1];
        var client = CreateClient((method, _) =>
            method.Name == nameof(IAmazonS3.GetObjectAsync)
                ? Task.FromResult(new GetObjectResponse
                {
                    ResponseStream = new MemoryStream(oversizedContent)
                })
                : null);
        var service = CreateStore(CreateConfiguration(), client);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => service.RestoreAsync(CancellationToken.None));

        Assert.Contains("52428800-byte", exception.Message);
    }

    [Fact]
    public async Task BackupAsync_rejects_snapshots_that_could_not_be_restored()
    {
        var factoryCalled = false;
        var service = new S3DashboardBackupStore(
            CreateConfiguration(),
            (_, _) =>
            {
                factoryCalled = true;
                return CreateClient((_, _) => null);
            });
        var oversizedContent = new string('x', (50 * 1024 * 1024) + 1);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => service.BackupAsync(oversizedContent, CancellationToken.None));

        Assert.Contains("52428800-byte", exception.Message);
        Assert.False(factoryCalled);
    }

    [Fact]
    public async Task Unconfigured_store_fails_before_creating_a_client()
    {
        var factoryCalled = false;
        var service = new S3DashboardBackupStore(
            new ConfigurationBuilder().Build(),
            (_, _) =>
            {
                factoryCalled = true;
                return CreateClient((_, _) => null);
            });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.BackupAsync("{}", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RestoreAsync(CancellationToken.None));
        Assert.False(factoryCalled);
    }

    [Fact]
    public async Task Http_endpoint_requires_explicit_local_development_opt_in()
    {
        var insecureConfiguration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["S3_ENDPOINT"] = "http://minio.example.test"
        });
        var rejected = CreateStore(insecureConfiguration, CreateClient((_, _) => null));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => rejected.BackupAsync("{}", CancellationToken.None));

        Assert.Contains("S3_ALLOW_INSECURE_HTTP", exception.Message);

        var allowed = CreateStore(
            CreateConfiguration(new Dictionary<string, string?>
            {
                ["S3_ENDPOINT"] = "http://minio.example.test",
                ["S3_ALLOW_INSECURE_HTTP"] = "true"
            }),
            CreateClient((method, _) => method.Name == nameof(IAmazonS3.PutObjectAsync)
                ? Task.FromResult(new PutObjectResponse())
                : null));

        await allowed.BackupAsync("{}", CancellationToken.None);
    }

    private static S3DashboardBackupStore CreateStore(
        IConfiguration configuration,
        IAmazonS3 client) =>
        new(configuration, (_, _) => client);

    private static IConfiguration CreateConfiguration(
        IReadOnlyDictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["S3_ENDPOINT"] = "https://s3.example.test/",
            ["S3_BUCKET"] = "navigation",
            ["S3_REGION"] = "us-east-1",
            ["S3_ACCESS_KEY_ID"] = "access-key",
            ["S3_SECRET_ACCESS_KEY"] = "secret-key"
        };

        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                values[key] = value;
            }
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static IAmazonS3 CreateClient(Func<MethodInfo, object?[]?, object?> handler)
    {
        var client = DispatchProxy.Create<IAmazonS3, S3ClientProxy>();
        ((S3ClientProxy)(object)client).Handler = handler;
        return client;
    }

    public class S3ClientProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = (_, _) => null;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null || targetMethod.Name == nameof(IDisposable.Dispose))
            {
                return null;
            }

            return Handler(targetMethod, args)
                ?? throw new NotSupportedException($"Unexpected IAmazonS3 call: {targetMethod.Name}");
        }
    }
}
