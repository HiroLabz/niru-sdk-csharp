using System;
using Hiro.Agent.Resources;

namespace Hiro.Agent;

/// <summary>
/// The server client of Niru: <c>new HiroAgent(apiKey, baseUrl)</c>, with the integration's server
/// key (<c>hak_...</c>). The C# twin of <c>hiro_agent_sdk.HiroAgent</c> (Python) and
/// <c>@hiro/agent-server</c> (Node).
/// </summary>
/// <remarks>
/// <para>
/// Run it on your backend only: the server key and the user's delegated token never belong in a
/// browser or a shipped app. Give the browser the <c>ClientToken</c> from
/// <see cref="Sessions"/>.<c>CreateAsync</c> instead.
/// </para>
/// <para>
/// The key is sent only to the base URL, as <c>Authorization: Bearer &lt;key&gt;</c>, and never
/// appears in <see cref="ToString"/>, exceptions or logs. Redirects are not followed. The client is
/// thread-safe; create one per process and dispose it at shutdown.
/// </para>
/// </remarks>
public sealed class HiroAgent : IDisposable
{
    /// <summary>The address used when neither the constructor nor <see cref="BaseUrlEnvironmentVariable"/> gives one.</summary>
    public const string DefaultBaseUrl = "https://niru.xiakra.com";

    /// <summary>The environment variable read when no base URL is given.</summary>
    public const string BaseUrlEnvironmentVariable = "HIRO_AGENT_BASE_URL";

    private static readonly string[] LocalHosts = { "localhost", "127.0.0.1", "::1", "[::1]" };
    private readonly Transport _transport;

    /// <summary>Open the client.</summary>
    /// <param name="apiKey">The integration's server key (<c>hak_...</c>).</param>
    /// <param name="baseUrl">Niru's address; else <c>HIRO_AGENT_BASE_URL</c>, else <see cref="DefaultBaseUrl"/>.
    /// HTTPS is required unless the host is local or <see cref="HiroAgentOptions.AllowInsecure"/> is set.</param>
    /// <param name="options">Webhook secret, timeout, retries and HTTP plumbing.</param>
    /// <exception cref="ArgumentException">The key is empty, or the base URL is not an allowed http(s) URL.</exception>
    public HiroAgent(string apiKey, string? baseUrl = null, HiroAgentOptions? options = null)
    {
        if (string.IsNullOrEmpty(apiKey))
        {
            throw new ArgumentException("apiKey is required.", nameof(apiKey));
        }

        options ??= new HiroAgentOptions();
        BaseUrl = ResolveBaseUrl(baseUrl, options.AllowInsecure);
        _transport = new Transport(BaseUrl, apiKey, options);
        Sessions = new Sessions(_transport);
        Links = new Links(_transport);
        Tasks = new Tasks(_transport);
        Interactions = new Interactions(_transport);
        Conversations = new Conversations(_transport);
        Memory = new Memory(_transport);
        Users = new Users(_transport);
        Voices = new Voices(_transport);
        Events = new Events(_transport, options.WebhookSecret);
        EscalationPolicy = new EscalationPolicy(_transport);
        Skills = new Skills(_transport);
        Connectors = new Connectors(_transport);
        ChatSettings = new ChatSettings(_transport);
        Feedback = new Feedback(_transport);
        Activity = new Activity(_transport);
        Routines = new Routines(_transport);
        LearnedSkills = new LearnedSkills(_transport);
        TenantSkills = new TenantSkills(_transport);
        Webhooks = new Webhooks(options.WebhookSecret);
    }

    /// <summary>The base URL every request goes to, without a trailing slash.</summary>
    public string BaseUrl { get; }

    /// <summary>Sessions and client tokens for signed-in users.</summary>
    public Sessions Sessions { get; }

    /// <summary>Account links.</summary>
    public Links Links { get; }

    /// <summary>Background tasks.</summary>
    public Tasks Tasks { get; }

    /// <summary>Approvals and questions waiting on people.</summary>
    public Interactions Interactions { get; }

    /// <summary>A user's conversations.</summary>
    public Conversations Conversations { get; }

    /// <summary>What Niru remembers about a user.</summary>
    public Memory Memory { get; }

    /// <summary>Forget, voice, profile, settings, MCP calls and tool grants of a user.</summary>
    public Users Users { get; }

    /// <summary>The voice catalog.</summary>
    public Voices Voices { get; }

    /// <summary>Signed host events for outreach.</summary>
    public Events Events { get; }

    /// <summary>How outreach events escalate.</summary>
    public EscalationPolicy EscalationPolicy { get; }

    /// <summary>The integration's own Agent Skills.</summary>
    public Skills Skills { get; }

    /// <summary>Third-party MCP connectors.</summary>
    public Connectors Connectors { get; }

    /// <summary>The chat UI's settings.</summary>
    public ChatSettings ChatSettings { get; }

    /// <summary>Message feedback.</summary>
    public Feedback Feedback { get; }

    /// <summary>The assistant's action trail.</summary>
    public Activity Activity { get; }

    /// <summary>A user's scheduled routines.</summary>
    public Routines Routines { get; }

    /// <summary>Skills the assistant saved itself.</summary>
    public LearnedSkills LearnedSkills { get; }

    /// <summary>Workspace skills of one tenant.</summary>
    public TenantSkills TenantSkills { get; }

    /// <summary>Webhook verification with <see cref="HiroAgentOptions.WebhookSecret"/>.</summary>
    public Webhooks Webhooks { get; }

    /// <summary>The short printed form: the base URL only, never the key.</summary>
    public override string ToString() => $"HiroAgent(BaseUrl={BaseUrl})";

    /// <summary>Close the HTTP client this instance opened (never one passed in options).</summary>
    public void Dispose() => _transport.Dispose();

    private static string ResolveBaseUrl(string? given, bool allowInsecure)
    {
        var raw = !string.IsNullOrEmpty(given)
            ? given
            : Environment.GetEnvironmentVariable(BaseUrlEnvironmentVariable) is { Length: > 0 } fromEnv
                ? fromEnv
                : DefaultBaseUrl;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
        {
            throw new ArgumentException("baseUrl must be an http(s) URL.", nameof(given));
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !allowInsecure && Array.IndexOf(LocalHosts, uri.Host) < 0)
        {
            throw new ArgumentException("baseUrl must use HTTPS.", nameof(given));
        }

        return raw.TrimEnd('/');
    }
}
