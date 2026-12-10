using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary><c>agent.Sessions</c>: create, get, client tokens, MCP tokens, refresh and delete.</summary>
public sealed class Sessions
{
    private readonly Transport _http;

    internal Sessions(Transport http) => _http = http;

    /// <summary>
    /// <c>POST /v1/sessions</c>: store the user's delegated token and get back a short-lived
    /// <c>client_token</c> for the browser. Send <c>AuthTime</c> (the user's last interactive
    /// sign-in): approving an irreversible action later needs one within 5 minutes. Not retried on
    /// a gateway error, since a retry would create a second session.
    /// </summary>
    public Task<SessionCreated> CreateAsync(SessionCreate input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<SessionCreated>(new Request(HttpMethod.Post, "/v1/sessions") { Body = input }, cancellationToken);

    /// <summary><c>GET /v1/sessions/{id}</c>: a session, without any token.</summary>
    public Task<SessionOut> GetAsync(string sessionId, CancellationToken cancellationToken = default) =>
        _http.CallAsync<SessionOut>(new Request(HttpMethod.Get, $"/v1/sessions/{Request.Segment(sessionId)}"), cancellationToken);

    /// <summary><c>POST /v1/sessions/{id}/client-token</c>: a new client token bound to the same origin.</summary>
    public Task<ClientTokenOut> ClientTokenAsync(string sessionId, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ClientTokenOut>(
            new Request(HttpMethod.Post, $"/v1/sessions/{Request.Segment(sessionId)}/client-token"), cancellationToken);

    /// <summary><c>POST /v1/sessions/{id}/mcp-token</c>: mint the session's one MCP access token, shown once.</summary>
    public Task<McpTokenOut> McpTokenAsync(string sessionId, McpTokenIn input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<McpTokenOut>(
            new Request(HttpMethod.Post, $"/v1/sessions/{Request.Segment(sessionId)}/mcp-token") { Body = input },
            cancellationToken);

    /// <summary><c>DELETE /v1/sessions/{id}/mcp-token</c>: revoke the session's live MCP token at once.</summary>
    public Task RevokeMcpTokenAsync(string sessionId, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            new Request(HttpMethod.Delete, $"/v1/sessions/{Request.Segment(sessionId)}/mcp-token"), cancellationToken);

    /// <summary>
    /// <c>POST /v1/sessions/{id}/refresh</c>: replace the delegated token of an active session.
    /// Send <c>AuthTime</c> as on <see cref="CreateAsync"/>.
    /// </summary>
    public Task RefreshAsync(string sessionId, SessionRefresh input, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            new Request(HttpMethod.Post, $"/v1/sessions/{Request.Segment(sessionId)}/refresh") { Body = input },
            cancellationToken);

    /// <summary><c>DELETE /v1/sessions/{id}</c>: end a session.</summary>
    public Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(new Request(HttpMethod.Delete, $"/v1/sessions/{Request.Segment(sessionId)}"), cancellationToken);
}

/// <summary><c>agent.Links</c>: create and delete account links (spec 27.8).</summary>
public sealed class Links
{
    private readonly Transport _http;

    internal Links(Transport http) => _http = http;

    /// <summary>
    /// <c>POST /v1/links</c>. Safe to retry: it renews the account's existing unrevoked link in
    /// place instead of creating a second one.
    /// </summary>
    public Task<LinkOut> CreateAsync(LinkCreate input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<LinkOut>(new Request(HttpMethod.Post, "/v1/links") { Body = input, Idempotent = true }, cancellationToken);

    /// <summary><c>DELETE /v1/links/{id}</c>: revoke a link.</summary>
    public Task<LinkRevokedOut> DeleteAsync(string linkId, string tenantRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<LinkRevokedOut>(
            new Request(HttpMethod.Delete, $"/v1/links/{Request.Segment(linkId)}").With("tenant_ref", tenantRef),
            cancellationToken);
}
