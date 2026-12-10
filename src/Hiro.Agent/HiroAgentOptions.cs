using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Hiro.Agent;

/// <summary>Options of <see cref="HiroAgent"/>; every one has a sensible default.</summary>
public sealed class HiroAgentOptions
{
    /// <summary>
    /// The integration's webhook secret. It verifies Niru's webhooks
    /// (<c>agent.Webhooks.Verify</c>) and signs <c>agent.Events.SendAsync</c>. Never shown by
    /// <c>ToString</c>.
    /// </summary>
    public string? WebhookSecret { get; set; }

    /// <summary>Per-attempt request timeout; 30 seconds by default. A timeout is never retried.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Retries of a <c>429</c> (always), or of a <c>502</c>/<c>503</c>/<c>504</c> or a connection
    /// error on <c>GET</c>, <c>PUT</c>, <c>DELETE</c> and the POST calls Niru guarantees are safe
    /// to repeat; 2 by default (3 attempts in all), <c>0</c> turns retries off. A <c>500</c> is
    /// never retried.
    /// </summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Allow a plain <c>http://</c> base URL outside <c>localhost</c>, <c>127.0.0.1</c> and <c>::1</c>.</summary>
    public bool AllowInsecure { get; set; }

    /// <summary>
    /// An <see cref="System.Net.Http.HttpClient"/> to send with, for example one from
    /// <c>IHttpClientFactory</c>. It is not disposed by <see cref="HiroAgent"/>, and its
    /// <c>BaseAddress</c>, default headers and <c>Timeout</c> are not used: every request carries
    /// an absolute URL, its own headers and <see cref="Timeout"/>. Leave its redirects off, so the
    /// key never follows a redirect to another host.
    /// </summary>
    public HttpClient? HttpClient { get; set; }

    /// <summary>
    /// A message handler to send through when <see cref="HttpClient"/> is not given (a test fake,
    /// a proxy). Not disposed by <see cref="HiroAgent"/>.
    /// </summary>
    public HttpMessageHandler? HttpHandler { get; set; }

    /// <summary>How to wait between retries; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> by default (replace it in tests).</summary>
    public Func<TimeSpan, CancellationToken, Task>? Delay { get; set; }
}
