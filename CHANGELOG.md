# Changelog

## Unreleased

- README rewritten in the same order as the Python SDK's, with an example for every area (voice,
  events, skills, connectors, chat settings, routines). The README tests now run each example.

## 0.1.0 (2026-12-10)

First release of the C# server SDK, at parity with `hiro_agent_sdk` 0.1.0 and `@hiro/agent-server`:

- `HiroAgent` with every server-key route in `coverage.json` (58 routes, 18 resources plus
  `Users.ToolGrants`), async with cancellation.
- Request and response models generated from `openapi.json`; `Optional<T>` tells "leave out" from
  "clear".
- The shared retry rule, the error envelope as `HiroAgentException`, webhook verification
  (`Webhooks`, `WebhookSignature`), signed `Events.SendAsync` and `Skills.UploadFolderAsync`.
