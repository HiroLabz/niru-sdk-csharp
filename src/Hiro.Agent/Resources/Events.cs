using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary><c>agent.Events</c>: post a signed host event for outreach (spec 27.7, 27.8).</summary>
public sealed class Events
{
    private const string Purpose = "hiro-agent events v1";
    private readonly Transport _http;
    private readonly string? _webhookSecret;

    internal Events(Transport http, string? webhookSecret)
    {
        _http = http;
        _webhookSecret = webhookSecret;
    }

    /// <summary>
    /// <c>POST /v1/events</c>: report one host event for outreach and escalation.
    /// </summary>
    /// <remarks>
    /// On top of the server key, the body is signed the way Niru signs its own webhooks
    /// (<c>Hiro-Agent-Event-Id</c>, <c>Hiro-Agent-Timestamp</c>, <c>Hiro-Agent-Signature</c>) under
    /// a key derived from the webhook secret: <paramref name="webhookSecret"/>, else
    /// <see cref="HiroAgentOptions.WebhookSecret"/>. Without either this throws
    /// <see cref="InvalidOperationException"/> before any request is sent. A random
    /// <c>EventId</c> is used when none is given; it de-duplicates a retried post, so this call is
    /// retried on a gateway error. The answer's <c>Status</c> is <c>duplicate</c> for an event id
    /// already seen, <c>ignored</c> when the account has no active link, else <c>accepted</c>.
    /// </remarks>
    public Task<EventAck> SendAsync(
        HostEventIn input, string? webhookSecret = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var secret = webhookSecret ?? _webhookSecret;
        if (string.IsNullOrEmpty(secret))
        {
            throw new InvalidOperationException(
                "Events need the webhook secret: pass webhookSecret, or set HiroAgentOptions.WebhookSecret.");
        }

        if (string.IsNullOrEmpty(input.EventId))
        {
            input.EventId = Guid.NewGuid().ToString();
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(input, Transport.Json);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var request = new Request(HttpMethod.Post, "/v1/events") { RawBody = body, Idempotent = true };
        request.Headers.Add(new("Hiro-Agent-Event-Id", input.EventId));
        request.Headers.Add(new("Hiro-Agent-Timestamp", timestamp));
        request.Headers.Add(new("Hiro-Agent-Signature", WebhookSignature.Sign(DerivedKey(secret), timestamp, body)));
        return _http.CallAsync<EventAck>(request, cancellationToken);
    }

    /// <summary>
    /// The events signing key: the hex HMAC-SHA256 of the webhook secret over
    /// <c>"hiro-agent events v1"</c>, used (as text) as the HMAC key of the body's signature.
    /// </summary>
    internal static string DerivedKey(string webhookSecret) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookSecret), Encoding.UTF8.GetBytes(Purpose)))
            .ToLowerInvariant();
}

/// <summary><c>agent.EscalationPolicy</c>: how outreach events escalate (owner requirement 0.2).</summary>
public sealed class EscalationPolicy
{
    private readonly Transport _http;

    internal EscalationPolicy(Transport http) => _http = http;

    /// <summary><c>GET /v1/escalation-policy</c>: the integration's policy, or the built-in defaults.</summary>
    public Task<EscalationPolicyOut> GetAsync(CancellationToken cancellationToken = default) =>
        _http.CallAsync<EscalationPolicyOut>(new Request(HttpMethod.Get, "/v1/escalation-policy"), cancellationToken);

    /// <summary><c>PUT /v1/escalation-policy</c>: replace the integration's policy.</summary>
    public Task<EscalationPolicyOut> PutAsync(EscalationPolicyPut input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<EscalationPolicyOut>(
            new Request(HttpMethod.Put, "/v1/escalation-policy") { Body = input }, cancellationToken);
}
