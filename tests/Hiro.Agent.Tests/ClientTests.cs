using System.Net.Http;
using System.Text.Json;
using Hiro.Agent.Models;

namespace Hiro.Agent.Tests;

/// <summary>Base URL, credentials, retries, errors and request bodies.</summary>
internal static class ClientTests
{
    private const string TaskJson = """
        {"task_id":"2f1e9c4d-0000-4000-8000-00000000000a","tenant_ref":"acme","user_ref":"alice",
         "conversation_id":null,"workflow":null,"status":"paused","pending_interaction":null,
         "result":null,"error":{"code":"budget_exceeded","reset_at":"2030-01-02T00:00:00Z"},
         "created_at":"2030-01-01T00:00:00Z","updated_at":"2030-01-01T00:00:00Z",
         "delegated_token_expires_at":"2030-01-01T12:00:00Z","a_field_from_a_newer_service":7}
        """;

    [Test]
    public static void BaseUrlRules()
    {
        Assert.Throws<ArgumentException>(() => new HiroAgent("hak_x", "http://agent.example.com"));
        Assert.Throws<ArgumentException>(() => new HiroAgent("hak_x", "ftp://agent.example.com"));
        Assert.Throws<ArgumentException>(() => new HiroAgent("hak_x", "not a url"));
        Assert.Throws<ArgumentException>(() => new HiroAgent("", Fixtures.Base));
        using var local = new HiroAgent("hak_x", "http://localhost:8100/");
        Assert.Equal("http://localhost:8100", local.BaseUrl);
        using var insecure = new HiroAgent("hak_x", "http://agent.internal", new HiroAgentOptions { AllowInsecure = true });
        Assert.Equal("http://agent.internal", insecure.BaseUrl);
    }

    [Test]
    public static void BaseUrlFallsBackToTheEnvironmentThenTheDefault()
    {
        var before = Environment.GetEnvironmentVariable(HiroAgent.BaseUrlEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HiroAgent.BaseUrlEnvironmentVariable, "https://niru.staging.example.com/");
            using (var fromEnv = new HiroAgent("hak_x"))
            {
                Assert.Equal("https://niru.staging.example.com", fromEnv.BaseUrl);
            }

            Environment.SetEnvironmentVariable(HiroAgent.BaseUrlEnvironmentVariable, null);
            using var fallback = new HiroAgent("hak_x");
            Assert.Equal(HiroAgent.DefaultBaseUrl, fallback.BaseUrl);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HiroAgent.BaseUrlEnvironmentVariable, before);
        }
    }

    [Test]
    public static async Task TheKeyIsSentOnlyAsBearerAndNeverPrinted()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Json(401, """{"error":{"code":"auth_invalid","message":"Bad key."}}""");
        var error = await Assert.ThrowsAsync<HiroAgentException>(() => agent.Voices.ListAsync());
        var sent = network.Requests.Single();
        Assert.Equal($"Bearer {Fixtures.Key}", sent.Headers["Authorization"]);
        Assert.True(sent.Headers["User-Agent"].StartsWith("hiro-agent-sdk-csharp/"), "user agent");
        Assert.True(!agent.ToString().Contains(Fixtures.Key), "ToString shows the key");
        Assert.True(!agent.Webhooks.ToString().Contains(Fixtures.Secret), "Webhooks.ToString shows the secret");
        Assert.True(!error.ToString().Contains(Fixtures.Key), "the exception shows the key");
        Assert.True(!new TaskCreate
        {
            TenantRef = "a", UserRef = "b", DelegatedToken = Fixtures.Token, DelegatedTokenExpiresAt = DateTimeOffset.UnixEpoch,
        }.ToString()!.Contains(Fixtures.Token), "a model's ToString shows the delegated token");
    }

    [Test]
    public static async Task ErrorEnvelopeIsRead()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Json(
            403,
            """{"error":{"code":"re_auth_required","message":"Sign in again.","retryable":false,"user_action":"reauth","field":"auth_time"}}""",
            new() { ["X-Correlation-Id"] = "corr-1" });
        var error = await Assert.ThrowsAsync<HiroAgentException>(() => agent.Tasks.GetAsync("t1"));
        Assert.Equal(403, error.StatusCode);
        Assert.Equal("re_auth_required", error.Code);
        Assert.Equal("Sign in again.", error.ErrorMessage);
        Assert.Equal("re_auth_required: Sign in again.", error.Message);
        Assert.Equal("reauth", error.UserAction);
        Assert.Equal("auth_time", error.Extra["field"].GetString());
        Assert.Equal("corr-1", error.CorrelationId);

        network.Respond = _ => FakeHandler.Json(418, "<html>teapot</html>");
        var unexpected = await Assert.ThrowsAsync<HiroAgentException>(() => agent.Tasks.GetAsync("t1"));
        Assert.Equal("http_error", unexpected.Code);
        Assert.Equal(418, unexpected.StatusCode);
    }

    [Test]
    public static async Task ResponsesKeepUnknownFields()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Json(200, TaskJson);
        var task = await agent.Tasks.GetAsync("2f1e9c4d-0000-4000-8000-00000000000a", "acme", "alice");
        Assert.Equal("paused", task.Status);
        Assert.Equal(Guid.Parse("2f1e9c4d-0000-4000-8000-00000000000a"), task.TaskId);
        Assert.Equal(7, task.AdditionalProperties!["a_field_from_a_newer_service"].GetInt32());
        Assert.Equal("/v1/tasks/2f1e9c4d-0000-4000-8000-00000000000a?tenant_ref=acme&user_ref=alice", network.Requests[0].PathAndQuery);
    }

    [Test]
    public static async Task PathSegmentsAndQueryValuesAreEncoded()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Empty(204);
        await agent.Skills.DeleteAsync("a/b c");
        Assert.Equal("/v1/skills/a%2Fb%20c", network.Requests[0].PathAndQuery);

        network.Respond = _ => FakeHandler.Json(200, """{"items":[],"next_cursor":null}""");
        await agent.Conversations.SearchAsync("acme", "alice", "a&b=c", before: new DateOnly(2030, 1, 2));
        var sent = network.Requests[1];
        Assert.Equal("a&b=c", sent.Query("q"));
        Assert.Equal("2030-01-02", sent.Query("before"));
        Assert.Equal(null, sent.Query("after"));

        await agent.Activity.ListAsync("acme", unattended: true, since: new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)));
        Assert.Equal("true", network.Requests[2].Query("unattended"));
        Assert.Equal("2030-01-01T00:00:00.0000000+02:00", network.Requests[2].Query("since"));
    }

    [Test]
    public static async Task OptionalFieldsAreLeftOutUnlessSetAndNullIsSentWhenAssigned()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Json(200, "{}");
        await agent.Users.SetSettingsAsync("acme", "alice", new SettingsIn { WebTools = null, ShowReasoning = true });
        using (var body = JsonDocument.Parse(network.Requests[0].Body))
        {
            var names = body.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToList();
            Assert.Equal("show_reasoning,web_tools", string.Join(",", names));
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("web_tools").ValueKind);
            Assert.Equal(JsonValueKind.True, body.RootElement.GetProperty("show_reasoning").ValueKind);
        }

        await agent.Users.SetVoiceAsync("acme", "alice", null);
        Assert.Equal("""{"voice":null}""", network.Requests[1].BodyText);

        await agent.ChatSettings.PatchAsync(new ChatSettingsPatch());
        Assert.Equal("{}", network.Requests[2].BodyText);
        Assert.Equal("application/json; charset=utf-8".Split(';')[0], network.Requests[2].Headers["Content-Type"].Split(';')[0]);
    }

    [Test]
    public static async Task TaskCreateFillsAnIdempotencyKeyAndKeepsItAcrossRetries()
    {
        var (agent, network) = Fixtures.Client();
        var calls = 0;
        network.Respond = _ => ++calls == 1
            ? FakeHandler.Empty(503)
            : FakeHandler.Json(202, """{"task_id":"2f1e9c4d-0000-4000-8000-00000000000a","status":"queued"}""");
        var input = new TaskCreate
        {
            TenantRef = "acme", UserRef = "alice", DelegatedToken = Fixtures.Token,
            DelegatedTokenExpiresAt = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Input = new() { ["text"] = "Summarise my invoices." },
        };
        var accepted = await agent.Tasks.CreateAsync(input);
        Assert.Equal("queued", accepted.Status);
        Assert.Equal(2, network.Requests.Count);
        Assert.Equal(network.Requests[0].BodyText, network.Requests[1].BodyText, "retried body");
        using var body = JsonDocument.Parse(network.Requests[0].Body);
        Assert.Equal(32, body.RootElement.GetProperty("idempotency_key").GetString()!.Length);
        Assert.Equal(Fixtures.Token, body.RootElement.GetProperty("delegated_token").GetString());
        Assert.True(!body.RootElement.TryGetProperty("workflow", out _), "an unset workflow is sent");

        var keyed = await agent.Tasks.CreateAsync(new TaskCreate
        {
            TenantRef = "acme", UserRef = "alice", DelegatedToken = Fixtures.Token,
            DelegatedTokenExpiresAt = DateTimeOffset.UnixEpoch, IdempotencyKey = "order-42", Workflow = null,
        });
        using var second = JsonDocument.Parse(network.Requests[2].Body);
        Assert.Equal("order-42", second.RootElement.GetProperty("idempotency_key").GetString());
        Assert.Equal(JsonValueKind.Null, second.RootElement.GetProperty("workflow").ValueKind);
    }
}
