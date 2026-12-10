using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hiro.Agent;

/// <summary>
/// Reads a local Agent Skills folder (spec 27.12) for <c>Skills.UploadFolderAsync</c>:
/// <c>SKILL.md</c> plus the text files under <c>references/</c> and <c>assets/</c>.
/// </summary>
/// <remarks>
/// Refuses a <c>scripts/</c> folder with the message the server gives, and a missing
/// <c>SKILL.md</c> or frontmatter <c>name</c>, before any network call. Only the <c>name:</c> line
/// of the frontmatter is read; the server validates the rest on the <c>PUT</c> itself.
/// </remarks>
public static partial class SkillFolder
{
    /// <summary>The server's refusal of a skill that ships scripts.</summary>
    public const string ScriptsRefusal = "scripts need a sandbox (not yet available)";

    private static readonly string[] Subfolders = { "references", "assets" };

    [GeneratedRegex(@"^name:[ \t]*(.+?)[ \t]*\r?$", RegexOptions.Multiline)]
    private static partial Regex NameLine();

    /// <summary>A skill read from disk: its frontmatter name, <c>SKILL.md</c> and other files by relative path.</summary>
    public sealed record Contents(string Name, string SkillMd, Dictionary<string, string> Files);

    /// <summary>Read <paramref name="folder"/>; throws <see cref="ArgumentException"/> when it is not an uploadable skill.</summary>
    public static async Task<Contents> ReadAsync(string folder, CancellationToken cancellationToken = default)
    {
        var skillMdPath = Path.Combine(folder, "SKILL.md");
        if (!File.Exists(skillMdPath))
        {
            throw new ArgumentException($"{folder} has no SKILL.md", nameof(folder));
        }

        var scripts = Path.Combine(folder, "scripts");
        if (Directory.Exists(scripts) || File.Exists(scripts))
        {
            throw new ArgumentException(ScriptsRefusal, nameof(folder));
        }

        var skillMd = await File.ReadAllTextAsync(skillMdPath, cancellationToken).ConfigureAwait(false);
        var match = NameLine().Match(skillMd);
        if (!match.Success)
        {
            throw new ArgumentException($"{skillMdPath} has no 'name' in its frontmatter", nameof(folder));
        }

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sub in Subfolders)
        {
            var root = Path.Combine(folder, sub);
            if (!Directory.Exists(root))
            {
                continue;
            }

            var paths = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(path => (path, relative: Path.GetRelativePath(folder, path).Replace('\\', '/')))
                .OrderBy(item => item.relative, StringComparer.Ordinal);
            foreach (var (path, relative) in paths)
            {
                files[relative] = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            }
        }

        return new Contents(match.Groups[1].Value, skillMd, files);
    }
}
