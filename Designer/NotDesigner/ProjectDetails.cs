using System.Text.RegularExpressions;
using Not.Schema;

namespace Not.Designer;

/// <summary>
/// What the overview changes of the project <see cref="Path"/> (its file or folder): null leaves a value as it is, ""
/// removes it. <see cref="Accent"/>: colours of its top layer by theme, "" for every theme (see <see cref="UiDefinition.Accent"/>), those of themes not given stay;
/// <see cref="Languages"/>: all of them, the invariant one first (see <see cref="NotProjectDefinition.Languages"/>).
/// </summary>
public sealed record ProjectChange(string Path, string? Name = null, string? Version = null, string? Description = null,
    IReadOnlyDictionary<string, string>? Accent = null, IReadOnlyList<string>? Languages = null);

/// <summary>A language a project may name: its code (e.g. de) and its English name.</summary>
public sealed record LanguageName(string Code, string Name);

/// <summary>The project's own data (name, version, description, accent colour, languages), changed in place in its files.</summary>
public static partial class ProjectDetails
{
    // A package's files are called after it, and its build file has it in a comment: no signs that break those.
    [GeneratedRegex(@"^\p{L}[\p{L}\p{Nd}]*([ ._-][\p{L}\p{Nd}]+)*$")]
    private static partial Regex ProjectName();

    public static ProjectSummary Save(ProjectChange change, IProjectStore store)
    {
        var file = NotProjectLoader.FileIn(change.Path);
        Edit(File.ReadAllText(file), change);   // what is wrong with it is said before anything is written
        if (change.Accent != null)
            UiDesign.SetAccent(file, change.Accent, store);
        // Read again: a first UI file of the layer is named in the project file.
        var old = File.ReadAllText(file);
        var text = Edit(old, change);
        if (text != old)
            store.Write(new Dictionary<string, string> { [file] = text });
        return ProjectSummary.Open(file);
    }

    internal static void RequireName(string name)
    {
        if (!ProjectName().IsMatch(name))
            throw new ArgumentException("The name starts with a letter and has letters and digits, with single spaces, dots, - or _ between them, e.g. Web Shop.");
    }

    private static string Edit(string text, ProjectChange change)
    {
        var yaml = new YamlText(text);
        if (change.Name?.Trim() is { } name)
        {
            RequireName(name);
            yaml.Set(r => r, "name", YamlText.Scalar(name), "kind", "version", "description", "languages", "references", "layers");
        }
        if (change.Version?.Trim() is { } version)
            yaml.Set(r => r, "version", version == "" ? null : NotVersion.Parse(version, "The project").ToString(), "description", "languages", "references", "layers");
        if (change.Description?.Trim() is { } description)
            yaml.Set(r => r, "description", description == "" ? null : YamlText.Prose(description), "languages", "references", "layers");
        if (change.Languages is { } languages)
        {
            if (languages.Count == 0)
                throw new ArgumentException("A project has at least one language: the invariant one.");
            yaml.Set(r => r, "languages", YamlText.Flow(languages), "references", "layers");
        }
        NotProjectLoader.Parse(yaml.Result);
        return yaml.Result;
    }
}
