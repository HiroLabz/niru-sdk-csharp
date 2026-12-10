using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary>
/// <c>agent.Users</c>: forget a user, their voice, profile, settings, recent MCP calls and
/// "always allow" tools (<see cref="ToolGrants"/>).
/// </summary>
public sealed class Users
{
    private readonly Transport _http;

    internal Users(Transport http)
    {
        _http = http;
        ToolGrants = new ToolGrants(http);
    }

    /// <summary><c>agent.Users.ToolGrants</c>: a user's "always allow" tools.</summary>
    public ToolGrants ToolGrants { get; }

    /// <summary>
    /// <c>POST /v1/users/forget</c> (spec 27.3): erase everything Niru holds about the user. Safe
    /// to retry: its deletes may run again.
    /// </summary>
    public Task<ForgetAccepted> ForgetAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ForgetAccepted>(
            new Request(HttpMethod.Post, "/v1/users/forget")
            {
                Body = new ForgetUser { TenantRef = tenantRef, UserRef = userRef },
                Idempotent = true,
            },
            cancellationToken);

    /// <summary><c>GET /v1/users/voice</c>: the saved voice, the default and <c>effective</c>, the next call's.</summary>
    public Task<VoiceChoiceOut> GetVoiceAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<VoiceChoiceOut>(Owned(HttpMethod.Get, "/v1/users/voice", tenantRef, userRef), cancellationToken);

    /// <summary>
    /// <c>PUT /v1/users/voice</c>: save the user's voice, a LiveKit voice id
    /// <c>&lt;provider&gt;/&lt;model&gt;:&lt;voice&gt;</c> whose model is in the catalog;
    /// <c>null</c> removes the saved choice. It applies from the user's next voice call.
    /// </summary>
    public Task<VoiceChoiceOut> SetVoiceAsync(
        string tenantRef, string userRef, string? voice, CancellationToken cancellationToken = default) =>
        _http.CallAsync<VoiceChoiceOut>(
            Owned(HttpMethod.Put, "/v1/users/voice", tenantRef, userRef, new VoiceChoiceIn { Voice = voice }),
            cancellationToken);

    /// <summary><c>GET /v1/users/profile</c>: the short profile the assistant keeps; <c>Content</c> is null when none.</summary>
    public Task<ProfileOut> GetProfileAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ProfileOut>(Owned(HttpMethod.Get, "/v1/users/profile", tenantRef, userRef), cancellationToken);

    /// <summary><c>PUT /v1/users/profile</c>: replace the profile with 1 to 1,400 characters, else <c>invalid_input</c>.</summary>
    public Task<ProfileOut> SetProfileAsync(
        string tenantRef, string userRef, string content, CancellationToken cancellationToken = default) =>
        _http.CallAsync<ProfileOut>(
            Owned(HttpMethod.Put, "/v1/users/profile", tenantRef, userRef, new ProfileIn { Content = content }),
            cancellationToken);

    /// <summary><c>DELETE /v1/users/profile</c>: remove the user's profile.</summary>
    public Task DeleteProfileAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(Owned(HttpMethod.Delete, "/v1/users/profile", tenantRef, userRef), cancellationToken);

    /// <summary>
    /// <c>GET /v1/users/settings</c>: the user's settings and <c>Effective</c>, the values the
    /// engine will use. A user who never saved any reads every ability on, no daily limit and
    /// every override null.
    /// </summary>
    public Task<SettingsOut> GetSettingsAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<SettingsOut>(Owned(HttpMethod.Get, "/v1/users/settings", tenantRef, userRef), cancellationToken);

    /// <summary>
    /// <c>PUT /v1/users/settings</c>: change the settings that are set on <paramref name="settings"/>;
    /// one left unset stays as it is. A nullable setting assigned <c>null</c> (for example
    /// <c>settings.WebTools = null</c>) is cleared: it follows the product again, or no limit applies.
    /// </summary>
    public Task<SettingsOut> SetSettingsAsync(
        string tenantRef, string userRef, SettingsIn settings, CancellationToken cancellationToken = default) =>
        _http.CallAsync<SettingsOut>(
            Owned(HttpMethod.Put, "/v1/users/settings", tenantRef, userRef, settings), cancellationToken);

    /// <summary><c>GET /v1/users/mcp-calls</c>: the user's last 20 MCP calls, newest first.</summary>
    public Task<McpCallsOut> McpCallsAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<McpCallsOut>(Owned(HttpMethod.Get, "/v1/users/mcp-calls", tenantRef, userRef), cancellationToken);

    internal static Request Owned(HttpMethod method, string path, string tenantRef, string userRef, object? body = null) =>
        new Request(method, path) { Body = body }.With("tenant_ref", tenantRef).With("user_ref", userRef);
}

/// <summary>
/// <c>agent.Users.ToolGrants</c>: a user's "always allow" tools. A grant lets Niru run one tool
/// without an approval card, except where a floor still asks (an irreversible tool, a policy rule,
/// content from outside); <c>Honoured</c> is false when Niru will still ask.
/// </summary>
public sealed class ToolGrants
{
    private readonly Transport _http;

    internal ToolGrants(Transport http) => _http = http;

    /// <summary><c>GET /v1/users/tool-grants</c>: one user's grants, oldest first.</summary>
    public Task<List<ToolGrantOut>> ListAsync(string tenantRef, string userRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<List<ToolGrantOut>>(
            Users.Owned(HttpMethod.Get, "/v1/users/tool-grants", tenantRef, userRef), cancellationToken);

    /// <summary><c>PUT /v1/users/tool-grants/{tool}</c>: always allow a tool; at most 100 per user.</summary>
    public Task<ToolGrantOut> PutAsync(
        string toolName, string tenantRef, string userRef, string? hostName = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<ToolGrantOut>(
            Users.Owned(
                HttpMethod.Put, $"/v1/users/tool-grants/{Request.Segment(toolName)}", tenantRef, userRef,
                new ToolGrantIn { HostName = hostName }),
            cancellationToken);

    /// <summary><c>DELETE /v1/users/tool-grants/{tool}</c>: stop always allowing a tool; <c>not_found</c> if none.</summary>
    public Task DeleteAsync(
        string toolName, string tenantRef, string userRef, string? hostName = null,
        CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            Users.Owned(HttpMethod.Delete, $"/v1/users/tool-grants/{Request.Segment(toolName)}", tenantRef, userRef)
                .With("host_name", hostName),
            cancellationToken);
}

/// <summary><c>agent.Voices</c>: the voice catalog.</summary>
public sealed class Voices
{
    private readonly Transport _http;

    internal Voices(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/voices</c>: the text-to-speech models a user may choose, the suggested voices,
    /// and the product's default voice (null without a voice profile).
    /// </summary>
    public Task<VoiceCatalogOut> ListAsync(CancellationToken cancellationToken = default) =>
        _http.CallAsync<VoiceCatalogOut>(new Request(HttpMethod.Get, "/v1/voices"), cancellationToken);
}
