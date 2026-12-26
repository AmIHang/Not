using System.Text.RegularExpressions;
using Not.Schema;

namespace Not.Designer;

/// <summary>
/// Changes to a project's files that keep everything else as written, comments included: lines are added where
/// they belong instead of the file being written anew. Each change reads the result back and fails if it is not what
/// was meant.
/// </summary>
public static partial class ProjectEdits
{
    [GeneratedRegex(@"^references:\s*(\[\s*\])?\s*(#.*)?$")]
    private static partial Regex References();

    [GeneratedRegex(@"^(\s*)-\s")]
    private static partial Regex Item();

    [GeneratedRegex(@"^dependsOn:\s*\[(?<names>[^\]]*)\](?<comment>\s*#.*)?\s*$")]
    private static partial Regex DependsOnFlow();

    /// <summary>Adds a reference by id, name and version (a package) to the project file's references.</summary>
    public static void AddReference(string projectFile, Guid id, string name, string version)
    {
        var lines = File.ReadAllLines(projectFile).ToList();
        if (NotProjectLoader.Parse(string.Join('\n', lines)).References.Any(r => r.Id == id))
            throw new ArgumentException($"The project builds on {name} already.");
        var entry = $"{{ id: {id}, name: {name}, version: {version} }}";
        var at = lines.FindIndex(l => References().IsMatch(l));
        if (at < 0)
        {
            // Before the layers, as the designer writes project files.
            var layers = lines.FindIndex(l => l.StartsWith("layers:", StringComparison.Ordinal));
            lines.InsertRange(layers < 0 ? lines.Count : layers, ["references:", $"  - {entry}"]);
        }
        else
        {
            if (References().Match(lines[at]).Groups[1].Success)
                lines[at] = "references:";
            // After the last item of the block, in its indentation.
            var last = at;
            var indent = "  ";
            for (var i = at + 1; i < lines.Count && (lines[i].Trim() == "" || lines[i].TrimStart().StartsWith('#') || char.IsWhiteSpace(lines[i][0]) || lines[i].StartsWith('-')); i++)
                if (Item().Match(lines[i]) is { Success: true } item)
                    (last, indent) = (i, item.Groups[1].Value);
            lines.Insert(last + 1, $"{indent}- {entry}");
        }
        var text = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        if (NotProjectLoader.Parse(text).References.All(r => r.Id != id))
            throw new InvalidOperationException($"The reference to {name} could not be added to '{projectFile}'.");
        File.WriteAllText(projectFile, text);
    }

    /// <summary>Lets a layer's model file depend on another layer (dependsOn), if it does not already.</summary>
    public static void AddDependsOn(string modelFile, string layer)
    {
        var lines = File.ReadAllLines(modelFile).ToList();
        if (LayerLoader.Parse(string.Join('\n', lines)).DependsOn.Contains(layer))
            return;
        var at = lines.FindIndex(l => l.StartsWith("dependsOn:", StringComparison.Ordinal));
        if (at < 0)
        {
            var after = new[] { "cidPrefix:", "namespace:", "name:" }.Select(k => lines.FindIndex(l => l.StartsWith(k, StringComparison.Ordinal))).FirstOrDefault(i => i >= 0, -1);
            lines.Insert(after + 1, $"dependsOn: [{layer}]");
        }
        else if (DependsOnFlow().Match(lines[at]) is { Success: true } flow)
        {
            var names = flow.Groups["names"].Value.Trim();
            lines[at] = $"dependsOn: [{(names == "" ? layer : $"{names}, {layer}")}]{flow.Groups["comment"].Value}";
        }
        else
        {
            var last = at;
            var indent = "  ";
            for (var i = at + 1; i < lines.Count && Item().Match(lines[i]) is { Success: true } item; i++)
                (last, indent) = (i, item.Groups[1].Value);
            lines.Insert(last + 1, $"{indent}- {layer}");
        }
        var text = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        if (!LayerLoader.Parse(text).DependsOn.Contains(layer))
            throw new InvalidOperationException($"'{modelFile}' could not be made to depend on {layer}.");
        File.WriteAllText(modelFile, text);
    }
}
