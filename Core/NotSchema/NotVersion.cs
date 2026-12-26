using System.Globalization;

namespace Not.Schema;

/// <summary>
/// A version of a project: major.feature.fix. A new major version may not work with the one before it, a new feature
/// version may bring breaking changes, a fix never does: so 1.2.5 may stand in for 1.2.3, but 1.3.0 may not.
/// </summary>
public readonly record struct NotVersion(int Major, int Feature, int Fix) : IComparable<NotVersion>
{
    /// <summary>"1.2.3", or "1.2" for 1.2.0.</summary>
    public static bool TryParse(string? text, out NotVersion version)
    {
        version = default;
        var parts = text?.Trim().Split('.') ?? [];
        if (parts.Length is < 2 or > 3)
            return false;
        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        version = new NotVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public static NotVersion Parse(string text, string what)
        => TryParse(text, out var version) ? version : throw new ModelDefinitionException($"{what}: '{text}' is no version (major.feature.fix, e.g. 1.2.3).");

    /// <summary>Whether this version may stand in for <paramref name="required"/>: the same major and feature version, at least its fix.</summary>
    public bool Satisfies(NotVersion required) => Major == required.Major && Feature == required.Feature && Fix >= required.Fix;

    /// <summary>Whether two versions are of the same major and feature version, so one may stand in for the other.</summary>
    public bool SameFeature(NotVersion other) => Major == other.Major && Feature == other.Feature;

    public int CompareTo(NotVersion other)
        => Major != other.Major ? Major.CompareTo(other.Major) : Feature != other.Feature ? Feature.CompareTo(other.Feature) : Fix.CompareTo(other.Fix);

    public override string ToString() => $"{Major}.{Feature}.{Fix}";
}
