using System.Text.RegularExpressions;

namespace Not.Designer;

/// <summary>
/// Where the packages of a repository's owner are: everything in one place, the host of the repository. A release
/// publishes the NuGet packages (projects, framework libraries) and the client's npm package there, and builds read them
/// from there. GitHub for now; another host (Gitea, GitLab, ...) is one more case here.
/// </summary>
public sealed partial record PackageHost(string Owner, string NuGetFeed, string NpmRegistry)
{
    /// <summary>The npm scope of the owner's packages: hosts publish npm packages only under their owner's name.</summary>
    public string NpmScope => "@" + Owner.ToLowerInvariant();

    [GeneratedRegex(@"github\.com[:/]([^/]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex GitHub();

    /// <summary>The package host of a repository (https://github.com/owner/repo, git@github.com:owner/repo), or null for an unknown one.</summary>
    public static PackageHost? Of(string? repository)
        => repository != null && GitHub().Match(repository) is { Success: true } m
            ? new PackageHost(m.Groups[1].Value, $"https://nuget.pkg.github.com/{m.Groups[1].Value}/index.json", "https://npm.pkg.github.com")
            : null;

    /// <summary>For a repository of no known host: placeholders to fill in by hand.</summary>
    public static PackageHost Unknown { get; } = new("OWNER", "https://NUGET-FEED/index.json", "https://NPM-REGISTRY");
}
