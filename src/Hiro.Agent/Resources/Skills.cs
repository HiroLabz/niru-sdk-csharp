using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Hiro.Agent.Models;

namespace Hiro.Agent.Resources;

/// <summary><c>agent.Skills</c>: the integration's own Agent Skills (spec 27.12).</summary>
public sealed class Skills
{
    private readonly Transport _http;

    internal Skills(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/skills</c>: the integration's own skills (enabled or not), plus any global skill it
    /// has not stored, never their bodies.
    /// </summary>
    public Task<List<SkillOut>> ListAsync(CancellationToken cancellationToken = default) =>
        _http.CallAsync<List<SkillOut>>(new Request(HttpMethod.Get, "/v1/skills"), cancellationToken);

    /// <summary>
    /// <c>GET /v1/skills/{name}</c>: the integration's stored skill, else the global one of that
    /// name, with its full <c>SKILL.md</c> and its file paths (not the files' text).
    /// </summary>
    public Task<SkillDetailOut> GetAsync(string name, CancellationToken cancellationToken = default) =>
        _http.CallAsync<SkillDetailOut>(new Request(HttpMethod.Get, $"/v1/skills/{Request.Segment(name)}"), cancellationToken);

    /// <summary>
    /// <c>PUT /v1/skills/{name}</c>: validate and store the whole skill, replacing one of that
    /// name. A <c>scripts/</c> file path is refused (<c>invalid_input</c> on <c>files</c>).
    /// </summary>
    public Task<SkillDetailOut> PutAsync(string name, SkillPut input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<SkillDetailOut>(
            new Request(HttpMethod.Put, $"/v1/skills/{Request.Segment(name)}") { Body = input }, cancellationToken);

    /// <summary><c>DELETE /v1/skills/{name}</c>: remove the integration's stored skill; a global skill is never removed.</summary>
    public Task DeleteAsync(string name, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(new Request(HttpMethod.Delete, $"/v1/skills/{Request.Segment(name)}"), cancellationToken);

    /// <summary>
    /// Read a local skill folder (<c>SKILL.md</c> plus the text files under <c>references/</c> and
    /// <c>assets/</c>) and <see cref="PutAsync"/> it under its frontmatter <c>name</c>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The folder has no <c>SKILL.md</c>, its frontmatter has no <c>name</c>, or it holds a
    /// <c>scripts/</c> folder (Niru has no sandbox to run a skill's scripts yet). Thrown before any
    /// network call.
    /// </exception>
    public async Task<SkillDetailOut> UploadFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        var skill = await SkillFolder.ReadAsync(folder, cancellationToken).ConfigureAwait(false);
        return await PutAsync(skill.Name, new SkillPut { SkillMd = skill.SkillMd, Files = skill.Files }, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>
/// <c>agent.TenantSkills</c>: workspace skills your product gives to every person of one tenant.
/// People see them read only in their own skill list.
/// </summary>
public sealed class TenantSkills
{
    private readonly Transport _http;

    internal TenantSkills(Transport http) => _http = http;

    /// <summary><c>GET /v1/tenant-skills</c>: the tenant's host skills, by name, never their bodies.</summary>
    public Task<TenantSkillList> ListAsync(string tenantRef, CancellationToken cancellationToken = default) =>
        _http.CallAsync<TenantSkillList>(
            new Request(HttpMethod.Get, "/v1/tenant-skills").With("tenant_ref", tenantRef), cancellationToken);

    /// <summary>
    /// <c>PUT /v1/tenant-skills/{name}</c>: create or replace one host skill of the tenant. The
    /// <c>SKILL.md</c> frontmatter name must equal <paramref name="name"/> and its description must
    /// equal <c>Description</c>. Refused with <c>invalid_input</c> or <c>skill_name_taken</c>.
    /// </summary>
    public Task<TenantSkillOut> PutAsync(
        string name, string tenantRef, TenantSkillPut input, CancellationToken cancellationToken = default) =>
        _http.CallAsync<TenantSkillOut>(
            new Request(HttpMethod.Put, $"/v1/tenant-skills/{Request.Segment(name)}") { Body = input }
                .With("tenant_ref", tenantRef),
            cancellationToken);

    /// <summary><c>DELETE /v1/tenant-skills/{name}</c>: remove one host skill of the tenant.</summary>
    public Task DeleteAsync(string name, string tenantRef, CancellationToken cancellationToken = default) =>
        _http.CallNoContentAsync(
            new Request(HttpMethod.Delete, $"/v1/tenant-skills/{Request.Segment(name)}").With("tenant_ref", tenantRef),
            cancellationToken);
}

/// <summary>
/// <c>agent.LearnedSkills</c>: the skills the assistant saved itself, for one person, a tenant or
/// the whole integration. People see and archive their own through the browser client.
/// </summary>
public sealed class LearnedSkills
{
    private readonly Transport _http;

    internal LearnedSkills(Transport http) => _http = http;

    /// <summary>
    /// <c>GET /v1/learned-skills</c>: the integration's learned skills, oldest first. Every filter
    /// is optional; <paramref name="scope"/> is <c>user</c>, <c>tenant</c> or <c>integration</c>.
    /// </summary>
    public Task<List<LearnedSkillAdminOut>> ListAsync(
        string? tenantRef = null, string? userRef = null, string? scope = null, int? limit = null,
        CancellationToken cancellationToken = default) =>
        _http.CallAsync<List<LearnedSkillAdminOut>>(
            new Request(HttpMethod.Get, "/v1/learned-skills")
                .With("tenant_ref", tenantRef).With("user_ref", userRef).With("scope", scope).With("limit", limit),
            cancellationToken);

    /// <summary>
    /// <c>POST /v1/learned-skills/{id}/rollback</c>: restore <paramref name="version"/> as a new
    /// version, keeping the one replaced. Never retried automatically: sending it twice stores two
    /// versions.
    /// </summary>
    public Task<LearnedSkillAdminOut> RollbackAsync(string skillId, long version, CancellationToken cancellationToken = default) =>
        _http.CallAsync<LearnedSkillAdminOut>(
            new Request(HttpMethod.Post, $"/v1/learned-skills/{Request.Segment(skillId)}/rollback")
            {
                Body = new RollbackIn { Version = version },
            },
            cancellationToken);
}
