using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary><c>agent.Conversations</c>: list, read, search, rename and delete a user's conversations.</summary>
public sealed class Conversations
{
    private readonly Transport _http;

    internal Conversations(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/conversations</c>: one page, most recently created first; <paramref name="origin"/>
    /// keeps the conversations of one surface.
    /// </summary>
    public Task<ConversationPage> ListAsync(
        string tenantRef, string userRef, int? limit = null, string? cursor = null, string? origin = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<ConversationPage>(
            new Request(HttpMethod.Get, "/v1/conversations")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("limit", limit)
                .With("cursor", cursor).With("origin", origin),
            cancellationToken);

    /// <summary><c>GET /v1/conversations/{id}</c>: one page of messages, oldest first.</summary>
    public Task<MessagePage> GetAsync(
        string conversationId, string tenantRef, string userRef, int? limit = null, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<MessagePage>(
            new Request(HttpMethod.Get, $"/v1/conversations/{Request.Segment(conversationId)}")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("limit", limit).With("cursor", cursor),
            cancellationToken);

    /// <summary>
    /// <c>GET /v1/conversations/search</c>: the best matching message of up to
    /// <paramref name="limit"/> conversations, best first. <paramref name="q"/> is 1 to 200
    /// characters read as plain words; <paramref name="before"/> and <paramref name="after"/>
    /// bound the messages by date.
    /// </summary>
    public Task<SearchPage> SearchAsync(
        string tenantRef, string userRef, string q, int? limit = null, DateOnly? before = null, DateOnly? after = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<SearchPage>(
            new Request(HttpMethod.Get, "/v1/conversations/search")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("q", q).With("limit", limit)
                .With("before", before).With("after", after),
            cancellationToken);

    /// <summary>
    /// <c>PATCH /v1/conversations/{id}</c>: give the conversation the person's own title, 1 to 120
    /// characters after trimming, on one line (else <c>invalid_input</c> on <c>body.title</c>). A
    /// renamed conversation is never titled automatically again.
    /// </summary>
    public Task<ConversationOut> RenameAsync(
        string conversationId, string tenantRef, string userRef, string title,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<ConversationOut>(
            new Request(HttpMethod.Patch, $"/v1/conversations/{Request.Segment(conversationId)}")
            {
                Body = new ConversationRename { Title = title },
            }.With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);

    /// <summary><c>DELETE /v1/conversations/{id}</c>.</summary>
    public Task DeleteAsync(
        string conversationId, string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            new Request(HttpMethod.Delete, $"/v1/conversations/{Request.Segment(conversationId)}")
                .With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);
}

/// <summary><c>agent.Memory</c>: what Niru remembers about a user.</summary>
public sealed class Memory
{
    private readonly Transport _http;

    internal Memory(Transport http) => _http = http;

    /// <summary><c>GET /v1/memory</c>: one page.</summary>
    public Task<MemoryPage> ListAsync(
        string tenantRef, string userRef, int? limit = null, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<MemoryPage>(
            new Request(HttpMethod.Get, "/v1/memory")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("limit", limit).With("cursor", cursor),
            cancellationToken);

    /// <summary><c>DELETE /v1/memory/{id}</c>: forget one remembered item.</summary>
    public Task DeleteAsync(string memoryId, string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            new Request(HttpMethod.Delete, $"/v1/memory/{Request.Segment(memoryId)}")
                .With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);
}
