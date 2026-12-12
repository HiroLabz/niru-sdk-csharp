# Hiro.Agent.Sdk

The C# server SDK for Niru, a hosted chat, task and voice agent that a host product embeds. It
runs on your backend: it calls Niru's server API with your integration key (`hak_...`) and verifies
Niru's signed webhooks. Keep the key on your server; never ship it to a browser or an app.

It does the same as the Python SDK (`hiro_agent_sdk`) and the Node SDK (`@hiro/agent-server`): the
same calls, the same retry rule and the same signatures.

## Install

The package is `Hiro.Agent.Sdk`, with the namespace `Hiro.Agent`. It needs .NET 8 or newer and has
no other dependencies. It is not on nuget.org yet; use it from its repository.

Reference the project from a clone:

```xml
<ProjectReference Include="../niru-sdk-csharp/src/Hiro.Agent/Hiro.Agent.csproj" />
```

Or build the package and add it from a local folder:

```sh
dotnet pack src/Hiro.Agent -c Release -o ./artifacts
dotnet add package Hiro.Agent.Sdk --source ./artifacts
```

Each CI run also uploads the built `.nupkg` as the `Hiro.Agent.Sdk` artifact.

## Quick start

Create a session for a signed-in user and hand the browser its client token. `userToken` is the
user's delegated token: the credential that lets Niru call your product's own MCP server on that
user's behalf. You mint it in your own system. `lastSignIn` is when the user last signed in to your
app.

```csharp
using Hiro.Agent;
using Hiro.Agent.Models;

using var agent = new HiroAgent(
    Environment.GetEnvironmentVariable("HIRO_AGENT_API_KEY")!,
    options: new HiroAgentOptions
    {
        WebhookSecret = Environment.GetEnvironmentVariable("HIRO_AGENT_WEBHOOK_SECRET"),
    });

async Task<string> StartChat(string userToken, DateTimeOffset lastSignIn)
{
    var session = await agent.Sessions.CreateAsync(new SessionCreate
    {
        TenantRef = "acme",
        UserRef = "alice",
        DelegatedToken = userToken,
        DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
        TimeZone = "Europe/Paris",
        AuthTime = lastSignIn,
    });
    // Give session.ClientToken to the browser (see @hiro/agent-client), never the API key.
    return session.ClientToken;
}
```

The client calls `https://niru.xiakra.com` by default. Set `HIRO_AGENT_BASE_URL` to use another
Niru (for example `https://staging-niru.xiakra.com`), or pass `baseUrl` as the second argument,
which wins over both. Plain `http://` is refused except for `localhost`, `127.0.0.1` and `::1`,
unless `AllowInsecure = true`.

Create one `HiroAgent` per process and share it: it is thread-safe. Dispose it at shutdown. With
`IHttpClientFactory`, pass its client as `HiroAgentOptions.HttpClient`. Every method is `async` and
takes an optional `CancellationToken`.

A webhook route verifies the raw body before it does anything else with it:

```csharp
var delivery = agent.Webhooks.Verify(name => request.Headers[name].ToString(), rawBody);
// throws WebhookVerificationException
if (await AlreadySeen(delivery.Id)) return;   // de-duplicate by event id
await Handle(delivery.Type, delivery.Data);
```

The full ASP.NET Core route is in [Webhooks](#webhooks).

## Resources and errors

| Resource | Methods |
| --- | --- |
| `Sessions` | `CreateAsync`, `GetAsync`, `RefreshAsync`, `ClientTokenAsync`, `McpTokenAsync`, `RevokeMcpTokenAsync`, `DeleteAsync` |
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

Each method's XML documentation names its route and its rules, so your editor shows them.

A failed request throws `HiroAgentException` with Niru's error fields:

| Property | What it holds |
| --- | --- |
| `StatusCode` | The HTTP status, such as `404`. |
| `Code` | The error code, such as `auth_invalid`, `not_found`, `invalid_input`, `re_auth_required` or `budget_exceeded`. A response without Niru's error body reads as `http_error`. |
| `ErrorMessage` | A sentence you can log. |
| `Retryable`, `UserAction` | Whether trying again can help, and what the user should do. |
| `Extra` | More detail, for example `field` for `invalid_input` or `reset_at` for a limit. |
| `CorrelationId` | The request's id. Quote it to support. |

```csharp
try
{
    await agent.Sessions.GetAsync(sessionId);
}
catch (HiroAgentException e) when (e.Code == "not_found")
{
    // the session ended or never existed
}
```

A request that runs out of time (`HiroAgentOptions.Timeout`, 30 seconds by default) throws
`TimeoutException`. Your own cancellation throws `OperationCanceledException`. The key, the webhook
secret and delegated tokens never appear in `ToString()`, exception messages or logs.

## Tasks and approvals

```csharp
var accepted = await agent.Tasks.CreateAsync(new TaskCreate
{
    TenantRef = "acme",
    UserRef = "alice",
    DelegatedToken = userToken,
    DelegatedTokenExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
    Input = new() { ["text"] = "Summarise this week's unpaid invoices." },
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
        AuthTime = lastSignIn,
    });
}
```

- Without `Workflow`, a task runs the agent on `Input`. Set `Workflow` to run one of your
  integration's named workflows instead.
- `Tasks.CreateAsync` fills in a random `IdempotencyKey` when you leave it out. Set your own, such
  as an order id, and a repeated call returns the existing task instead of starting another.
- `Interactions.ListAsync("acme", "alice")` lists everything waiting for that user's decision.
- `TimeZone` is the user's IANA time zone (`Europe/Paris`) on sessions and tasks. Without it, Niru
  uses the zone of the person linked to the account, else UTC.
- A task refused for `budget_exceeded` or `rate_limited` gets the status `paused`. It continues
  by itself at `error.reset_at`. `Tasks.CancelAsync` also ends a paused task.

`AuthTime` is the user's last sign-in to your app. Send it on `Sessions.CreateAsync`,
`Sessions.RefreshAsync` and any `Tasks.ResumeAsync` that approves. Approving an irreversible action
needs a sign-in within the last 5 minutes; without one the call fails with `re_auth_required`. Niru
keeps a stored delegated token at most 24 hours, whatever `DelegatedTokenExpiresAt` says;
`Sessions.GetAsync` and `Tasks.GetAsync` report the expiry actually kept.

## Leaving a field out or clearing it

Some request fields can be set to `null` to clear them. Those fields are `Optional<T>`. If you
don't assign one, it is not sent and the stored value stays. If you assign it, even to `null`, it
is sent:

```csharp
await agent.Users.SetSettingsAsync("acme", "alice", new SettingsIn
{
    ShowReasoning = true,   // changed
    WebTools = null,        // cleared: follows the product's setting again
});                         // every other setting stays as it is

await agent.ChatSettings.PatchAsync(new ChatSettingsPatch { ReasoningEffort = null });  // the model's default
```

Fields Niru requires are C# `required` members, so leaving one out is a compile error.

## Automatic retries

`HiroAgentOptions.MaxRetries` is `2` by default; `0` turns retries off. The rule is the same in
every Niru SDK:

- A `429` is always retried, because Niru did not process the request. The SDK waits for
  `Retry-After` when the response sends it.
- A `502`, `503` or `504`, or a connection error before any response, is retried for `GET`, `PUT`
  and `DELETE`. It is also retried for the `POST` calls that Niru makes safe to repeat:
  `Tasks.CreateAsync` (idempotency key), `Tasks.CancelAsync`, `Links.CreateAsync`,
  `Users.ForgetAsync`, `Events.SendAsync` (event id) and `Routines.PauseAsync`.
- A `500`, any other `5xx` and a timeout are never retried: Niru may already have made the change.
  Other `POST` calls and `PATCH` are not retried either (`Sessions.CreateAsync`,
  `Tasks.ResumeAsync`, `ChatSettings.PatchAsync`, ...).

Without `Retry-After`, the wait starts at 250 ms and doubles each time, up to 4 seconds, with some
randomness so that many clients don't retry at the same moment.

## Voice choice

```csharp
var catalog = await agent.Voices.ListAsync();
var choice = await agent.Users.SetVoiceAsync("acme", "alice", catalog.Voices[0].Id);
Console.WriteLine(choice.Effective);   // the voice of alice's next voice call
await agent.Users.SetVoiceAsync("acme", "alice", null);   // back to the product default
```

`Voices.ListAsync()` returns the catalog: `Models` (the text-to-speech models a user may choose,
with their price), suggested `Voices`, the date the catalog was `Checked`, and the product's
`Default` voice. A voice id looks like `xai/tts-1:eve` (`<provider>/<model>:<voice>`); its model
must be in the catalog. `Users.GetVoiceAsync` and `Users.SetVoiceAsync` answer `Voice` (the saved
choice), `Default` and `Effective` (the voice the next call uses). A change applies from the next
call. `Users.ForgetAsync` also removes the saved voice.

## Events and escalation

```csharp
await agent.EscalationPolicy.PutAsync(new EscalationPolicyPut
{
    Rules = [new EscalationRule { EventType = "payment.*", MinSeverity = "warning" }],
    CriticalSteps =
    [
        new EscalationStep { Channel = "call", WaitS = 0 },
        new EscalationStep { Channel = "email", WaitS = 0 },
    ],
});

await agent.Events.SendAsync(new HostEventIn
{
    EventId = "evt_42",
    Type = "payment.failed",
    OccurredAt = DateTimeOffset.UtcNow,
    TenantRef = "acme",
    UserRef = "alice",
    Severity = "critical",
    Subject = new EventSubject { Kind = "invoice", Id = "inv_9", Name = "Invoice #9" },
    Summary = "Payment failed.",
});
```

The escalation policy decides which of your events reach a person, and how:

- `Rules` name the event types that escalate: an exact type, `*`, or a prefix ending in `*`, each
  with a `MinSeverity`.
- `NotifySteps` and `CriticalSteps` are the channels to try in order for a normal and a critical
  event: `in_app`, `call` or `email`, each with a wait in seconds (`WaitS`) before the next step.
- `EscalationPolicy.GetAsync()` returns the built-in defaults when no policy was ever set.
- `EscalationPolicy.PutAsync` replaces the whole policy. A field you leave out takes Niru's
  default, not its previous value.

`Events.SendAsync` reports one event from your product, such as a failed payment, so Niru can
check it against the policy and notify the user. `Severity` is `info`, `warning` or `critical`.
`EventId` de-duplicates a repeated post; the SDK fills in a random one when you leave it out.

Events are signed with your webhook secret. Set it once as `HiroAgentOptions.WebhookSecret`, or
pass it per call as `SendAsync(input, webhookSecret: ...)`. With neither, `SendAsync` throws
`InvalidOperationException` before sending anything. The answer's `Status` is `accepted`,
`duplicate` (an `EventId` already seen) or `ignored` (the user has no active link in your
integration).

## Skills

```csharp
await agent.Skills.UploadFolderAsync("./skills/research-helper");   // SKILL.md, references/, assets/

foreach (var skill in await agent.Skills.ListAsync())
{
    Console.WriteLine($"{skill.Name} {skill.Source} {skill.Enabled}");   // global skills show too
}

await agent.Skills.PutAsync("research-helper", new SkillPut
{
    SkillMd = skillMd,
    Files = new() { ["references/style.md"] = "Write plainly, one action per message." },
    Enabled = true,
});
await agent.Skills.DeleteAsync("research-helper");
```

A skill is a named set of instructions in the [Agent Skills](https://agentskills.io/specification)
format: a `SKILL.md` with YAML frontmatter, plus optional text files under `references/` and
`assets/`.

- `Skills.ListAsync()` lists your integration's own skills, enabled or not, plus any global skill
  whose name you have not used. It does not return their content.
- `Skills.GetAsync(name)` returns the full skill and its file list.
- `Skills.PutAsync` stores a whole skill and replaces any skill of the same name.
- `Skills.DeleteAsync` removes only your own skill, never a global one.
- `Skills.UploadFolderAsync(path)` reads a local skill folder and stores it under the name in its
  frontmatter.

Files under `scripts/` are refused, because Niru cannot run them yet. `UploadFolderAsync` refuses a
`scripts/` folder or a missing `SKILL.md` before it sends anything.

`TenantSkills` gives a skill to every person of one tenant: `ListAsync(tenantRef)`,
`PutAsync(name, tenantRef, input)` and `DeleteAsync(name, tenantRef)`. People see these skills but
cannot change them. `LearnedSkills` lists the skills the agent learned by itself, and
`RollbackAsync` restores an earlier version.

## Connectors

```csharp
await agent.Connectors.PutAsync("linear", new ConnectorSpec
{
    Name = "Linear",
    McpUrl = "https://mcp.linear.app/mcp",
    Scopes = ["issues:read"],
});
foreach (var connector in await agent.Connectors.ListAsync())
{
    Console.WriteLine($"{connector.Slug} {connector.ClientSecretSet}");
}
await agent.Connectors.DeleteAsync("linear");
```

A connector is a third-party MCP server (Linear, GitHub, Google, ...) that each of your users
connects with their own login, so the agent can use its tools for them. Here you register the
connector itself; each person connects in the browser through `@hiro/agent-client`.

- `McpUrl` must use `https`, except `http://localhost` and `http://127.0.0.1` during development.
- `ClientSecret` is write-only: it is stored encrypted and never returned. `ClientSecretSet` only
  says whether one is stored. Leave it out on a later `PutAsync` to keep the stored secret.
- `ClientId` and `ClientSecret` are needed only when the connector's login server cannot register
  clients by itself.
- `Connectors.CatalogAsync()` lists ready-made connectors, and `PutFromCatalogAsync` adds one.
- `Connectors.DeleteAsync(slug)` removes the connector and every person's connection to it.

## Chat settings and feedback

```csharp
var settings = await agent.ChatSettings.GetAsync();
await agent.ChatSettings.PutAsync(new ChatSettingsPut
{
    StarterSuggestions = ["Plan a trip", "Draft an email"],
    FollowupsEnabled = true,
    ReasoningEffort = "medium",
    ShowReasoning = true,
});

var page = await agent.Feedback.ListAsync("acme", rating: "down", limit: 20);
foreach (var item in page.Items)
{
    Console.WriteLine($"{item.ConversationId} {item.TurnId} {item.Rating} {item.Comment}");
}
```

Chat settings apply to your whole integration's chat window:

- `StarterSuggestions` are 0 to 6 different strings, each up to 120 characters.
- `FollowupsEnabled` turns the suggested follow-up questions on or off.
- `ReasoningEffort` (`off`, `low`, `medium` or `high`) sets how hard the chat model thinks.
  `ShowReasoning = true` shows that reasoning in the chat window. The reasoning is never stored,
  spoken or emailed.
- `ChatSettings.GetAsync()` returns the defaults when nothing was ever set.
- `PutAsync` replaces every setting: a field you leave out goes back to its default.
  `PatchAsync` changes only the fields you assign.

`Feedback.ListAsync(tenantRef, ...)` lists one tenant's thumbs up and down on the assistant's
answers, newest first. Narrow it with `conversationId`, `rating` (`up` or `down`) and `since`, and
page with `limit` (1 to 200, 50 by default) and `offset`.

## Routines and activity

```csharp
var activity = await agent.Activity.ListAsync("acme", unattended: true, limit: 20);
foreach (var row in activity.Items)
{
    Console.WriteLine($"{row.At} {row.Title} {row.Outcome} {row.InitiatorKind}");
}

var routines = await agent.Routines.ListAsync("acme", "alice");
foreach (var routine in routines.Items)
{
    Console.WriteLine($"{routine.Name} {routine.ScheduleText} {routine.Enabled}");
}
await agent.Routines.PauseAsync(routines.Items[0].Id.ToString(), "acme", "alice");
```

A routine is something the assistant does for a person on a schedule, such as "every weekday at 9,
tell me what is waiting". People create routines by talking to the assistant, so this SDK cannot
create or edit one. Your backend can list a user's routines, pause one (`PauseAsync`) or delete
one (`DeleteAsync`), for example on your own settings page.

The activity list records what the assistant did: each tool call that ran, was refused or was
rejected, and what started it. Use it to show a person what happened while they were away. Filter
with `userRef`, `conversationId`, `taskId`, `initiator` or `unattended: true` (everything a person
did not start), and page with `since`, `limit` and `offset`. Tool arguments and results are never
stored, so they are never returned.

## Webhooks

An ASP.NET Core minimal API route:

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

Pass the body's raw bytes, exactly as received. If you parse and re-encode the JSON first, the
bytes change and the signature no longer matches.

`Verify` checks the `Hiro-Agent-Signature` header against the body and the `Hiro-Agent-Timestamp`
header, and refuses a timestamp more than five minutes old. During a secret rotation it accepts a
signature made with either secret. It also takes the headers as name/value pairs, and
`WebhookSignature.Verify(secret, ...)` works without a client.

`WebhookSignature.EventTypes` lists the event types: `task.waiting_input`, `task.waiting_auth`,
`task.paused`, `task.completed`, `task.failed`, `task.cancelled`, `interaction.expired`,
`integration.degraded`, `message.feedback` and `usage.recorded`. A newer type that is not in the
list still verifies. A delivery can arrive more than once, so act once per event id.

## Types

The request and response classes in `Hiro.Agent.Models` are generated from Niru's OpenAPI document,
`openapi.json` at the root of this repository. Response classes keep any field this SDK does not
know yet in `AdditionalProperties`, so a newer Niru does not break your code. Values with a fixed
set of choices, such as a task's `Status`, are plain strings. To regenerate the classes, see
[Development](#development).

## Related packages

- **Python SDK**, `hiro-agent-sdk` in the `HiroLabz/niru-sdk-python` repository: the same server
  SDK for Python.
- **TypeScript packages**, in the `HiroLabz/niru-sdk-typescript` repository: `@hiro/agent-server`
  (the same server SDK for Node), `@hiro/agent-client` (the browser client) and `@hiro/agent-ui`
  (React components).
- **Niru SDK Kit**, in the `HiroLabz/niru-kit` repository: an integration skill for coding agents
  and a checker for common integration mistakes.
- **Runnable examples**, in the `HiroLabz/niru-docs` repository.

## Development

This section is for people who work on this SDK.

```sh
python3 scripts/generate_models.py          # regenerate src/Hiro.Agent/Models from openapi.json
python3 scripts/generate_models.py --check  # fail if the committed models are out of date
dotnet build src/Hiro.Agent -c Release      # warnings are errors
dotnet run --project tests/Hiro.Agent.Tests # every test; add a name fragment to run some
```

The tests need no network and no NuGet packages. They check every call's route and body against
`openapi.json`, the retry rule, the signatures (against values from the Node SDK) and the examples
in this README.

`openapi.json` and `coverage.json` are copies of the files in `HiroLabz/niru-sdk-python`, which
the engine's `make openapi` refreshes. When a server-key route changes:

1. Copy both files from the Python SDK.
2. Run `python3 scripts/generate_models.py`.
3. Add or change the method, and call it in `CoverageTests.Drive`.
4. Run the tests. `UPDATE_SDK_COVERAGE=1 dotnet run --project tests/Hiro.Agent.Tests` rewrites the
   method list in `coverage.json`; review the diff.

`coverage.json` lists every server-key route and the method for it. `POST /v1/group-turns` is left
out on purpose: Xiakra calls it, not a product.

CI (`.github/workflows/build.yml`) runs the same steps on every push.

## License

Proprietary. This repository has no separate license file.
