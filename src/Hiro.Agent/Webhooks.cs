using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Hiro.Agent;

/// <summary>A verified webhook: its id, signing time, event type and the decoded body.</summary>
/// <param name="Id">The <c>Hiro-Agent-Event-Id</c> header; de-duplicate deliveries by it.</param>
/// <param name="Timestamp">When Niru signed the delivery.</param>
/// <param name="Type">The body's <c>type</c> (or <c>event</c>), such as <c>task.completed</c>; null when absent.</param>
/// <param name="Data">The whole JSON body.</param>
public sealed record WebhookEvent(string Id, DateTimeOffset Timestamp, string? Type, JsonElement Data);

/// <summary>
/// Webhook signatures (spec 16.4), the twin of <c>hiro_agent_sdk.webhooks</c>.
/// </summary>
/// <remarks>
/// Niru signs <c>&lt;timestamp&gt;.&lt;body&gt;</c> with HMAC-SHA256 under the integration's
/// webhook secret and sends <c>Hiro-Agent-Event-Id</c>, <c>Hiro-Agent-Timestamp</c> (Unix seconds)
/// and <c>Hiro-Agent-Signature: v1=&lt;hex&gt;</c>. A receiver rejects a timestamp more than five
/// minutes away and de-duplicates by event id. <c>task.paused</c> means the task was refused for
/// <c>budget_exceeded</c> or <c>rate_limited</c> and continues by itself at
/// <c>data.error.reset_at</c>. A delivery of a type missing from <see cref="EventTypes"/> (sent by
/// a newer service) still verifies.
/// </remarks>
public static class WebhookSignature
{
    /// <summary>The event id header.</summary>
    public const string EventIdHeader = "hiro-agent-event-id";

    /// <summary>The signing time header, in Unix seconds.</summary>
    public const string TimestampHeader = "hiro-agent-timestamp";

    /// <summary>The signature header, <c>v1=&lt;hex&gt;</c>; several during a secret rotation.</summary>
    public const string SignatureHeader = "hiro-agent-signature";

    /// <summary>How far a timestamp may be from now: five minutes.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(300);

    /// <summary>The event types Niru sends today.</summary>
    public static readonly IReadOnlySet<string> EventTypes = new HashSet<string>
    {
        "task.waiting_input",
        "task.waiting_auth",
        "task.paused",
        "task.completed",
        "task.failed",
        "task.cancelled",
        "interaction.expired",
        "integration.degraded",
        "message.feedback",
        "usage.recorded",
    };

    /// <summary>The <c>Hiro-Agent-Signature</c> value for <paramref name="body"/>, as Niru computes it.</summary>
    public static string Sign(string secret, string timestamp, ReadOnlySpan<byte> body)
    {
        if (string.IsNullOrEmpty(secret))
        {
            throw new WebhookVerificationException("No webhook secret is configured.");
        }

        var prefix = Encoding.UTF8.GetBytes(timestamp + ".");
        var message = new byte[prefix.Length + body.Length];
        prefix.CopyTo(message, 0);
        body.CopyTo(message.AsSpan(prefix.Length));
        return "v1=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message)).ToLowerInvariant();
    }

    /// <summary>
    /// Verify a delivery and return its event; throws <see cref="WebhookVerificationException"/>.
    /// </summary>
    /// <param name="secret">The integration's webhook secret.</param>
    /// <param name="header">Looks up a request header by name, ignoring case, for example
    /// <c>name =&gt; Request.Headers[name]</c> in ASP.NET Core; null when absent.</param>
    /// <param name="body">The raw request body exactly as received, never re-encoded JSON.</param>
    /// <param name="tolerance">How far the timestamp may be from now; <see cref="Tolerance"/> by default.</param>
    /// <param name="now">Overrides "now", for tests.</param>
    public static WebhookEvent Verify(
        string secret, Func<string, string?> header, ReadOnlySpan<byte> body, TimeSpan? tolerance = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(header);
        var eventId = Required(header, EventIdHeader);
        var stamp = Required(header, TimestampHeader);
        if (stamp.Length == 0 || !stamp.All(char.IsAsciiDigit)
            || !long.TryParse(stamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            throw new WebhookVerificationException("The timestamp is not valid.");
        }

        var moment = (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds() / 1000.0;
        if (Math.Abs(moment - seconds) > (tolerance ?? Tolerance).TotalSeconds)
        {
            throw new WebhookVerificationException("The timestamp is too old or in the future.");
        }

        var expected = Encoding.ASCII.GetBytes(Sign(secret, stamp, body));
        var offered = Required(header, SignatureHeader)
            .Replace(',', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matched = false;
        foreach (var item in offered)
        {
            // Compare every offered signature, so the time taken never says which one matched.
            if (item.StartsWith("v1=", StringComparison.Ordinal)
                && CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(item)))
            {
                matched = true;
            }
        }

        if (!matched)
        {
            throw new WebhookVerificationException("The signature does not match.");
        }

        JsonElement data;
        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            data = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new WebhookVerificationException("The body is not JSON.");
        }

        if (data.ValueKind != JsonValueKind.Object)
        {
            throw new WebhookVerificationException("The body is not a JSON object.");
        }

        string? type = null;
        if (data.TryGetProperty("type", out var kind) || data.TryGetProperty("event", out kind))
        {
            type = kind.ValueKind == JsonValueKind.String ? kind.GetString() : null;
        }

        return new WebhookEvent(eventId, DateTimeOffset.FromUnixTimeSeconds(seconds), type, data);
    }

    /// <summary>
    /// Verify a delivery whose headers are name/value pairs (a dictionary, for example); names
    /// are matched without regard to case.
    /// </summary>
    public static WebhookEvent Verify(
        string secret, IEnumerable<KeyValuePair<string, string>> headers, ReadOnlySpan<byte> body,
        TimeSpan? tolerance = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            map[name] = value;
        }

        return Verify(secret, name => map.TryGetValue(name, out var value) ? value : null, body, tolerance, now);
    }

    private static string Required(Func<string, string?> header, string name)
    {
        var value = header(name);
        if (string.IsNullOrEmpty(value))
        {
            throw new WebhookVerificationException($"Missing header {name}.");
        }

        return value.Trim();
    }
}

/// <summary><c>agent.Webhooks</c>: verification with the webhook secret given to the client.</summary>
public sealed class Webhooks
{
    private readonly string? _secret;

    internal Webhooks(string? secret) => _secret = secret;

    /// <summary>
    /// Verify a delivery with <paramref name="secret"/>, else the client's webhook secret. Pass the
    /// raw body exactly as received: never parse and re-encode the JSON first, which changes bytes
    /// and breaks the signature.
    /// </summary>
    public WebhookEvent Verify(
        Func<string, string?> header, ReadOnlySpan<byte> body, string? secret = null, TimeSpan? tolerance = null,
        DateTimeOffset? now = null) =>
        WebhookSignature.Verify(Secret(secret), header, body, tolerance, now);

    /// <summary>Verify a delivery whose headers are name/value pairs.</summary>
    public WebhookEvent Verify(
        IEnumerable<KeyValuePair<string, string>> headers, ReadOnlySpan<byte> body, string? secret = null,
        TimeSpan? tolerance = null, DateTimeOffset? now = null) =>
        WebhookSignature.Verify(Secret(secret), headers, body, tolerance, now);

    /// <summary>Hides the secret.</summary>
    public override string ToString() => "Webhooks()";

    private string Secret(string? given) =>
        given ?? _secret ?? throw new WebhookVerificationException("No webhook secret is configured.");
}
