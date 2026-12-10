using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary><c>agent.Tasks</c>: create, get, resume and cancel background tasks.</summary>
/// <remarks>
/// A task can come back <c>paused</c>, not only <c>waiting_input</c>, <c>waiting_auth</c>,
/// <c>completed</c> or <c>failed</c>: Niru refused it for <c>budget_exceeded</c> or
/// <c>rate_limited</c>, and it resumes by itself at <c>error.reset_at</c> (webhook
/// <c>task.paused</c>). <c>tenantRef</c> and <c>userRef</c> find a task whose index entry expired.
/// </remarks>
public sealed class Tasks
{
    private readonly Transport _http;

    internal Tasks(Transport http) => _http = http;

    /// <summary>
    /// <c>POST /v1/tasks</c>: queue a workflow, or the agent loop when <c>Workflow</c> is unset,
    /// for one user. A random <c>IdempotencyKey</c> is used when none is given; a retried call
    /// with the same key returns the existing task, so this call is retried on a gateway error.
    /// </summary>
    public Task<TaskAccepted> CreateAsync(TaskCreate input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrEmpty(input.IdempotencyKey))
        {
            input.IdempotencyKey = Guid.NewGuid().ToString("N");
        }

        return _http.CallAsync<TaskAccepted>(
            new Request(HttpMethod.Post, "/v1/tasks") { Body = input, Idempotent = true }, cancellationToken);
    }

    /// <summary><c>GET /v1/tasks/{id}</c>: status, pending interaction, result or error.</summary>
    public Task<TaskOut> GetAsync(
        string taskId, string? tenantRef = null, string? userRef = null, CancellationToken cancellationToken = default) =>
        _http.CallAsync<TaskOut>(
            new Request(HttpMethod.Get, $"/v1/tasks/{Request.Segment(taskId)}")
                .With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);

    /// <summary>
    /// <c>POST /v1/tasks/{id}/resume</c>: a decision (<c>InteractionId</c> and <c>Decision</c>
    /// such as <c>{"type": "approve"}</c>), or a fresh delegated token alone, continues the task.
    /// Approving an irreversible action needs an <c>AuthTime</c> within the last 5 minutes, else
    /// <c>re_auth_required</c>. Never retried automatically.
    /// </summary>
    public Task<TaskAccepted> ResumeAsync(
        string taskId, TaskResume input, string? tenantRef = null, string? userRef = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<TaskAccepted>(
            new Request(HttpMethod.Post, $"/v1/tasks/{Request.Segment(taskId)}/resume") { Body = input }
                .With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);

    /// <summary>
    /// <c>POST /v1/tasks/{id}/cancel</c>: end the task and its pending interactions. Safe to retry:
    /// a one-way status change that never overwrites a final status.
    /// </summary>
    public Task<TaskAccepted> CancelAsync(
        string taskId, string? tenantRef = null, string? userRef = null, CancellationToken cancellationToken = default) =>
        _http.CallAsync<TaskAccepted>(
            new Request(HttpMethod.Post, $"/v1/tasks/{Request.Segment(taskId)}/cancel") { Idempotent = true }
                .With("tenant_ref", tenantRef).With("user_ref", userRef),
            cancellationToken);
}

/// <summary><c>agent.Interactions</c>: list approvals and questions waiting on people.</summary>
public sealed class Interactions
{
    private readonly Transport _http;

    internal Interactions(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/interactions</c>: one page of a tenant's (or one user's) interactions.
    /// <paramref name="status"/> is <c>pending</c> (the service's default), <c>resolved</c>,
    /// <c>cancelled</c> or <c>expired</c>; pass <c>NextCursor</c> back as <paramref name="cursor"/>.
    /// </summary>
    public Task<InteractionPage> ListAsync(
        string tenantRef, string? userRef = null, string? status = null, int? limit = null, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<InteractionPage>(
            new Request(HttpMethod.Get, "/v1/interactions")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("status", status)
                .With("limit", limit).With("cursor", cursor),
            cancellationToken);
}
