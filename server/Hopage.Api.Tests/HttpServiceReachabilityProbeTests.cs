using System.Net;
using Hopage.Api.Endpoints;
using Hopage.Api.Models;
using Hopage.Api.Services;
using Xunit;

namespace Hopage.Api.Tests;

public sealed class HttpServiceReachabilityProbeTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task ProbeAsync_treats_any_http_response_as_online(HttpStatusCode statusCode)
    {
        var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(new HttpResponseMessage(statusCode));
        });
        using var probe = CreateProbe(handler);

        var status = await probe.ProbeAsync(
            "https://service.example.test/health",
            ReachabilityProbeScope.TrustedPrivate);

        Assert.Equal("online", status);
    }

    [Fact]
    public async Task ProbeAsync_returns_error_for_network_failure()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("unreachable"));
        using var probe = CreateProbe(handler);

        var status = await probe.ProbeAsync(
            "http://service.example.test",
            ReachabilityProbeScope.TrustedPrivate);

        Assert.Equal("error", status);
    }

    [Fact]
    public async Task ProbeAsync_rejects_non_http_urls_without_sending_a_request()
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var probe = CreateProbe(handler);

        var status = await probe.ProbeAsync(
            "ftp://service.example.test",
            ReachabilityProbeScope.TrustedPrivate);

        Assert.Equal("error", status);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task ProbeAsync_caches_results_for_repeated_urls()
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        using var probe = CreateProbe(handler);

        var first = await probe.ProbeAsync(
            "https://service.example.test",
            ReachabilityProbeScope.TrustedPrivate);
        var second = await probe.ProbeAsync(
            "https://service.example.test",
            ReachabilityProbeScope.TrustedPrivate);

        Assert.Equal("online", first);
        Assert.Equal("online", second);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task ProbeAsync_starts_cache_ttl_after_the_probe_completes()
    {
        var requests = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            Interlocked.Increment(ref requests);
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var timeProvider = new FakeTimeProvider(DateTimeOffset.Parse("2026-07-22T00:00:00Z"));
        using var probe = new HttpServiceReachabilityProbe(
            new HttpClient(handler),
            new HttpClient(handler),
            timeProvider);

        var firstProbe = probe.ProbeAsync(
            "https://service.example.test",
            ReachabilityProbeScope.TrustedPrivate);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        timeProvider.Advance(TimeSpan.FromMinutes(1));
        release.TrySetResult();

        Assert.Equal("online", await firstProbe);
        Assert.Equal(
            "online",
            await probe.ProbeAsync(
                "https://service.example.test",
                ReachabilityProbeScope.TrustedPrivate));
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task ProbeAsync_limits_parallel_requests_to_eight()
    {
        var active = 0;
        var maximumActive = 0;
        var started = 0;
        var firstEightStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            var currentActive = Interlocked.Increment(ref active);
            UpdateMaximum(ref maximumActive, currentActive);
            if (Interlocked.Increment(ref started) == 8)
            {
                firstEightStarted.TrySetResult();
            }

            await release.Task.WaitAsync(cancellationToken);
            Interlocked.Decrement(ref active);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var probe = CreateProbe(handler);
        var probes = Enumerable.Range(0, 12)
            .Select(index => probe.ProbeAsync(
                $"https://service-{index}.example.test",
                ReachabilityProbeScope.TrustedPrivate))
            .ToArray();

        await firstEightStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(8, maximumActive);

        release.TrySetResult();
        var statuses = await Task.WhenAll(probes);
        Assert.All(statuses, status => Assert.Equal("online", status));
    }

    [Fact]
    public async Task PublicOnly_probe_releases_global_slots_when_dns_ignores_cancellation()
    {
        var resolverCalls = 0;
        var allResolversStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var neverCompletes = new TaskCompletionSource<IPAddress[]>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var httpClient = new HttpClient(handler);
        using var probe = new HttpServiceReachabilityProbe(
            httpClient,
            httpClient,
            TimeProvider.System,
            (_, _) =>
            {
                if (Interlocked.Increment(ref resolverCalls) == 8)
                {
                    allResolversStarted.TrySetResult();
                }

                return neverCompletes.Task;
            },
            TimeSpan.FromSeconds(30),
            cacheCapacity: 256,
            probeTimeout: TimeSpan.FromMilliseconds(200));
        var blockedProbes = Enumerable.Range(0, 8)
            .Select(index => probe.ProbeAsync(
                $"https://blocked-{index}.example.test",
                ReachabilityProbeScope.PublicOnly))
            .ToArray();
        await allResolversStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var blockedStatuses = await Task.WhenAll(blockedProbes)
            .WaitAsync(TimeSpan.FromSeconds(2));
        var recoveredStatus = await probe.ProbeAsync(
                "https://recovered.example.test",
                ReachabilityProbeScope.TrustedPrivate)
            .WaitAsync(TimeSpan.FromSeconds(1));

        Assert.All(blockedStatuses, status => Assert.Equal("error", status));
        Assert.Equal("online", recoveredStatus);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task ProbeAsync_cancels_a_queued_probe_when_its_request_is_cancelled()
    {
        var requests = 0;
        var firstEightStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref requests) == 8)
            {
                firstEightStarted.TrySetResult();
            }

            await release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var probe = CreateProbe(handler);
        var activeProbes = Enumerable.Range(0, 8)
            .Select(index => probe.ProbeAsync(
                $"https://active-{index}.example.test",
                ReachabilityProbeScope.TrustedPrivate))
            .ToArray();
        await firstEightStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var cancellation = new CancellationTokenSource();
        var queuedProbe = probe.ProbeAsync(
            "https://queued.example.test",
            ReachabilityProbeScope.TrustedPrivate,
            cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queuedProbe);
        release.TrySetResult();
        await Task.WhenAll(activeProbes);
        Assert.Equal(8, requests);
    }

    [Fact]
    public async Task ProbeAsync_does_not_start_work_for_an_already_cancelled_request()
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var probe = CreateProbe(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe.ProbeAsync(
            "https://cancelled.example.test",
            ReachabilityProbeScope.TrustedPrivate,
            cancellation.Token));

        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task ProbeAsync_keeps_a_shared_probe_running_while_another_caller_is_waiting()
    {
        var requests = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            Interlocked.Increment(ref requests);
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var probe = CreateProbe(handler);
        using var cancellation = new CancellationTokenSource();

        var cancelledCaller = probe.ProbeAsync(
            "https://shared.example.test",
            ReachabilityProbeScope.TrustedPrivate,
            cancellation.Token);
        var remainingCaller = probe.ProbeAsync(
            "https://shared.example.test",
            ReachabilityProbeScope.TrustedPrivate);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledCaller);
        release.TrySetResult();
        Assert.Equal("online", await remainingCaller);
        Assert.Equal(1, requests);
    }

    [Fact]
    public void Personal_dashboard_only_trusts_services_unchanged_from_the_default()
    {
        var inherited = Service("grafana", "http://10.0.0.10");
        var changed = inherited with { Url = "http://10.0.0.11" };
        var added = Service("immich", "http://10.0.0.12");
        var defaultUrls = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [inherited.Id] = inherited.Url
        };

        Assert.Equal(
            ReachabilityProbeScope.TrustedPrivate,
            HopageEndpoints.GetReachabilityScope("personal", inherited, defaultUrls, false));
        Assert.Equal(
            ReachabilityProbeScope.PublicOnly,
            HopageEndpoints.GetReachabilityScope("personal", changed, defaultUrls, false));
        Assert.Equal(
            ReachabilityProbeScope.PublicOnly,
            HopageEndpoints.GetReachabilityScope("personal", added, defaultUrls, false));
        Assert.Equal(
            ReachabilityProbeScope.TrustedPrivate,
            HopageEndpoints.GetReachabilityScope("personal", added, defaultUrls, true));
    }

    [Fact]
    public async Task ProbeAsync_cancels_and_removes_a_shared_probe_after_all_callers_leave()
    {
        var requests = 0;
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            if (Interlocked.Increment(ref requests) == 1)
            {
                firstStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                finally
                {
                    firstCancelled.TrySetResult();
                }
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var probe = CreateProbe(handler);
        using var cancellation = new CancellationTokenSource();
        var firstProbe = probe.ProbeAsync(
            "https://retry.example.test",
            ReachabilityProbeScope.TrustedPrivate,
            cancellation.Token);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstProbe);
        await firstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(
            "online",
            await probe.ProbeAsync(
                "https://retry.example.test",
                ReachabilityProbeScope.TrustedPrivate));
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task ProbeAsync_evicts_completed_entries_when_the_cache_reaches_capacity()
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var httpClient = new HttpClient(handler);
        using var probe = new HttpServiceReachabilityProbe(
            httpClient,
            httpClient,
            TimeProvider.System,
            static (_, _) => Task.FromResult(Array.Empty<IPAddress>()),
            TimeSpan.FromSeconds(30),
            cacheCapacity: 2);

        foreach (var url in new[]
                 {
                     "https://first.example.test",
                     "https://second.example.test",
                     "https://third.example.test",
                     "https://first.example.test"
                 })
        {
            Assert.Equal(
                "online",
                await probe.ProbeAsync(url, ReachabilityProbeScope.TrustedPrivate));
        }

        Assert.Equal(4, requests);
    }

    [Fact]
    public async Task ProbeAsync_applies_cancellable_backpressure_when_all_cache_slots_are_in_flight()
    {
        var requests = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, cancellationToken) =>
        {
            Interlocked.Increment(ref requests);
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var httpClient = new HttpClient(handler);
        using var probe = new HttpServiceReachabilityProbe(
            httpClient,
            httpClient,
            TimeProvider.System,
            static (_, _) => Task.FromResult(Array.Empty<IPAddress>()),
            TimeSpan.FromSeconds(30),
            cacheCapacity: 1);
        var activeProbe = probe.ProbeAsync(
            "https://active.example.test",
            ReachabilityProbeScope.TrustedPrivate);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var cancellation = new CancellationTokenSource();
        var backpressuredProbe = probe.ProbeAsync(
            "https://backpressured.example.test",
            ReachabilityProbeScope.TrustedPrivate,
            cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backpressuredProbe);
        release.TrySetResult();
        Assert.Equal("online", await activeProbe);
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://10.0.0.1")]
    [InlineData("http://100.64.0.1")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://192.168.1.1")]
    [InlineData("http://[::1]")]
    [InlineData("http://[fc00::1]")]
    [InlineData("http://[fe80::1]")]
    public async Task PublicOnly_probe_rejects_non_public_ip_literals(string url)
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var probe = CreateProbe(handler);

        var status = await probe.ProbeAsync(url, ReachabilityProbeScope.PublicOnly);

        Assert.Equal("error", status);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task PublicOnly_probe_rejects_a_hostname_that_only_resolves_to_private_addresses()
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var httpClient = new HttpClient(handler);
        using var probe = new HttpServiceReachabilityProbe(
            httpClient,
            httpClient,
            TimeProvider.System,
            static (_, _) => Task.FromResult(new[] { IPAddress.Loopback, IPAddress.Parse("10.0.0.1") }),
            TimeSpan.FromSeconds(30),
            cacheCapacity: 256);

        var status = await probe.ProbeAsync(
            "http://private.example.test",
            ReachabilityProbeScope.PublicOnly);

        Assert.Equal("error", status);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task PublicOnly_probe_passes_only_validated_public_addresses_to_the_transport()
    {
        var publicAddress = IPAddress.Parse("93.184.216.34");
        var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(
                new[] { publicAddress },
                HttpServiceReachabilityProbe.GetValidatedAddresses(request));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var httpClient = new HttpClient(handler);
        using var probe = new HttpServiceReachabilityProbe(
            httpClient,
            httpClient,
            TimeProvider.System,
            (_, _) => Task.FromResult(new[] { IPAddress.Loopback, publicAddress }),
            TimeSpan.FromSeconds(30),
            cacheCapacity: 256);

        var status = await probe.ProbeAsync(
            "https://mixed.example.test",
            ReachabilityProbeScope.PublicOnly);

        Assert.Equal("online", status);
    }

    [Fact]
    public async Task Trusted_result_cache_is_not_reused_by_a_public_only_probe()
    {
        var requests = 0;
        var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var probe = CreateProbe(handler);

        Assert.Equal(
            "online",
            await probe.ProbeAsync(
                "http://127.0.0.1",
                ReachabilityProbeScope.TrustedPrivate));
        Assert.Equal(
            "error",
            await probe.ProbeAsync(
                "http://127.0.0.1",
                ReachabilityProbeScope.PublicOnly));
        Assert.Equal(1, requests);
    }

    private static void UpdateMaximum(ref int maximum, int candidate)
    {
        int observed;
        do
        {
            observed = maximum;
            if (candidate <= observed)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref maximum, candidate, observed) != observed);
    }

    private static HttpServiceReachabilityProbe CreateProbe(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler);
        return new HttpServiceReachabilityProbe(httpClient, httpClient);
    }

    private static ServiceItem Service(string id, string url) => new(
        id,
        id,
        url,
        "Apps",
        string.Empty,
        id[..Math.Min(2, id.Length)].ToUpperInvariant(),
        "unknown",
        []);

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => sendAsync(request, cancellationToken);
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => utcNow;

        public void Advance(TimeSpan duration) => utcNow = utcNow.Add(duration);
    }
}
