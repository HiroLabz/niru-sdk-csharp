using System.Text;
using System.Text.Json;
using Hiro.Agent.Models;

namespace Hiro.Agent.Tests;

/// <summary>Webhook verification and event signing, checked against vectors from the Node SDK.</summary>
internal static class SignatureTests
{
    private const string Body = """{"type":"task.completed","data":{"task_id":"t1"}}""";

    // From @hiro/agent-server's dist/webhooks.js `sign(secret, 1700000000, Body)`.
    private const string NodeSignature = "v1=dd87dc688ff4b0cc6b6109143594cc0769353837f3c1cc5747c1f5b9d128c994";

    // HMAC-SHA256(secret, "hiro-agent events v1") as hex, then sign(derived, 1700000000, {"event_id":"evt_1"}).
    private const string NodeDerivedKey = "eb7ebf3e4b90112f46e7915fae39c31c83db6f7b40deb395a01645b38c33c186";
    private const string NodeEventSignature = "v1=9f11be576c98563b1aab9c53d5ad33ac4ebfc5f31876447e07a65050f2c96d36";

    private static readonly DateTimeOffset SignedAt = DateTimeOffset.FromUnixTimeSeconds(1700000000);

    private static Dictionary<string, string> Headers(string signature, string stamp = "1700000000") => new()
    {
        ["Hiro-Agent-Event-Id"] = "evt_1",
        ["Hiro-Agent-Timestamp"] = stamp,
        ["Hiro-Agent-Signature"] = signature,
    };

    [Test]
    public static void SignMatchesTheNodeSdk()
    {
        Assert.Equal(NodeSignature, WebhookSignature.Sign(Fixtures.Secret, "1700000000", Encoding.UTF8.GetBytes(Body)));
        Assert.Equal(NodeDerivedKey, Hiro.Agent.Resources.Events.DerivedKey(Fixtures.Secret));
        Assert.Equal(NodeEventSignature, WebhookSignature.Sign(NodeDerivedKey, "1700000000", """{"event_id":"evt_1"}"""u8));
    }

    [Test]
    public static void AGoodDeliveryVerifies()
    {
        var (agent, _) = Fixtures.Client();
        var verified = agent.Webhooks.Verify(Headers(NodeSignature), Encoding.UTF8.GetBytes(Body), now: SignedAt.AddSeconds(299));
        Assert.Equal("evt_1", verified.Id);
        Assert.Equal("task.completed", verified.Type);
        Assert.Equal(SignedAt, verified.Timestamp);
        Assert.Equal("t1", verified.Data.GetProperty("data").GetProperty("task_id").GetString());

        // Header lookup by function (ASP.NET Core style), lower-case names, and a rotation list.
        var lower = Headers($"v1=0000, {NodeSignature}").ToDictionary(p => p.Key.ToLowerInvariant(), p => p.Value);
        var viaFunc = WebhookSignature.Verify(
            Fixtures.Secret, name => lower.GetValueOrDefault(name), Encoding.UTF8.GetBytes(Body), now: SignedAt);
        Assert.Equal("evt_1", viaFunc.Id);
    }

    [Test]
    public static void BadDeliveriesAreRefused()
    {
        var body = Encoding.UTF8.GetBytes(Body);
        string Refusal(Dictionary<string, string> headers, byte[]? raw = null, DateTimeOffset? now = null) =>
            Assert.Throws<WebhookVerificationException>(
                () => WebhookSignature.Verify(Fixtures.Secret, headers, raw ?? body, now: now ?? SignedAt)).Message;

        Assert.Equal("The signature does not match.", Refusal(Headers("v1=deadbeef")));
        Assert.Equal("The signature does not match.", Refusal(Headers(NodeSignature), Encoding.UTF8.GetBytes(Body + " ")));
        Assert.Equal("The timestamp is too old or in the future.", Refusal(Headers(NodeSignature), now: SignedAt.AddSeconds(301)));
        Assert.Equal("The timestamp is too old or in the future.", Refusal(Headers(NodeSignature), now: SignedAt.AddSeconds(-301)));
        Assert.Equal("The timestamp is not valid.", Refusal(Headers(NodeSignature, "17e8")));
        var missing = Headers(NodeSignature);
        missing.Remove("Hiro-Agent-Event-Id");
        Assert.Equal("Missing header hiro-agent-event-id.", Refusal(missing));

        var array = "[1]"u8.ToArray();
        Assert.Equal("The body is not a JSON object.",
            Refusal(Headers(WebhookSignature.Sign(Fixtures.Secret, "1700000000", array)), array));
        var text = "not json"u8.ToArray();
        Assert.Equal("The body is not JSON.",
            Refusal(Headers(WebhookSignature.Sign(Fixtures.Secret, "1700000000", text)), text));

        using var noSecret = new HiroAgent(Fixtures.Key, Fixtures.Base);
        Assert.Throws<WebhookVerificationException>(() => noSecret.Webhooks.Verify(Headers(NodeSignature), body, now: SignedAt));
    }

    [Test]
    public static async Task EventsAreSignedOverTheExactBytesSent()
    {
        var (agent, network) = Fixtures.Client();
        network.Respond = _ => FakeHandler.Json(202, """{"status":"accepted"}""");
        var ack = await agent.Events.SendAsync(new HostEventIn
        {
            Type = "payment.failed", OccurredAt = SignedAt, TenantRef = "acme", UserRef = "alice", Severity = "critical",
            Subject = new EventSubject { Kind = "invoice", Id = "inv_9", Name = "Invoice #9" }, Summary = "Payment failed.",
            Data = new() { ["amount"] = 12.5 },
        });
        Assert.Equal("accepted", ack.Status);
        var sent = network.Requests.Single();
        var stamp = sent.Headers["Hiro-Agent-Timestamp"];
        var expected = WebhookSignature.Sign(Hiro.Agent.Resources.Events.DerivedKey(Fixtures.Secret), stamp, sent.Body);
        Assert.Equal(expected, sent.Headers["Hiro-Agent-Signature"]);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal(sent.Headers["Hiro-Agent-Event-Id"], body.RootElement.GetProperty("event_id").GetString());
        Assert.Equal(36, body.RootElement.GetProperty("event_id").GetString()!.Length);
        Assert.True(Math.Abs(long.Parse(stamp) - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < 60, "timestamp is now");
    }

    [Test]
    public static async Task EventsWithoutASecretFailBeforeAnyRequest()
    {
        var network = new FakeHandler();
        using var agent = new HiroAgent(Fixtures.Key, Fixtures.Base, new HiroAgentOptions { HttpHandler = network });
        await Assert.ThrowsAsync<InvalidOperationException>(() => agent.Events.SendAsync(new HostEventIn
        {
            Type = "x", OccurredAt = SignedAt, TenantRef = "acme", UserRef = "alice", Severity = "info",
            Subject = new EventSubject { Kind = "k", Id = "i", Name = "n" }, Summary = "s",
        }));
        Assert.Equal(0, network.Requests.Count);
    }
}

/// <summary>Reading a local skill folder for <c>Skills.UploadFolderAsync</c>.</summary>
internal static class SkillFolderTests
{
    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hiro-agent-skill-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Test]
    public static async Task AFolderIsReadAndUploaded()
    {
        var folder = NewFolder();
        try
        {
            File.WriteAllText(Path.Combine(folder, "SKILL.md"), "---\nname: research-helper\ndescription: Helps.\n---\nBody\n");
            Directory.CreateDirectory(Path.Combine(folder, "references", "deep"));
            File.WriteAllText(Path.Combine(folder, "references", "deep", "notes.md"), "notes");
            File.WriteAllText(Path.Combine(folder, "README.md"), "not sent");
            var (agent, network) = Fixtures.Client();
            network.Respond = _ => FakeHandler.Json(200, """{"name":"research-helper"}""");
            await agent.Skills.UploadFolderAsync(folder);
            var sent = network.Requests.Single();
            Assert.Equal("PUT /v1/skills/research-helper", $"{sent.Method} {sent.Path}");
            using var body = JsonDocument.Parse(sent.Body);
            var files = body.RootElement.GetProperty("files");
            Assert.Equal("notes", files.GetProperty("references/deep/notes.md").GetString());
            Assert.Equal(1, files.EnumerateObject().Count());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public static async Task ScriptsAndMissingPartsAreRefusedBeforeAnyRequest()
    {
        var folder = NewFolder();
        try
        {
            var missing = await Assert.ThrowsAsync<ArgumentException>(() => SkillFolder.ReadAsync(folder));
            Assert.True(missing.Message.Contains("has no SKILL.md"), missing.Message);

            File.WriteAllText(Path.Combine(folder, "SKILL.md"), "---\ndescription: No name.\n---\n");
            var noName = await Assert.ThrowsAsync<ArgumentException>(() => SkillFolder.ReadAsync(folder));
            Assert.True(noName.Message.Contains("has no 'name'"), noName.Message);

            Directory.CreateDirectory(Path.Combine(folder, "scripts"));
            var (agent, network) = Fixtures.Client();
            var scripts = await Assert.ThrowsAsync<ArgumentException>(() => agent.Skills.UploadFolderAsync(folder));
            Assert.True(scripts.Message.StartsWith(SkillFolder.ScriptsRefusal), scripts.Message);
            Assert.Equal(0, network.Requests.Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
