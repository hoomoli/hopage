using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Hopage.Api.Tests")]

namespace Hopage.Api.Services;

public enum ReachabilityProbeScope
{
    PublicOnly,
    TrustedPrivate
}

public sealed class HttpServiceReachabilityProbe : IDisposable
{
    private const int DefaultCacheCapacity = 256;
    private const int MaximumConcurrency = 8;
    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromSeconds(3);
    private static readonly HttpRequestOptionsKey<IReadOnlyList<IPAddress>> ValidatedAddressesKey =
        new("Hopage.ValidatedAddresses");

    private readonly object sync = new();
    private readonly Dictionary<CacheKey, CacheEntry> cache = [];
    private readonly HashSet<CacheEntry> activeEntries = [];
    private readonly SemaphoreSlim concurrencyGate = new(MaximumConcurrency, MaximumConcurrency);
    private readonly HttpClient publicHttpClient;
    private readonly HttpClient trustedHttpClient;
    private readonly TimeProvider timeProvider;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> resolveHost;
    private readonly TimeSpan cacheDuration;
    private readonly int cacheCapacity;
    private readonly TimeSpan probeTimeout;
    private TaskCompletionSource cacheChanged = CreateSignal();
    private long accessSequence;
    private bool disposed;
    private bool concurrencyGateDisposed;

    public HttpServiceReachabilityProbe(
        HttpClient publicHttpClient,
        HttpClient trustedHttpClient,
        TimeProvider? timeProvider = null)
        : this(
            publicHttpClient,
            trustedHttpClient,
            timeProvider ?? TimeProvider.System,
            static (host, cancellationToken) => Dns.GetHostAddressesAsync(host, cancellationToken),
            DefaultCacheDuration,
            DefaultCacheCapacity,
            DefaultProbeTimeout)
    {
    }

    internal HttpServiceReachabilityProbe(
        HttpClient publicHttpClient,
        HttpClient trustedHttpClient,
        TimeProvider timeProvider,
        Func<string, CancellationToken, Task<IPAddress[]>> resolveHost,
        TimeSpan cacheDuration,
        int cacheCapacity,
        TimeSpan? probeTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(publicHttpClient);
        ArgumentNullException.ThrowIfNull(trustedHttpClient);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(resolveHost);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(cacheCapacity, 0);
        if (cacheDuration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(cacheDuration));
        }
        var effectiveProbeTimeout = probeTimeout ?? DefaultProbeTimeout;
        if (effectiveProbeTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(probeTimeout));
        }

        this.publicHttpClient = publicHttpClient;
        this.trustedHttpClient = trustedHttpClient;
        this.timeProvider = timeProvider;
        this.resolveHost = resolveHost;
        this.cacheDuration = cacheDuration;
        this.cacheCapacity = cacheCapacity;
        this.probeTimeout = effectiveProbeTimeout;
    }

    public async Task<string> ProbeAsync(
        string url,
        ReachabilityProbeScope scope,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetHttpUri(url, out var uri))
        {
            return "error";
        }

        var key = new CacheKey(scope, GetRequestUri(uri).AbsoluteUri);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CacheEntry? entry = null;
            Task? waitForCapacity = null;
            var shouldStart = false;

            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                RemoveExpiredEntries(timeProvider.GetUtcNow());

                if (cache.TryGetValue(key, out var existing))
                {
                    existing.WaiterCount++;
                    existing.LastAccess = ++accessSequence;
                    entry = existing;
                }
                else
                {
                    if (cache.Count >= cacheCapacity && !TryEvictCompletedEntry())
                    {
                        waitForCapacity = cacheChanged.Task;
                    }
                    else
                    {
                        entry = new CacheEntry(++accessSequence);
                        entry.WaiterCount = 1;
                        cache.Add(key, entry);
                        activeEntries.Add(entry);
                        shouldStart = true;
                    }
                }
            }

            if (waitForCapacity is not null)
            {
                await waitForCapacity.WaitAsync(cancellationToken);
                continue;
            }

            var waitForEntry = WaitForEntryAsync(key, entry!, cancellationToken);
            if (shouldStart)
            {
                _ = CompleteEntryAsync(key, entry!, uri, scope);
            }

            return await waitForEntry;
        }
    }

    public void Dispose()
    {
        CacheEntry[] entriesToCancel;
        var disposeConcurrencyGate = false;

        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            cache.Clear();
            entriesToCancel = [.. activeEntries];
            SignalCacheChanged();
            if (activeEntries.Count == 0)
            {
                concurrencyGateDisposed = true;
                disposeConcurrencyGate = true;
            }
        }

        foreach (var entry in entriesToCancel)
        {
            TryCancel(entry.Cancellation);
        }

        if (disposeConcurrencyGate)
        {
            concurrencyGate.Dispose();
        }
    }

    internal static SocketsHttpHandler CreatePublicHttpMessageHandler() => new()
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        UseProxy = false,
        ConnectCallback = ConnectToValidatedAddressAsync
    };

    internal static IReadOnlyList<IPAddress> GetValidatedAddresses(HttpRequestMessage request) =>
        request.Options.TryGetValue(ValidatedAddressesKey, out var addresses)
            ? addresses
            : [];

    private async Task<string> WaitForEntryAsync(
        CacheKey key,
        CacheEntry entry,
        CancellationToken cancellationToken)
    {
        try
        {
            return await entry.Completion.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            ReleaseWaiter(key, entry);
        }
    }

    private void ReleaseWaiter(CacheKey key, CacheEntry entry)
    {
        var cancelEntry = false;
        lock (sync)
        {
            entry.WaiterCount--;
            if (entry.WaiterCount == 0 && !entry.Completed && RemoveEntry(key, entry))
            {
                // Stop queued or network work once every caller has disconnected.
                cancelEntry = true;
            }
        }

        if (cancelEntry)
        {
            TryCancel(entry.Cancellation);
        }
    }

    private async Task CompleteEntryAsync(
        CacheKey key,
        CacheEntry entry,
        Uri uri,
        ReachabilityProbeScope scope)
    {
        string result;
        try
        {
            result = await ProbeCoreAsync(uri, scope, entry.Cancellation.Token);
        }
        catch (Exception)
        {
            result = "error";
        }

        var disposeConcurrencyGate = false;
        lock (sync)
        {
            entry.Completed = true;
            // Start the TTL after the probe finishes so queue time does not shorten the cache lifetime.
            entry.ExpiresAt = timeProvider.GetUtcNow().Add(cacheDuration);
            entry.Completion.TrySetResult(result);
            activeEntries.Remove(entry);
            SignalCacheChanged();
            if (disposed && activeEntries.Count == 0 && !concurrencyGateDisposed)
            {
                concurrencyGateDisposed = true;
                disposeConcurrencyGate = true;
            }
        }

        entry.Cancellation.Dispose();
        if (disposeConcurrencyGate)
        {
            concurrencyGate.Dispose();
        }
    }

    private async Task<string> ProbeCoreAsync(
        Uri uri,
        ReachabilityProbeScope scope,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(probeTimeout);
        var probeCancellationToken = deadline.Token;
        var acquired = false;
        try
        {
            await concurrencyGate.WaitAsync(probeCancellationToken);
            acquired = true;
            // Cancellation can race with a semaphore release; recheck before starting transport work.
            probeCancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<IPAddress>? validatedAddresses = null;
            if (scope == ReachabilityProbeScope.PublicOnly)
            {
                validatedAddresses = await ResolvePublicAddressesAsync(
                    uri,
                    probeCancellationToken);
                if (validatedAddresses.Count == 0)
                {
                    return "error";
                }
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, GetRequestUri(uri));
            if (validatedAddresses is not null)
            {
                // Pin the validated public addresses so ConnectCallback cannot be redirected by DNS rebinding.
                request.Options.Set(ValidatedAddressesKey, validatedAddresses);
            }

            var client = scope == ReachabilityProbeScope.PublicOnly
                ? publicHttpClient
                : trustedHttpClient;
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                probeCancellationToken);
            // Any HTTP response proves reachability; the status code does not represent application health.
            return "online";
        }
        catch (HttpRequestException)
        {
            return "error";
        }
        catch (SocketException)
        {
            return "error";
        }
        catch (OperationCanceledException)
        {
            return "error";
        }
        finally
        {
            if (acquired)
            {
                concurrencyGate.Release();
            }
        }
    }

    private async Task<IReadOnlyList<IPAddress>> ResolvePublicAddressesAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        IPAddress[] resolvedAddresses;
        if (IPAddress.TryParse(uri.IdnHost, out var literalAddress))
        {
            resolvedAddresses = [literalAddress];
        }
        else
        {
            // A resolver may ignore its token; WaitAsync still releases the global slot when time expires.
            resolvedAddresses = await resolveHost(uri.IdnHost, cancellationToken)
                .WaitAsync(cancellationToken);
        }

        return resolvedAddresses
            .Select(NormalizeAddress)
            .Where(IsPublicAddress)
            .Distinct()
            .ToArray();
    }

    private void RemoveExpiredEntries(DateTimeOffset now)
    {
        foreach (var pair in cache.ToArray())
        {
            if (pair.Value.Completed && pair.Value.ExpiresAt <= now)
            {
                RemoveEntry(pair.Key, pair.Value);
            }
        }
    }

    private bool TryEvictCompletedEntry()
    {
        KeyValuePair<CacheKey, CacheEntry>? candidate = null;
        foreach (var pair in cache)
        {
            if (pair.Value.Completed &&
                (candidate is null || pair.Value.LastAccess < candidate.Value.Value.LastAccess))
            {
                candidate = pair;
            }
        }

        return candidate is not null && RemoveEntry(candidate.Value.Key, candidate.Value.Value);
    }

    private bool RemoveEntry(CacheKey key, CacheEntry entry)
    {
        if (!cache.TryGetValue(key, out var current) || !ReferenceEquals(current, entry))
        {
            return false;
        }

        cache.Remove(key);
        SignalCacheChanged();
        return true;
    }

    private void SignalCacheChanged()
    {
        var previous = cacheChanged;
        cacheChanged = CreateSignal();
        previous.TrySetResult();
    }

    private static TaskCompletionSource CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Uri GetRequestUri(Uri uri)
    {
        if (uri.Fragment.Length == 0)
        {
            return uri;
        }

        return new UriBuilder(uri) { Fragment = string.Empty }.Uri;
    }

    private static bool TryGetHttpUri(string url, out Uri uri)
    {
        if (Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var candidate) &&
            candidate.Host.Length > 0 &&
            (candidate.Scheme == Uri.UriSchemeHttp || candidate.Scheme == Uri.UriSchemeHttps))
        {
            uri = candidate;
            return true;
        }

        uri = null!;
        return false;
    }

    private static IPAddress NormalizeAddress(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] != 0 &&
                   bytes[0] != 10 &&
                   !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127) &&
                   bytes[0] != 127 &&
                   !(bytes[0] == 169 && bytes[1] == 254) &&
                   !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31) &&
                   !(bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 0) &&
                   !(bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 2) &&
                   !(bytes[0] == 192 && bytes[1] == 88 && bytes[2] == 99) &&
                   !(bytes[0] == 192 && bytes[1] == 168) &&
                   !(bytes[0] == 198 && bytes[1] is 18 or 19) &&
                   !(bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100) &&
                   !(bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113) &&
                   bytes[0] < 224;
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0)
        {
            return false;
        }

        var ipv6 = address.GetAddressBytes();
        var isGlobalUnicast = (ipv6[0] & 0xe0) == 0x20;
        var isTeredo = ipv6[0] == 0x20 && ipv6[1] == 0x01 && ipv6[2] == 0 && ipv6[3] == 0;
        var isBenchmark = ipv6[0] == 0x20 && ipv6[1] == 0x01 && ipv6[2] == 0 && ipv6[3] == 0x02;
        var isDocumentation = ipv6[0] == 0x20 && ipv6[1] == 0x01 && ipv6[2] == 0x0d && ipv6[3] == 0xb8;
        var isOrchid = ipv6[0] == 0x20 && ipv6[1] == 0x01 &&
                       ((ipv6[2] == 0x00 && (ipv6[3] & 0xf0) == 0x10) ||
                        (ipv6[2] == 0x00 && (ipv6[3] & 0xf0) == 0x20));
        var isSixToFour = ipv6[0] == 0x20 && ipv6[1] == 0x02;
        var isDocumentationV2 = ipv6[0] == 0x3f && ipv6[1] == 0xff && (ipv6[2] & 0xf0) == 0;
        return isGlobalUnicast &&
               !isTeredo &&
               !isBenchmark &&
               !isDocumentation &&
               !isOrchid &&
               !isSixToFour &&
               !isDocumentationV2;
    }

    private static async ValueTask<Stream> ConnectToValidatedAddressAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var request = context.InitialRequestMessage;
        var requestUri = request.RequestUri;
        if (requestUri is null ||
            context.DnsEndPoint.Port != requestUri.Port ||
            !context.DnsEndPoint.Host.Equals(requestUri.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            !request.Options.TryGetValue(ValidatedAddressesKey, out var addresses) ||
            addresses.Count == 0)
        {
            throw new HttpRequestException("Reachability request has no validated destination.");
        }

        Exception? lastError = null;
        foreach (var address in addresses)
        {
            Socket? socket = null;
            try
            {
                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true
                };
                await socket.ConnectAsync(
                    new IPEndPoint(address, context.DnsEndPoint.Port),
                    cancellationToken);
                var stream = new NetworkStream(socket, ownsSocket: true);
                socket = null;
                return stream;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is SocketException or IOException)
            {
                lastError = exception;
            }
            finally
            {
                socket?.Dispose();
            }
        }

        throw new HttpRequestException("Unable to connect to a validated destination.", lastError);
    }

    private static void TryCancel(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private readonly record struct CacheKey(ReachabilityProbeScope Scope, string Url);

    private sealed class CacheEntry(long lastAccess)
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public TaskCompletionSource<string> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DateTimeOffset ExpiresAt { get; set; }
        public long LastAccess { get; set; } = lastAccess;
        public int WaiterCount { get; set; }
        public bool Completed { get; set; }
    }
}
