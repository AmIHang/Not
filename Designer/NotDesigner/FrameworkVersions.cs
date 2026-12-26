namespace Not.Designer;

/// <summary>A version of the framework a project can build on: a branch of its repository.</summary>
public sealed record FrameworkVersion(string Name, string Branch, bool Experimental);

/// <summary>
/// The versions of the framework in a git repository: its release branches (release/1.0 is version 1.0), newest first,
/// down to the oldest the designer supports (Designer:OldestFrameworkVersion); with experimental ones, also main and
/// every other branch.
/// </summary>
public static class FrameworkVersions
{
    public const string ReleasePrefix = "release/";

    public static IReadOnlyList<FrameworkVersion> Of(string repository, bool experimental, Version? oldest = null)
    {
        var branches = ProjectScaffolder.Git(Environment.CurrentDirectory, "ls-remote", "--heads", repository)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('\t') is [_, var reference] ? reference.Replace("refs/heads/", "", StringComparison.Ordinal) : null)
            .OfType<string>().ToList();
        var releases = branches.Where(b => IsRelease(b) && IsSupported(b, oldest))
            .Select(b => new FrameworkVersion(b[ReleasePrefix.Length..], b, Experimental: false))
            .OrderByDescending(v => Version.TryParse(v.Name, out var number) ? number : new Version())
            .ThenByDescending(v => v.Name, StringComparer.Ordinal);
        if (!experimental)
            return [.. releases];
        var others = branches.Where(b => !IsRelease(b))
            .OrderBy(b => b is "main" or "master" ? 0 : 1).ThenBy(b => b, StringComparer.Ordinal)
            .Select(b => new FrameworkVersion(b, b, Experimental: true));
        return [.. releases, .. others];
    }

    /// <summary>
    /// Whether a project may be made for this branch: a release from <paramref name="oldest"/> on (one whose version
    /// does not read as a number only without a limit), or any other branch, which is experimental.
    /// </summary>
    public static bool IsSupported(string branch, Version? oldest)
        => !IsRelease(branch) || oldest == null || (Version.TryParse(branch[ReleasePrefix.Length..], out var version) && version >= oldest);

    private static bool IsRelease(string branch) => branch.StartsWith(ReleasePrefix, StringComparison.Ordinal);
}
