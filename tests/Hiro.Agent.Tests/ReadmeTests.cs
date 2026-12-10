using System.Text.Json;
using Hiro.Agent.Models;

namespace Hiro.Agent.Tests;

/// <summary>The README's examples, compiled and run against the fake network so the docs cannot drift.</summary>
internal static class ReadmeTests
{
    private const string TaskJson = """
        {"task_id":"2f1e9c4d-0000-4000-8000-00000000000a","tenant_ref":"acme","user_ref":"alice","status":"waiting_input",
         "pending_interaction":{"id":"int_1","kind":"approval","payload":{},"allowed_decisions":["approve","reject"],
         "status":"pending","tenant_ref":"acme","user_ref":"alice","created_at":"2030-01-01T00:00:00Z"},
         "created_at":"2030-01-01T00:00:00Z","updated_at":"2030-01-01T00:00:00Z","delegated_token_expires_at":"2030-01-01T00:15:00Z"}
        """;

    [Test]
    public static async Task QuickStartTasksAndSettings()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = sent => sent.Path switch
        {
            "/v1/sessions" => FakeHandler.Json(201, """{"session_id":"0b5d2b52-8a3b-4a0f-9d7e-2d2f5a8f0c11","client_token":"hct_1","client_token_expires_at":"2030-01-01T00:15:00Z","conversation_id":"6f0b7e0c-3a8b-4d52-8f0e-1b2c3d4e5f60"}"""),
            "/v1/tasks" => FakeHandler.Json(202, """{"task_id":"2f1e9c4d-0000-4000-8000-00000000000a","status":"queued"}"""),
            var path when path.EndsWith("/resume") => FakeHandler.Json(202, """{"task_id":"2f1e9c4d-0000-4000-8000-00000000000a","status":"running"}"""),
            var path when path.StartsWith("/v1/tasks/") => FakeHandler.Json(200, TaskJson),
            _ => FakeHandler.Json(200, "{}"),
        };
        var userToken = Fixtures.Token;
        var lastInteractiveSignIn = DateTimeOffset.UtcNow.AddMinutes(-1);

        var session = await agent.Sessions.CreateAsync(new SessionCreate
        {
            TenantRef = "acme",
            UserRef = "alice",
            DelegatedToken = userToken,
            DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
            TimeZone = "Europe/Paris",
            AuthTime = lastInteractiveSignIn,
        });
        Assert.Equal("hct_1", session.ClientToken);
        using (var body = JsonDocument.Parse(network.Requests[0].Body))
        {
            Assert.Equal("Europe/Paris", body.RootElement.GetProperty("time_zone").GetString());
            Assert.True(body.RootElement.TryGetProperty("auth_time", out _), "auth_time is sent");
            Assert.True(!body.RootElement.TryGetProperty("locale", out _), "an unset locale is sent");
        }

        var accepted = await agent.Tasks.CreateAsync(new TaskCreate
        {
            TenantRef = "acme",
            UserRef = "alice",
            DelegatedToken = userToken,
            DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
            Input = new() { ["text"] = "Summarise this week's unpaid invoices." },
        });

        var task = await agent.Tasks.GetAsync(accepted.TaskId.ToString());
        if (task.Status == "waiting_input" && task.PendingInteraction is { } pending)
        {
            await agent.Tasks.ResumeAsync(task.TaskId.ToString(), new TaskResume
            {
                InteractionId = pending.Id,
                Decision = new Dictionary<string, object?> { ["type"] = "approve" },
                DelegatedToken = userToken,
                DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
                AuthTime = lastInteractiveSignIn,
            });
        }

        var resume = network.Requests.Last();
        Assert.Equal("/v1/tasks/2f1e9c4d-0000-4000-8000-00000000000a/resume", resume.Path);
        using (var body = JsonDocument.Parse(resume.Body))
        {
            Assert.Equal("int_1", body.RootElement.GetProperty("interaction_id").GetString());
            Assert.Equal("approve", body.RootElement.GetProperty("decision").GetProperty("type").GetString());
        }

        await agent.Users.SetSettingsAsync("acme", "alice", new SettingsIn { ShowReasoning = true, WebTools = null });
        await agent.ChatSettings.PatchAsync(new ChatSettingsPatch { ReasoningEffort = null });
        Assert.Equal("""{"reasoning_effort":null}""", network.Requests.Last().BodyText);
    }

    [Test]
    public static void WebhookRouteShape()
    {
        var (agent, _) = Fixtures.Client();
        var raw = """{"type":"task.paused","data":{"error":{"reset_at":"2030-01-02T00:00:00Z"}}}"""u8.ToArray();
        var stamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Hiro-Agent-Event-Id"] = "evt_9",
            ["Hiro-Agent-Timestamp"] = stamp,
            ["Hiro-Agent-Signature"] = WebhookSignature.Sign(Fixtures.Secret, stamp, raw),
        };

        // As in the README: header lookup by name, the raw bytes, no clock override.
        var delivery = agent.Webhooks.Verify(name => headers.GetValueOrDefault(name) ?? "", raw);
        Assert.Equal("task.paused", delivery.Type);
        Assert.True(WebhookSignature.EventTypes.Contains(delivery.Type!), "a known event type");
        Assert.Equal("evt_9", delivery.Id);
    }
}
