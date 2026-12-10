using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Hiro.Agent;

/// <summary>
/// An error answered by Niru in the envelope of spec 16.5: <c>{"error": {"code", "message", ...}}</c>.
/// </summary>
/// <remarks>
/// The C# twin of <c>hiro_agent_sdk.HiroAgentError</c>. <see cref="Code"/> is the stable machine
/// code (<c>auth_invalid</c>, <c>session_expired</c>, <c>re_auth_required</c>, ...). A response
/// that is not in the envelope reads as <c>http_error</c>. Messages never contain request
/// bodies, keys or tokens.
/// </remarks>
public sealed class HiroAgentException : Exception
{
    /// <summary>Keep the envelope's fields.</summary>
    public HiroAgentException(
        int statusCode,
        string code,
        string errorMessage,
        bool retryable = false,
        string? userAction = null,
        IReadOnlyDictionary<string, JsonElement>? extra = null,
        string? correlationId = null)
        : base($"{code}: {errorMessage}")
    {
        StatusCode = statusCode;
        Code = code;
        ErrorMessage = errorMessage;
        Retryable = retryable;
        UserAction = userAction;
        Extra = extra ?? new Dictionary<string, JsonElement>();
        CorrelationId = correlationId;
    }

    /// <summary>The HTTP status code.</summary>
    public int StatusCode { get; }

    /// <summary>The stable machine code, such as <c>auth_invalid</c> or <c>budget_exceeded</c>.</summary>
    public string Code { get; }

    /// <summary>The service's human-readable message, without the code.</summary>
    public string ErrorMessage { get; }

    /// <summary>Whether the service says the same call may succeed later.</summary>
    public bool Retryable { get; }

    /// <summary>What the person can do about it, when the service says.</summary>
    public string? UserAction { get; }

    /// <summary>Any other fields of the envelope, such as <c>field</c>, <c>reset_at</c> or <c>retry_after</c>.</summary>
    public IReadOnlyDictionary<string, JsonElement> Extra { get; }

    /// <summary>The <c>X-Correlation-Id</c> response header, to quote to Niru support.</summary>
    public string? CorrelationId { get; }
}

/// <summary>
/// A webhook failed verification: a missing header, a bad signature, a stale timestamp or a body
/// that is not a JSON object.
/// </summary>
public sealed class WebhookVerificationException : Exception
{
    /// <summary>Say why.</summary>
    public WebhookVerificationException(string message)
        : base(message)
    {
    }
}
