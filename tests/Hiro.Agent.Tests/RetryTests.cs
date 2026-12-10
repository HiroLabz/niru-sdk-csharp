using System.Net.Http;
using Hiro.Agent.Models;

namespace Hiro.Agent.Tests;

/// <summary>The retry rule shared with the Python and TypeScript SDKs.</summary>
internal static class RetryTests
{
    private static SessionCreate Session() => new()
    {
        TenantRef = "acme", UserRef = "alice", DelegatedToken = Fixtures.Token,
        DelegatedTokenExpiresAt = DateTimeOffset.UnixEpoch, Origin = "https://app.example.com",
    };

    [Test]
    public static async Task A429IsRetriedHonouringRetryAfter()
    {
        Fixtures.Waits.Clear();
        var (agent, network) = Fixtures.Client();
        var calls = 0;
        network.Respond = _ => ++calls < 3
            ? FakeHandler.Json(429, """{"error":{"code":"rate_limited","message":"Slow down."}}""", new() { ["Retry-After"] = "1.5" })
            : FakeHandler.Json(201, "{}");
        await agent.Sessions.CreateAsync(Session());
        Assert.Equal(3, network.Requests.Count);
        Assert.Equal(TimeSpan.FromSeconds(1.5), Fixtures.Waits[0]);
    }

    [Test]
    public static async Task GatewayErrorsAreRetriedForGetButNotForAPlainPost()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Empty(503);
        var get = await Assert.ThrowsAsync<HiroAgentException>(() => agent.Voices.ListAsync());
        Assert.Equal(503, get.StatusCode);
        Assert.Equal(3, network.Requests.Count);

        network.Requests.Clear();
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Sessions.CreateAsync(Session()));
        Assert.Equal(1, network.Requests.Count);

        network.Requests.Clear();
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Tasks.ResumeAsync("t1", new TaskResume
        {
            DelegatedToken = Fixtures.Token, DelegatedTokenExpiresAt = DateTimeOffset.UnixEpoch,
        }));
        Assert.Equal(1, network.Requests.Count);

        network.Requests.Clear();
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.ChatSettings.PatchAsync(new ChatSettingsPatch()));
        Assert.Equal(1, network.Requests.Count);
    }

    [Test]
    public static async Task IdempotentPostsAreRetried()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Empty(502);
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Tasks.CancelAsync("t1"));
        Assert.Equal(3, network.Requests.Count);
        network.Requests.Clear();
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Users.ForgetAsync("acme", "alice"));
        Assert.Equal(3, network.Requests.Count);
        network.Requests.Clear();
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Routines.PauseAsync("r1", "acme", "alice"));
        Assert.Equal(3, network.Requests.Count);
    }

    [Test]
    public static async Task A500IsNeverRetried()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Json(500, """{"error":{"code":"internal","message":"Oops."}}""");
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Voices.ListAsync());
        Assert.Equal(1, network.Requests.Count);
    }

    [Test]
    public static async Task ConnectionErrorsAreRetriedOnlyWhereSafe()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        await Assert.ThrowsAsync<HttpRequestException>(() => agent.Voices.ListAsync());
        Assert.Equal(3, network.Requests.Count);
        network.Requests.Clear();
        await Assert.ThrowsAsync<HttpRequestException>(() => agent.Sessions.CreateAsync(Session()));
        Assert.Equal(1, network.Requests.Count);
        network.Requests.Clear();
        network.Respond = _ => throw new HttpRequestException(HttpRequestError.ResponseEnded, "cut off");
        await Assert.ThrowsAsync<HttpRequestException>(() => agent.Voices.ListAsync());
        Assert.Equal(1, network.Requests.Count);
    }

    [Test]
    public static async Task RetriesCanBeTurnedOff()
    {
        var (agent, network) = Fixtures.Client(maxRetries: 0);
        network.Respond = _ => FakeHandler.Empty(429);
        await Assert.ThrowsAsync<HiroAgentException>(() => agent.Voices.ListAsync());
        Assert.Equal(1, network.Requests.Count);
    }

    [Test]
    public static async Task ATimeoutIsNeverRetried()
    {
        var network = new SlowHandler();
        using var agent = new HiroAgent(Fixtures.Key, Fixtures.Base, new HiroAgentOptions
        {
            HttpHandler = network, Timeout = TimeSpan.FromMilliseconds(50),
        });
        await Assert.ThrowsAsync<TimeoutException>(() => agent.Voices.ListAsync());
        Assert.Equal(1, network.Calls);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        using var patient = new HiroAgent(Fixtures.Key, Fixtures.Base, new HiroAgentOptions { HttpHandler = network });
        await Assert.ThrowsAsync<OperationCanceledException>(() => patient.Voices.ListAsync(cancel.Token));
    }

    [Test]
    public static void BackoffIsExponentialCappedAndJittered()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(125), Transport.RetryDelay(0, null, () => 0));
        Assert.Equal(TimeSpan.FromMilliseconds(250), Transport.RetryDelay(0, null, () => 1));
        Assert.Equal(TimeSpan.FromMilliseconds(2000), Transport.RetryDelay(10, null, () => 0));
        Assert.Equal(TimeSpan.FromSeconds(7), Transport.RetryDelay(3, TimeSpan.FromSeconds(7)));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            return FakeHandler.Json(200, "{}");
        }
    }
}
