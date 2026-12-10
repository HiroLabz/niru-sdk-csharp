using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary>
/// <c>agent.Connectors</c>: third-party MCP connectors registered for the integration (spec 27.14).
/// A person's own OAuth sign-in to a connector happens in the browser client, never with the
/// server key.
/// </summary>
public sealed class Connectors
{
    private readonly Transport _http;

    internal Connectors(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/connectors</c>: every connector registered for the integration, oldest first; a
    /// stored client secret is never shown (<c>ClientSecretSet</c> only).
    /// </summary>
    public Task<List<ConnectorOut>> ListAsync(CancellationToken cancellationToken = default) =>
        _http.CallAsync<List<ConnectorOut>>(new Request(HttpMethod.Get, "/v1/connectors"), cancellationToken);

    /// <summary>
    /// <c>GET /v1/connector-catalog</c>: the vetted catalog of official vendor-hosted MCP servers.
    /// Only entries a person verified live are listed; <paramref name="all"/> adds the others.
    /// </summary>
    public Task<List<CatalogEntryOut>> CatalogAsync(bool all = false, CancellationToken cancellationToken = default) =>
        _http.CallAsync<List<CatalogEntryOut>>(
            new Request(HttpMethod.Get, "/v1/connector-catalog").With("all", all ? "true" : null), cancellationToken);

    /// <summary>
    /// <c>PUT /v1/connectors/{slug}</c>: register or fully replace a connector. <c>McpUrl</c> must be
    /// <c>https</c> (or a local address in development). The client secret is sealed at rest and
    /// never read back: leave it unset to keep the stored one.
    /// </summary>
    public Task<ConnectorOut> PutAsync(string slug, ConnectorSpec input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ConnectorOut>(
            new Request(HttpMethod.Put, $"/v1/connectors/{Request.Segment(slug)}") { Body = input }, cancellationToken);

    /// <summary>
    /// <c>PUT /v1/connectors/{slug}</c> from a catalog entry: copies its name, URL or OAuth
    /// endpoints, scopes and transport. An <c>oauth_api</c> entry (<c>google-meet</c>,
    /// <c>microsoft-teams</c>) has no dynamic client registration: pass your own client id and
    /// secret, and for Teams a <c>tenant</c> setting.
    /// </summary>
    public Task<ConnectorOut> PutFromCatalogAsync(
        string slug, string catalog, string? clientId = null, string? clientSecret = null,
        IReadOnlyDictionary<string, string>? settings = null, CancellationToken cancellationToken = default)
    {
        var body = new ConnectorFromCatalog { Catalog = catalog };
        if (clientId is not null)
        {
            body.ClientId = clientId;
        }

        if (clientSecret is not null)
        {
            body.ClientSecret = clientSecret;
        }

        if (settings is { Count: > 0 })
        {
            // `tenant` is the one setting the service knows; any other key is passed through so the
            // service, not this SDK, says it is not allowed.
            var stored = new ConnectorSettings();
            foreach (var (key, value) in settings)
            {
                if (key == "tenant")
                {
                    stored.Tenant = value;
                }
                else
                {
                    stored.AdditionalProperties ??= new();
                    stored.AdditionalProperties[key] = System.Text.Json.JsonSerializer.SerializeToElement(value);
                }
            }

            body.Settings = stored;
        }

        return _http.CallAsync<ConnectorOut>(
            new Request(HttpMethod.Put, $"/v1/connectors/{Request.Segment(slug)}") { Body = body }, cancellationToken);
    }

    /// <summary><c>DELETE /v1/connectors/{slug}</c>: remove a connector and every person's connection to it.</summary>
    public Task<ConnectorDeleted> DeleteAsync(string slug, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ConnectorDeleted>(
            new Request(HttpMethod.Delete, $"/v1/connectors/{Request.Segment(slug)}"), cancellationToken);
}

/// <summary>
/// <c>agent.ChatSettings</c>: the chat UI's starter suggestions, follow-ups, reasoning, learning
/// review and web tools for the integration.
/// </summary>
public sealed class ChatSettings
{
    private readonly Transport _http;

    internal ChatSettings(Transport http) => _http = http;

    /// <summary><c>GET /v1/chat-settings</c>: the integration's settings, or the defaults when none was ever set.</summary>
    public Task<ChatSettingsOut> GetAsync(CancellationToken cancellationToken = default) =>
        _http.CallAsync<ChatSettingsOut>(new Request(HttpMethod.Get, "/v1/chat-settings"), cancellationToken);

    /// <summary>
    /// <c>PUT /v1/chat-settings</c>: replace the whole row. A field left unset takes the service's
    /// own default, not the integration's previous value; use <see cref="PatchAsync"/> to change one.
    /// </summary>
    public Task<ChatSettingsOut> PutAsync(ChatSettingsPut input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ChatSettingsOut>(new Request(HttpMethod.Put, "/v1/chat-settings") { Body = input }, cancellationToken);

    /// <summary>
    /// <c>PATCH /v1/chat-settings</c>: change only the fields set on <paramref name="input"/>; every
    /// other stored value stays. <c>ReasoningEffort = null</c> goes back to the model's default.
    /// Not retried on a gateway error.
    /// </summary>
    public Task<ChatSettingsOut> PatchAsync(ChatSettingsPatch input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ChatSettingsOut>(new Request(HttpMethod.Patch, "/v1/chat-settings") { Body = input }, cancellationToken);
}

/// <summary><c>agent.Feedback</c>: people's thumbs up and down on messages.</summary>
public sealed class Feedback
{
    private readonly Transport _http;

    internal Feedback(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/feedback</c>: one tenant's message feedback, newest first. <paramref name="rating"/>
    /// is <c>up</c> or <c>down</c>; <paramref name="limit"/> is 1 to 200 (50 by default).
    /// </summary>
    public Task<FeedbackPage> ListAsync(
        string tenantRef, string? conversationId = null, string? rating = null, DateTimeOffset? since = null,
        int? limit = null, int? offset = null, CancellationToken cancellationToken = default) =>
        _http.CallAsync<FeedbackPage>(
            new Request(HttpMethod.Get, "/v1/feedback")
                .With("tenant_ref", tenantRef).With("conversation_id", conversationId).With("rating", rating)
                .With("since", since).With("limit", limit).With("offset", offset),
            cancellationToken);
}

/// <summary><c>agent.Activity</c>: the assistant's action trail.</summary>
public sealed class Activity
{
    private readonly Transport _http;

    internal Activity(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/activity</c>: one tenant's recorded tool calls (ran, refused or rejected), newest
    /// first; arguments and results are never stored. <paramref name="initiator"/> is
    /// <c>person</c>, <c>task</c>, <c>background</c>, <c>schedule</c> or <c>channel_async</c>;
    /// <paramref name="unattended"/> true means every kind but <c>person</c> (sending both is
    /// <c>invalid_input</c>).
    /// </summary>
    public Task<ServerActivityPage> ListAsync(
        string tenantRef, string? userRef = null, string? conversationId = null, string? taskId = null,
        string? initiator = null, bool? unattended = null, DateTimeOffset? since = null, int? limit = null,
        int? offset = null, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ServerActivityPage>(
            new Request(HttpMethod.Get, "/v1/activity")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("conversation_id", conversationId)
                .With("task_id", taskId).With("initiator", initiator).With("unattended", unattended)
                .With("since", since).With("limit", limit).With("offset", offset),
            cancellationToken);
}

/// <summary>
/// <c>agent.Routines</c>: a user's scheduled routines. Routines are created, edited and resumed in
/// conversation by the person; the server key can only list, pause and delete them.
/// </summary>
public sealed class Routines
{
    private readonly Transport _http;

    internal Routines(Transport http) => _http = http;

    /// <summary><c>GET /v1/routines</c>: one user's routines, oldest first; empty without an active link.</summary>
    public Task<RoutinePage> ListAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<RoutinePage>(Users.Owned(HttpMethod.Get, "/v1/routines", tenantRef, userRef), cancellationToken);

    /// <summary><c>POST /v1/routines/{id}/pause</c>: stop a routine; pausing a paused one changes nothing.</summary>
    public Task<RoutineOut> PauseAsync(
        string routineId, string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<RoutineOut>(
            new Request(HttpMethod.Post, $"/v1/routines/{Request.Segment(routineId)}/pause") { Idempotent = true }
                .With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);

    /// <summary><c>DELETE /v1/routines/{id}</c>: remove a routine; a second delete is <c>not_found</c>.</summary>
    public Task DeleteAsync(string routineId, string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            Users.Owned(HttpMethod.Delete, $"/v1/routines/{Request.Segment(routineId)}", tenantRef, userRef),
            cancellationToken);
}
