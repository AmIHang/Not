using Not.Schema;

namespace Not.Designer;

/// <summary>What the designer shows of an opened project: its layers (own and those it builds on) and their classes.</summary>
public sealed record ProjectSummary(string Name, string Kind, string? Version, string Path, string Top, IReadOnlyList<ReferenceSummary> References, IReadOnlyList<LayerSummary> Layers)
{
    /// <summary>Opens a project file, or the one project file in a folder.</summary>
    public static ProjectSummary Open(string path)
    {
        var file = Directory.Exists(path) ? NotProjectLoader.FileIn(path) : path;
        // Modules from packages as the last restore left them.
        var project = NotProjectLoader.Resolve(file, ModuleCatalog.Restored(file));
        var model = project.Merge();
        var folder = System.IO.Path.GetDirectoryName(project.Path)!;
        string Relative(string f) => System.IO.Path.GetRelativePath(folder, f).Replace('\\', '/');
        return new ProjectSummary(project.Definition.Name, project.Definition.Kind!, project.Definition.Version, project.Path, project.Top,
            [.. project.Definition.References.Select(r => new ReferenceSummary(r.Id, r.Name, r.Version, r.Path, r.Git, r.Branch))],
            [.. project.Layers.Select(l => new LayerSummary(l.Name, l.Definitions.Select(d => d.Namespace).FirstOrDefault(n => n != "") ?? "", l.Own,
                [.. l.Files.Model.Concat(l.Files.Ui).Concat(l.Files.Workflows).Concat(l.Files.Rules).Concat(l.Files.Events).Concat(l.Files.Settings).Select(Relative)],
                [.. l.Definitions.SelectMany(d => d.DependsOn).Distinct()],
                [.. model.Classes.Where(c => c.Layer == l.Name).Select(c => new ClassSummary(c.Name, c.FullName, c.Base, c.Properties.Count, c.Interfaces))],
                [.. model.Classes.SelectMany(c => c.Properties.Where(p => p.Layer == l.Name && p.Interface == null && c.Layer != l.Name).Select(_ => c.FullName)).Distinct()]))]);
    }
}

/// <summary>A project this one builds on; <see cref="Path"/> null: from its package, in <see cref="Version"/> or a later fix.</summary>
public sealed record ReferenceSummary(Guid? Id, string Name, string? Version, string? Path, string? Git, string? Branch);

/// <summary>A layer; <see cref="Extends"/>: classes of lower layers it adds properties to.</summary>
public sealed record LayerSummary(string Name, string Namespace, bool Own, IReadOnlyList<string> Files, IReadOnlyList<string> DependsOn,
    IReadOnlyList<ClassSummary> Classes, IReadOnlyList<string> Extends);

public sealed record ClassSummary(string Name, string FullName, string? Base, int Properties, IReadOnlyList<string> Interfaces);
