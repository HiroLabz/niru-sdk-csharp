using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hiro.Agent.Models;

namespace Hiro.Agent.Tests;

/// <summary>
/// <c>coverage.json</c>: every server-key route Niru exposes, split into <c>facade</c> (wrapped in a
/// typed method) and <c>rawOnly</c> (left unwrapped on purpose, with a reason). The same file as
/// the Python and TypeScript SDKs', so the three facades stay in step.
/// </summary>
/// <remarks>
/// Every public method is driven once through a recording fake network, rather than reading the
/// route list by hand, so a dropped method or a wrong path shows up as a missing or extra route.
/// Run with <c>UPDATE_SDK_COVERAGE=1</c> to rewrite the facade list after adding a method.
/// </remarks>
internal static class CoverageTests
{
    private static readonly HashSet<string> ListRoutes =
    [
        "GET /v1/skills", "GET /v1/connectors", "GET /v1/connector-catalog", "GET /v1/users/tool-grants",
        "GET /v1/learned-skills",
    ];

    /// <summary>Call every facade method once.</summary>
    public static async Task Drive(HiroAgent agent)
    {
        const string t = "acme", u = "alice", id = "0b5d2b52-8a3b-4a0f-9d7e-2d2f5a8f0c11";
        var expires = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await agent.Sessions.CreateAsync(new SessionCreate
        {
            TenantRef = t, UserRef = u, DelegatedToken = Fixtures.Token, DelegatedTokenExpiresAt = expires,
            Origin = "https://app.example.com",
        });
        await agent.Sessions.GetAsync(id);
        await agent.Sessions.ClientTokenAsync(id);
        await agent.Sessions.McpTokenAsync(id, new McpTokenIn { Scopes = ["orders:read"] });
        await agent.Sessions.RevokeMcpTokenAsync(id);
        await agent.Sessions.RefreshAsync(id, new SessionRefresh { DelegatedToken = Fixtures.Token, DelegatedTokenExpiresAt = expires });
        await agent.Sessions.DeleteAsync(id);
        await agent.Links.CreateAsync(new LinkCreate { TenantRef = t, UserRef = u });
        await agent.Links.DeleteAsync(id, t);
        await agent.Tasks.CreateAsync(new TaskCreate
        {
            TenantRef = t, UserRef = u, DelegatedToken = Fixtures.Token, DelegatedTokenExpiresAt = expires,
        });
        await agent.Tasks.GetAsync(id, t, u);
        await agent.Tasks.ResumeAsync(id, new TaskResume { DelegatedToken = Fixtures.Token, DelegatedTokenExpiresAt = expires });
        await agent.Tasks.CancelAsync(id);
        await agent.Interactions.ListAsync(t);
        await agent.Conversations.ListAsync(t, u);
        await agent.Conversations.GetAsync(id, t, u);
        await agent.Conversations.SearchAsync(t, u, "invoices");
        await agent.Conversations.RenameAsync(id, t, u, "Invoices");
        await agent.Conversations.DeleteAsync(id, t, u);
        await agent.Memory.ListAsync(t, u);
        await agent.Memory.DeleteAsync(id, t, u);
        await agent.Users.ForgetAsync(t, u);
        await agent.Users.GetVoiceAsync(t, u);
        await agent.Users.SetVoiceAsync(t, u, null);
        await agent.Users.GetProfileAsync(t, u);
        await agent.Users.SetProfileAsync(t, u, "Prefers short answers.");
        await agent.Users.DeleteProfileAsync(t, u);
        await agent.Users.GetSettingsAsync(t, u);
        await agent.Users.SetSettingsAsync(t, u, new SettingsIn { WebTools = null });
        await agent.Users.McpCallsAsync(t, u);
        await agent.Users.ToolGrants.ListAsync(t, u);
        await agent.Users.ToolGrants.PutAsync("send_email", t, u);
        await agent.Users.ToolGrants.DeleteAsync("send_email", t, u);
        await agent.Voices.ListAsync();
        await agent.Events.SendAsync(new HostEventIn
        {
            Type = "payment.failed", OccurredAt = expires, TenantRef = t, UserRef = u, Severity = "critical",
            Subject = new EventSubject { Kind = "invoice", Id = "inv_9", Name = "Invoice #9" }, Summary = "Payment failed.",
        });
        await agent.EscalationPolicy.GetAsync();
        await agent.EscalationPolicy.PutAsync(new EscalationPolicyPut());
        await agent.Skills.ListAsync();
        await agent.Skills.GetAsync("research-helper");
        await agent.Skills.PutAsync("research-helper", new SkillPut { SkillMd = "---\nname: research-helper\n---\n" });
        await agent.Skills.DeleteAsync("research-helper");
        await agent.Connectors.ListAsync();
        await agent.Connectors.CatalogAsync();
        await agent.Connectors.PutAsync("linear", new ConnectorSpec { Name = "Linear" });
        await agent.Connectors.DeleteAsync("linear");
        await agent.ChatSettings.GetAsync();
        await agent.ChatSettings.PutAsync(new ChatSettingsPut());
        await agent.ChatSettings.PatchAsync(new ChatSettingsPatch { ShowReasoning = true });
        await agent.Feedback.ListAsync(t);
        await agent.Activity.ListAsync(t);
        await agent.Routines.ListAsync(t, u);
        await agent.Routines.PauseAsync(id, t, u);
        await agent.Routines.DeleteAsync(id, t, u);
        await agent.LearnedSkills.ListAsync();
        await agent.LearnedSkills.RollbackAsync(id, 1);
        await agent.TenantSkills.ListAsync(t);
        await agent.TenantSkills.PutAsync("refund-policy", t, new TenantSkillPut
        {
            Description = "How we refund.", SkillMd = "---\nname: refund-policy\n---\n", SourceRef = "skill-1",
        });
        await agent.TenantSkills.DeleteAsync("refund-policy", t);
    }

    /// <summary>The OpenAPI templates, most literal segments first, as (method, regex, coverage key).</summary>
    private static List<(string Method, Regex Pattern, string Key)> Templates()
    {
        var document = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures.Root, "openapi.json")))!;
        var found = new List<(string, Regex, string, int)>();
        foreach (var (path, item) in document["paths"]!.AsObject())
        {
            foreach (var (method, _) in item!.AsObject())
            {
                if (method is not ("get" or "post" or "put" or "patch" or "delete"))
                {
                    continue;
                }

                var regex = new Regex("^" + Regex.Replace(Regex.Escape(path), @"\\\{[^}]+}", "[^/]+") + "$");
                var key = $"{method.ToUpperInvariant()} {Regex.Replace(path, @"\{[^}]+\}", "*")}";
                found.Add((method.ToUpperInvariant(), regex, key, path.Count(c => c == '{')));
            }
        }

        return found.OrderBy(entry => entry.Item4).Select(entry => (entry.Item1, entry.Item2, entry.Item3)).ToList();
    }

    [Test]
    public static async Task EveryServerKeyRouteIsCovered()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = sent =>
        {
            var key = $"{sent.Method} {sent.Path}";
            if (sent.Method == "DELETE" && !sent.Path.StartsWith("/v1/links/") && !sent.Path.StartsWith("/v1/connectors/"))
            {
                return FakeHandler.Empty(204);
            }

            if (sent.Path.EndsWith("/refresh"))
            {
                return FakeHandler.Empty(204);
            }

            return FakeHandler.Json(200, ListRoutes.Contains(key) ? "[]" : "{}");
        };
        await Drive(agent);

        var templates = Templates();
        var recorded = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var sent in network.Requests)
        {
            var match = templates.FirstOrDefault(t => t.Method == sent.Method && t.Pattern.IsMatch(sent.Path));
            Assert.True(match.Key is not null, $"{sent.Method} {sent.Path} is not a route of openapi.json");
            recorded.Add(match.Key!);
        }

        var path = Path.Combine(Fixtures.Root, "coverage.json");
        var stored = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (Environment.GetEnvironmentVariable("UPDATE_SDK_COVERAGE") == "1")
        {
            stored["facade"] = new JsonArray(recorded.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
            File.WriteAllText(path, stored.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }

        var facade = stored["facade"]!.AsArray().Select(n => n!.GetValue<string>()).ToHashSet();
        var rawOnly = stored["rawOnly"]!.AsObject().Select(p => p.Key).ToHashSet();
        Assert.True(!facade.Overlaps(rawOnly), "a route is listed as both facade and rawOnly");
        var added = recorded.Except(facade).ToList();
        var removed = facade.Except(recorded).ToList();
        Assert.True(added.Count == 0 && removed.Count == 0,
            $"facade no longer matches coverage.json: added [{string.Join(", ", added)}], removed [{string.Join(", ", removed)}]");
    }

    [Test]
    public static void CoverageFileHoldsEveryKnownServerKeyRoute()
    {
        // The server-key routes of the Niru service, as the Python SDK's own coverage test lists them.
        string[] known =
        [
            "GET /v1/conversations", "GET /v1/conversations/*", "GET /v1/conversations/search",
            "PATCH /v1/conversations/*", "DELETE /v1/conversations/*", "GET /v1/escalation-policy",
            "PUT /v1/escalation-policy", "POST /v1/events", "GET /v1/interactions", "POST /v1/links",
            "DELETE /v1/links/*", "GET /v1/memory", "DELETE /v1/memory/*", "POST /v1/sessions",
            "GET /v1/sessions/*", "DELETE /v1/sessions/*", "POST /v1/sessions/*/client-token",
            "POST /v1/sessions/*/mcp-token", "DELETE /v1/sessions/*/mcp-token", "POST /v1/sessions/*/refresh",
            "POST /v1/tasks", "GET /v1/tasks/*", "POST /v1/tasks/*/cancel", "POST /v1/tasks/*/resume",
            "POST /v1/users/forget", "GET /v1/users/voice", "PUT /v1/users/voice", "GET /v1/users/profile",
            "PUT /v1/users/profile", "DELETE /v1/users/profile", "GET /v1/users/settings", "PUT /v1/users/settings",
            "GET /v1/users/tool-grants", "PUT /v1/users/tool-grants/*", "DELETE /v1/users/tool-grants/*",
            "GET /v1/voices", "GET /v1/skills", "GET /v1/skills/*", "PUT /v1/skills/*", "DELETE /v1/skills/*",
            "GET /v1/connector-catalog", "GET /v1/connectors", "PUT /v1/connectors/*", "DELETE /v1/connectors/*",
            "GET /v1/chat-settings", "PUT /v1/chat-settings", "PATCH /v1/chat-settings", "GET /v1/feedback",
            "GET /v1/activity", "GET /v1/routines", "POST /v1/routines/*/pause", "DELETE /v1/routines/*",
            "GET /v1/learned-skills", "POST /v1/learned-skills/*/rollback", "GET /v1/tenant-skills",
            "PUT /v1/tenant-skills/*", "DELETE /v1/tenant-skills/*",
        ];
        var stored = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures.Root, "coverage.json")))!.AsObject();
        var covered = stored["facade"]!.AsArray().Select(n => n!.GetValue<string>())
            .Concat(stored["rawOnly"]!.AsObject().Select(p => p.Key)).ToHashSet();
        var missing = known.Where(route => !covered.Contains(route)).ToList();
        Assert.True(missing.Count == 0, $"not covered: {string.Join(", ", missing)}");
    }
}
