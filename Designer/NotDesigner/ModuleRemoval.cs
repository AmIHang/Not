using Not.Schema;
using YamlDotNet.RepresentationModel;

namespace Not.Designer;

/// <summary>
/// Takes a project the opened one builds on out of its files: the counterpart of <see cref="ModuleCatalog.AddAsync"/>.
/// Nothing stays changed when the model does not hold without it, e.g. since a class derives from one of its classes.
/// </summary>
public static class ModuleRemoval
{
    /// <summary>The framework (not.notproject): every project builds on it, so it is not removed.</summary>
    public static readonly Guid Framework = Guid.Parse("9f5b1f3d-4da9-4861-a6e8-c9c9e23e85b2");

    /// <summary>Whether the project's own file refers to it, so it can be removed there; the others go with the project that brings them.</summary>
    public static bool IsRemovable(NotProjectDefinition project, ResolvedReference used)
        => project.References.Contains(used.Reference) && used.Definition.Id != Framework;

    /// <summary>
    /// Removes the reference to the project of this identity (id, else name), the dependencies of the own layers on
    /// layers that go with it, and the places of their classes on the own sheets. Gives what it did.
    /// </summary>
    public static IReadOnlyList<string> Remove(string projectFile, string identity, IProjectStore store)
    {
        var restored = ModuleCatalog.Restored(projectFile);
        var project = NotProjectLoader.Resolve(projectFile, restored);
        var used = project.References.FirstOrDefault(r => string.Equals(r.Definition.Identity, identity, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"The project does not build on '{identity}'.");
        var name = used.Definition.Name;
        if (used.Definition.Id == Framework)
            throw new ArgumentException($"{name} is the framework and cannot be removed.");
        if (!IsRemovable(project.Definition, used))
            throw new ArgumentException($"{name} comes with {used.By}: remove that instead.");

        var root = Path.GetDirectoryName(project.Path)!;
        string Relative(string file) => Path.GetRelativePath(root, file).Replace('\\', '/');
        var kept = Kept(project, used);
        var gone = project.Layers.Where(l => !l.Own && !kept.Contains(l.Project)).ToList();
        var goneNames = gone.Select(l => l.Name).ToHashSet();

        var log = new List<string>();
        var files = new Dictionary<string, string>();
        var file = new YamlText(File.ReadAllText(project.Path));
        file.RemoveAt(r => r, "references", project.Definition.References.IndexOf(used.Reference));
        files[project.Path] = file.Result;
        log.Add($"{Relative(project.Path)}: {name} removed");
        foreach (var model in project.Layers.Where(l => l.Own).SelectMany(l => l.Files.Model))
        {
            var yaml = new YamlText(File.ReadAllText(model));
            var dropped = new List<string>();
            for (var i = Dependencies(yaml).Count - 1; i >= 0; i--)
                if (goneNames.Contains(Dependencies(yaml)[i]))
                {
                    dropped.Insert(0, Dependencies(yaml)[i]);
                    yaml.RemoveAt(r => r, "dependsOn", i);
                }
            if (dropped.Count == 0)
                continue;
            // Layers that stay but were reached through those that go, e.g. the framework's: a dependency of its own now.
            foreach (var layer in Below(project, dropped, goneNames).Where(l => !Reaches(project, Dependencies(yaml), l)).ToList())
                if (!Reaches(project, Dependencies(yaml), layer))
                    yaml.Insert(r => r, "dependsOn", Dependencies(yaml).Count, YamlText.Scalar(layer));
            files[model] = yaml.Result;
            log.Add($"{Relative(model)}: no longer depends on {string.Join(", ", dropped)}");
        }

        // Checked before anything is written: other pages, a running app and the build see the files change.
        var before = files.Keys.ToDictionary(f => f, File.ReadAllText);
        try
        {
            Check(project, goneNames, files);
            store.Write(files);
            NotProjectLoader.Resolve(projectFile, restored).Merge();
            foreach (var layer in TakeOffSheets(projectFile, project.Merge(), goneNames, store))
                log.Add($"{layer}: its classes removed from the sheets");
        }
        catch (Exception e) when (Problems.IsUsers(e))
        {
            if (before.Any(f => File.ReadAllText(f.Key) != f.Value))
                store.Write(before);
            throw new InvalidOperationException($"{name} is still in use: {e.Message}", e);
        }
        if (!string.IsNullOrEmpty(used.Reference.Git))
            log.Add($"Git submodule {used.Reference.Path} is kept (remove it with git rm).");
        return log;
    }

    /// <summary>Merges the model as it is without the layers that go, the own layers' model files as they would be written.</summary>
    private static void Check(ResolvedProject project, HashSet<string> gone, Dictionary<string, string> files)
    {
        var layers = project.Layers.Where(l => !gone.Contains(l.Name)).ToList();
        List<ResolvedLayer> changed = [.. layers.Select(l => l with { Definitions = [.. l.Files.Model.Select(f => files.TryGetValue(f, out var text) ? LayerLoader.Parse(text) : LayerLoader.Load(f))] })];
        // Only what the top layer still depends on is part of the model.
        var needed = new HashSet<string>();
        void Need(string name)
        {
            if (needed.Add(name))
                foreach (var dependency in changed.Where(l => l.Name == name).SelectMany(l => l.Definitions).SelectMany(d => d.DependsOn))
                    Need(dependency);
        }
        Need(project.Top);
        new ResolvedProject(project.Path, project.Definition, project.Top, [.. changed.Where(l => needed.Contains(l.Name))], project.Projects, project.References).Merge();
    }

    private static List<string> Dependencies(YamlText yaml)
        => [.. YamlText.Items(yaml.Root, "dependsOn").OfType<YamlScalarNode>().Select(n => n.Value!)];

    /// <summary>The project files still built on without the reference: through the project's other ones.</summary>
    private static HashSet<string> Kept(ResolvedProject project, ResolvedReference without)
    {
        ResolvedReference? Of(NotProjectReference reference) => project.References.FirstOrDefault(r => ReferenceEquals(r.Reference, reference)
            || (reference.Id != null ? r.Definition.Id == reference.Id : r.Definition.Name == reference.Name));
        var kept = new HashSet<string>();
        var queue = new Queue<NotProjectReference>(project.Definition.References.Where(r => r != without.Reference));
        while (queue.TryDequeue(out var reference))
            if (Of(reference) is { } used && kept.Add(used.Path))
                used.Definition.References.ForEach(queue.Enqueue);
        return kept;
    }

    private static IEnumerable<string> DependsOn(ResolvedProject project, string layer)
        => project.Layers.FirstOrDefault(l => l.Name == layer)?.Definitions.SelectMany(d => d.DependsOn).Distinct() ?? [];

    /// <summary>The nearest layers that stay below the ones dropped, the highest first (so it covers those below it).</summary>
    private static IEnumerable<string> Below(ResolvedProject project, IEnumerable<string> dropped, HashSet<string> gone)
    {
        var found = new HashSet<string>();
        void Visit(string layer)
        {
            foreach (var dependency in DependsOn(project, layer))
                if (gone.Contains(dependency))
                    Visit(dependency);
                else
                    found.Add(dependency);
        }
        foreach (var layer in dropped)
            Visit(layer);
        return project.Layers.Reverse().Select(l => l.Name).Where(found.Contains);
    }

    private static bool Reaches(ResolvedProject project, IEnumerable<string> from, string layer)
        => from.Any(l => l == layer || Reaches(project, DependsOn(project, l), layer));

    /// <summary>
    /// Takes the classes that went, and the ends of their layers' associations, off the own layers' sheets (a sheet with
    /// a class the model does not have cannot be saved). Gives the layers whose sheets changed.
    /// </summary>
    private static List<string> TakeOffSheets(string projectFile, MergedModel before, HashSet<string> gone, IProjectStore store)
    {
        var classes = before.Classes.Where(c => gone.Contains(c.Layer)).Select(c => c.FullName)
            .Concat(before.Interfaces.Where(i => gone.Contains(i.Layer)).Select(i => i.FullName))
            .Concat(before.ViewModels.Where(v => gone.Contains(v.Layer)).Select(v => v.FullName)).ToHashSet();
        var changed = new List<string>();
        foreach (var layer in ModelDesign.Load(projectFile).Own.Keys)
        {
            var view = ModelDesign.Load(projectFile);
            if (!view.Sheets.TryGetValue(layer, out var sheets))
                continue;
            var removed = 0;
            foreach (var (package, entry) in sheets.Packages)
                foreach (var sheet in entry.Sheets)
                {
                    foreach (var key in sheet.Classes.Keys.Where(k => classes.Contains(k.Contains('.') || package == "" ? k : $"{package}.{k}")).ToList())
                        removed += sheet.Classes.Remove(key) ? 1 : 0;
                    foreach (var key in sheet.Associations.Keys.Where(k => k.LastIndexOf('.') is > 0 and var dot && gone.Contains(k[..dot])).ToList())
                        removed += sheet.Associations.Remove(key) ? 1 : 0;
                }
            if (removed == 0)
                continue;
            var own = view.Own[layer];
            ModelDesign.Save(new ModelChange(projectFile, view.Version, [new LayerChange(layer, own.Classes, own.Interfaces, own.Associations, own.Extensions, own.ViewModels, sheets)]), store);
            changed.Add(layer);
        }
        return changed;
    }
}
