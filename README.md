# Niru server SDK for C#

`Hiro.Agent.Sdk` is the server-side SDK for Niru (`hiro-agent`). It runs on your backend, never in a
browser or a shipped app. It calls Niru's server API with your integration's server key (`hak_...`):
it creates sessions and client tokens for signed-in users, starts and resumes tasks, reads
conversations, interactions and memory, manages a user's voice, profile, settings and "always allow"
tools, sends signed outreach events, manages the escalation policy, uploads Agent Skills, registers
connectors, manages chat settings, and lists feedback, activity, routines and learned skills. It also
verifies Niru's signed webhooks.

It is the C# twin of [`hiro_agent_sdk`](https://github.com/HiroLabz/niru-sdk-python) (Python) and
[`@hiro/agent-server`](https://github.com/HiroLabz/niru-sdk-typescript) (Node): the same routes, the
same retry rule and the same signatures. The browser side (`@hiro/agent-client`, `@hiro/agent-ui`)
talks to Niru with the short-lived client token your backend hands it.

- .NET 8 or later. No dependencies beyond the base class library.
- Every call is `async` and takes an optional `CancellationToken`.
- Request and response types in `Hiro.Agent.Models` are generated from Niru's OpenAPI document.

## Install

The package is not on nuget.org yet. Reference the project from a clone:

```xml
<ProjectReference Include="../niru-sdk-csharp/src/Hiro.Agent/Hiro.Agent.csproj" />
```

or build a package and add it from a local feed:

```sh
dotnet pack src/Hiro.Agent -c Release -o ./artifacts
dotnet add package Hiro.Agent.Sdk --source ./artifacts
```

## Quick start

```csharp
using Hiro.Agent;
using Hiro.Agent.Models;

using var agent = new HiroAgent(
    apiKey: Environment.GetEnvironmentVariable("HIRO_AGENT_API_KEY")!,
    baseUrl: "https://niru.xiakra.com",
    new HiroAgentOptions { WebhookSecret = Environment.GetEnvironmentVariable("HIRO_AGENT_WEBHOOK_SECRET") });

var session = await agent.Sessions.CreateAsync(new SessionCreate
{
    TenantRef = "acme",
    UserRef = "alice",
    DelegatedToken = userToken,
    DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
    TimeZone = "Europe/Paris",
    AuthTime = lastInteractiveSignIn,   // alice's last interactive sign-in to your product
});
// Give session.ClientToken to the browser. Never give it the server key or the delegated token.
```

`baseUrl` is optional: without it the client reads `HIRO_AGENT_BASE_URL`, then uses
`https://niru.xiakra.com`. Plain `http://` is refused except for `localhost`, `127.0.0.1` and `::1`,
unless `AllowInsecure` is set. Create one `HiroAgent` per process (it is thread-safe) and dispose it
at shutdown. With `IHttpClientFactory`, pass its client as `HiroAgentOptions.HttpClient`.

## The rules that matter

1. **The server key never leaves your server.** Hand the browser `ClientToken` from
   `Sessions.CreateAsync` or `Sessions.ClientTokenAsync`. The key is sent only to the base URL, as
   `Authorization: Bearer`, and never appears in `ToString()`, exceptions or logs.
2. **Send `AuthTime` on `Sessions.CreateAsync`, `Sessions.RefreshAsync` and an approving
   `Tasks.ResumeAsync`.** Approving an irreversible action needs a sign-in within the last 5 minutes;
   without one the call fails with `HiroAgentException` and `Code == "re_auth_required"`.
3. **Verify webhooks on the raw body.** Read the request body as bytes and pass those bytes to
   `Webhooks.Verify`. Parsing and re-encoding the JSON first changes the bytes and breaks the signature.
4. **A task can come back `paused`.** Niru refused it for `budget_exceeded` or `rate_limited`; it
   resumes by itself at `error.reset_at`. Handle the `task.paused` webhook or poll `Tasks.GetAsync`.
5. **`Events.SendAsync` needs the webhook secret.** Set `HiroAgentOptions.WebhookSecret` or pass it
   per call; without either the call throws `InvalidOperationException` before any request is sent.
6. **A skill folder with `scripts/` is refused before any request.** Niru has no sandbox to run a
   skill's scripts yet. Keep instructions and reference text under `references/` and `assets/`.

## Tasks and approvals

```csharp
var accepted = await agent.Tasks.CreateAsync(new TaskCreate
{
    TenantRef = "acme",
    UserRef = "alice",
    DelegatedToken = userToken,
    DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
    Input = new() { ["text"] = "Summarise this week's unpaid invoices." },  // no Workflow: the agent loop
});

var task = await agent.Tasks.GetAsync(accepted.TaskId.ToString());
if (task.Status == "waiting_input" && task.PendingInteraction is { } pending)
{
    await agent.Tasks.ResumeAsync(task.TaskId.ToString(), new TaskResume
    {
        InteractionId = pending.Id,
        Decision = new Dictionary<string, object?> { ["type"] = "approve" },
        DelegatedToken = userToken,
        DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
        AuthTime = lastInteractiveSignIn,
    });
}
```

`Tasks.CreateAsync` picks a random `IdempotencyKey` when you leave it unset. Set your own (an order
id, say) to make a repeated call return the existing task instead of starting another.

## Webhooks (ASP.NET Core)

```csharp
app.MapPost("/niru/webhooks", async (HttpRequest request, HiroAgent agent) =>
{
    using var buffer = new MemoryStream();
    await request.Body.CopyToAsync(buffer);
    WebhookEvent delivery;
    try
    {
        delivery = agent.Webhooks.Verify(name => request.Headers[name].ToString(), buffer.ToArray());
    }
    catch (WebhookVerificationException)
    {
        return Results.Unauthorized();
    }

    if (await AlreadySeen(delivery.Id)) return Results.Ok();   // de-duplicate by event id
    await Handle(delivery.Type, delivery.Data);                // Data is the whole JSON body
    return Results.Ok();
});
```

`Verify` checks the `Hiro-Agent-Signature` (`v1=<hex>`, several accepted during a secret rotation)
over `<timestamp>.<body>`, refuses a timestamp more than five minutes away, and parses the body. It
also takes headers as name/value pairs, and `WebhookSignature.Verify(secret, ...)` works without a
client. `WebhookSignature.EventTypes` lists today's event types; a newer type still verifies.

## Leaving a field out versus clearing it

A request field the service lets you set to `null` is an `Optional<T>`. Left alone it is not sent, so
the stored value stays. Assigned, even `null`, it is sent:

```csharp
await agent.Users.SetSettingsAsync("acme", "alice", new SettingsIn
{
    ShowReasoning = true,   // changed
    WebTools = null,        // cleared: follows the product's setting again
});                         // every other setting stays as it is

await agent.ChatSettings.PatchAsync(new ChatSettingsPatch { ReasoningEffort = null });  // the model's default
```

Fields the service requires are C# `required` members, so a missing one fails at compile time.

## Errors

Niru's error envelope becomes a `HiroAgentException` with `StatusCode`, `Code` (`auth_invalid`,
`session_expired`, `invalid_input`, `budget_exceeded`, ...), `ErrorMessage`, `Retryable`,
`UserAction`, `Extra` (for example `field`, `reset_at`, `retry_after`) and `CorrelationId` (the
`X-Correlation-Id` header, to quote to support). A response outside the envelope reads as
`http_error`. A request that runs out of time throws `TimeoutException`; your own cancellation throws
`OperationCanceledException`.

## Automatic retries

`MaxRetries` (2 by default; `0` turns retries off) applies the rule shared by every Niru SDK:

- A `429` is always retried, waiting `Retry-After` when the response sends it.
- A `502`, `503` or `504`, or a connection error before any response, is retried for `GET`, `PUT`
  and `DELETE`, and for the POST calls Niru guarantees are safe to repeat: `Tasks.CreateAsync`
  (idempotency key), `Tasks.CancelAsync`, `Links.CreateAsync`, `Users.ForgetAsync`,
  `Events.SendAsync` (event id) and `Routines.PauseAsync`.
- A `500` or any other `5xx`, and a timeout, are never retried: Niru may already have applied the
  write. Neither is any other POST or `PATCH` (`Sessions.CreateAsync`, `Tasks.ResumeAsync`,
  `LearnedSkills.RollbackAsync`, `ChatSettings.PatchAsync`, ...).

Without `Retry-After` the wait is exponential from 250 ms, capped at 4 s, with jitter.

## Reference

| Resource | Methods |
| --- | --- |
| `Sessions` | `CreateAsync`, `GetAsync`, `ClientTokenAsync`, `McpTokenAsync`, `RevokeMcpTokenAsync`, `RefreshAsync`, `DeleteAsync` |
| `Links` | `CreateAsync`, `DeleteAsync` |
| `Tasks` | `CreateAsync`, `GetAsync`, `ResumeAsync`, `CancelAsync` |
| `Interactions` | `ListAsync` |
| `Conversations` | `ListAsync`, `GetAsync`, `SearchAsync`, `RenameAsync`, `DeleteAsync` |
| `Memory` | `ListAsync`, `DeleteAsync` |
| `Users` | `ForgetAsync`, `GetVoiceAsync`, `SetVoiceAsync`, `GetProfileAsync`, `SetProfileAsync`, `DeleteProfileAsync`, `GetSettingsAsync`, `SetSettingsAsync`, `McpCallsAsync` |
| `Users.ToolGrants` | `ListAsync`, `PutAsync`, `DeleteAsync` |
| `Voices` | `ListAsync` |
| `Events` | `SendAsync` |
| `EscalationPolicy` | `GetAsync`, `PutAsync` |
| `Skills` | `ListAsync`, `GetAsync`, `PutAsync`, `DeleteAsync`, `UploadFolderAsync` |
| `TenantSkills` | `ListAsync`, `PutAsync`, `DeleteAsync` |
| `LearnedSkills` | `ListAsync`, `RollbackAsync` |
| `Connectors` | `ListAsync`, `CatalogAsync`, `PutAsync`, `PutFromCatalogAsync`, `DeleteAsync` |
| `ChatSettings` | `GetAsync`, `PutAsync`, `PatchAsync` |
| `Feedback` | `ListAsync` |
| `Activity` | `ListAsync` |
| `Routines` | `ListAsync`, `PauseAsync`, `DeleteAsync` |
| `Webhooks` | `Verify` |

Each method's XML documentation names its route and its rules. `coverage.json` lists every
server-key route and the method that wraps it. `POST /v1/group-turns` is left out on purpose: the
Xiakra API calls it, not a product.

## Development

```sh
python3 scripts/generate_models.py          # regenerate src/Hiro.Agent/Models from openapi.json
python3 scripts/generate_models.py --check  # fail if the committed models are stale
dotnet build src/Hiro.Agent -c Release      # warnings are errors
dotnet run --project tests/Hiro.Agent.Tests # the whole suite; pass a name fragment to filter
```

`openapi.json` and `coverage.json` are copies of the files in `HiroLabz/niru-sdk-python`, which the
engine's `make openapi` refreshes. Copy both, regenerate the models, and add or adjust a facade
method when a server-key route changes. `UPDATE_SDK_COVERAGE=1 dotnet run --project
tests/Hiro.Agent.Tests` rewrites `coverage.json`'s facade list from the methods; review the diff.
