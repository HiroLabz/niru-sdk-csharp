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

    private const string RoutineId = "7a1c2e3d-0000-4000-8000-0000000000b1";

    [Test]
    public static async Task ResourceSections()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = sent => (sent.Method, sent.Path) switch
        {
            ("GET", "/v1/voices") => FakeHandler.Json(200, """{"checked":"2030-01-01","models":[],"voices":[{"id":"xai/tts-1:eve","name":"Eve","languages":["en"]}],"default":null}"""),
            (_, "/v1/users/voice") => FakeHandler.Json(200, """{"voice":"xai/tts-1:eve","default":null,"effective":"xai/tts-1:eve"}"""),
            (_, "/v1/escalation-policy") => FakeHandler.Json(200, "{}"),
            (_, "/v1/events") => FakeHandler.Json(202, """{"status":"accepted"}"""),
            ("GET", "/v1/skills") => FakeHandler.Json(200, """[{"name":"research-helper","description":"d","source":"integration","enabled":true}]"""),
            (_, var path) when path.StartsWith("/v1/skills/") => FakeHandler.Json(200, """{"name":"research-helper","description":"d","source":"integration","enabled":true,"skill_md":"x"}"""),
            ("GET", "/v1/connectors") => FakeHandler.Json(200, """[{"slug":"linear","name":"Linear","scopes":[],"enabled":true,"client_secret_set":false}]"""),
            (_, var path) when path.StartsWith("/v1/connectors/") => FakeHandler.Json(200, """{"slug":"linear","name":"Linear","scopes":["issues:read"],"enabled":true}"""),
            (_, "/v1/chat-settings") => FakeHandler.Json(200, """{"starter_suggestions":[],"followups_enabled":true}"""),
            (_, "/v1/feedback") => FakeHandler.Json(200, """{"items":[{"conversation_id":"6f0b7e0c-3a8b-4d52-8f0e-1b2c3d4e5f60","turn_id":"t1","rating":"down","comment":null,"updated_at":"2030-01-01T00:00:00Z"}]}"""),
            (_, "/v1/activity") => FakeHandler.Json(200, """{"items":[]}"""),
            ("GET", "/v1/routines") => FakeHandler.Json(200, $$"""{"items":[{"id":"{{RoutineId}}","name":"Morning digest","schedule_text":"weekdays at 9","enabled":true}]}"""),
            (_, var path) when path.StartsWith("/v1/routines/") => FakeHandler.Json(200, $$"""{"id":"{{RoutineId}}","name":"Morning digest","enabled":false}"""),
            (_, var path) when path.StartsWith("/v1/sessions/") => FakeHandler.Json(404, """{"error":{"code":"not_found","message":"No such session.","retryable":false}}"""),
            _ => FakeHandler.Json(200, "{}"),
        };
        var skillMd = "---\nname: research-helper\ndescription: Helps research.\n---\n\nBe brief.\n";
        var sessionId = Guid.NewGuid().ToString();
        var seen = new List<string>();
        void Log(string line) => seen.Add(line);

        // Resources and errors
        var notFound = false;
        try
        {
            await agent.Sessions.GetAsync(sessionId);
        }
        catch (HiroAgentException e) when (e.Code == "not_found")
        {
            notFound = true;
        }
        Assert.True(notFound, "the not_found filter catches");

        // Voice choice
        var catalog = await agent.Voices.ListAsync();
        var choice = await agent.Users.SetVoiceAsync("acme", "alice", catalog.Voices[0].Id);
        Log(choice.Effective!);
        await agent.Users.SetVoiceAsync("acme", "alice", null);
        Assert.Equal("""{"voice":null}""", network.Requests.Last().BodyText);

        // Events and escalation
        await agent.EscalationPolicy.PutAsync(new EscalationPolicyPut
        {
            Rules = [new EscalationRule { EventType = "payment.*", MinSeverity = "warning" }],
            CriticalSteps =
            [
                new EscalationStep { Channel = "call", WaitS = 0 },
                new EscalationStep { Channel = "email", WaitS = 0 },
            ],
        });
        await agent.Events.SendAsync(new HostEventIn
        {
            EventId = "evt_42",
            Type = "payment.failed",
            OccurredAt = DateTimeOffset.UtcNow,
            TenantRef = "acme",
            UserRef = "alice",
            Severity = "critical",
            Subject = new EventSubject { Kind = "invoice", Id = "inv_9", Name = "Invoice #9" },
            Summary = "Payment failed.",
        });
        var sentEvent = network.Requests.Last();
        Assert.True(sentEvent.Headers.Keys.Any(k => k.Equals("Hiro-Agent-Signature", StringComparison.OrdinalIgnoreCase)), "the event is signed");

        // Skills
        foreach (var skill in await agent.Skills.ListAsync())
        {
            Log($"{skill.Name} {skill.Source} {skill.Enabled}");
        }
        await agent.Skills.PutAsync("research-helper", new SkillPut
        {
            SkillMd = skillMd,
            Files = new() { ["references/style.md"] = "Write plainly, one action per message." },
            Enabled = true,
        });
        await agent.Skills.DeleteAsync("research-helper");

        // Connectors
        await agent.Connectors.PutAsync("linear", new ConnectorSpec
        {
            Name = "Linear",
            McpUrl = "https://mcp.linear.app/mcp",
            Scopes = ["issues:read"],
        });
        foreach (var connector in await agent.Connectors.ListAsync())
        {
            Log($"{connector.Slug} {connector.ClientSecretSet}");
        }
        await agent.Connectors.DeleteAsync("linear");

        // Chat settings and feedback
        var settings = await agent.ChatSettings.GetAsync();
        await agent.ChatSettings.PutAsync(new ChatSettingsPut
        {
            StarterSuggestions = ["Plan a trip", "Draft an email"],
            FollowupsEnabled = true,
            ReasoningEffort = "medium",
            ShowReasoning = true,
        });
        var page = await agent.Feedback.ListAsync("acme", rating: "down", limit: 20);
        Assert.Equal("/v1/feedback", network.Requests.Last().Path);
        foreach (var item in page.Items)
        {
            Log($"{item.ConversationId} {item.TurnId} {item.Rating} {item.Comment}");
        }

        // Routines and activity
        var activity = await agent.Activity.ListAsync("acme", unattended: true, limit: 20);
        foreach (var row in activity.Items)
        {
            Log($"{row.At} {row.Title} {row.Outcome} {row.InitiatorKind}");
        }
        var routines = await agent.Routines.ListAsync("acme", "alice");
        foreach (var routine in routines.Items)
        {
            Log($"{routine.Name} {routine.ScheduleText} {routine.Enabled}");
        }
        await agent.Routines.PauseAsync(routines.Items[0].Id.ToString(), "acme", "alice");
        Assert.True(network.Requests.Last().Path.Contains(RoutineId), "pauses the listed routine");
        Assert.True(seen.Contains("Morning digest weekdays at 9 True"), "routine fields read back");
        Assert.True(seen.Contains("research-helper integration True"), "skill fields read back");
    }
}
