using Not.Schema;

namespace Not.Designer;

/// <summary>
/// What the designer shows of an opened project: its accent colour (of its top layer), its languages (the invariant one first; the default ones if its file names none), its layers (own and those it builds on) and their classes, what its file
/// refers to (<see cref="References"/>), the modules it uses: the layers of other projects, the lowest first, and its web client (null: none).
/// </summary>
public sealed record ProjectSummary(string Name, string Kind, string? Version, string? Description, string Path, string Top,
    UiAccentView Accent, IReadOnlyList<string> Languages, IReadOnlyList<ReferenceSummary> References, IReadOnlyList<ModuleSummary> Modules, IReadOnlyList<LayerSummary> Layers,
    WebAppSummary? Web)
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
        return new ProjectSummary(project.Definition.Name, project.Definition.Kind!, project.Definition.Version, project.Definition.Description, project.Path, project.Top,
            UiDesign.Accent(project),
            project.Definition.Languages is { Count: > 0 } languages ? languages : NotProjectDefinition.DefaultLanguages,
            [.. project.Definition.References.Select(r => new ReferenceSummary(r.Id, r.Name, r.Version, r.Path, r.Git, r.Branch))],
            [.. from layer in project.Layers
                where !layer.Own
                let used = project.References.First(r => r.Path == layer.Project)
                select new ModuleSummary(layer.Name, used.Definition.Name, used.Definition.Version, used.Path, used.Source,
                    used.Source == ReferenceSource.Git ? used.Reference.Branch : null, used.By == project.Definition.Name ? null : used.By,
                    used.Definition.Identity, ModuleRemoval.IsRemovable(project.Definition, used))],
            [.. project.Layers.Select(l => new LayerSummary(l.Name, l.Definitions.Select(d => d.Namespace).FirstOrDefault(n => n != "") ?? "", l.Own, l.Editable,
                [.. l.Files.Model.Concat(l.Files.Ui).Concat(l.Files.Workflows).Concat(l.Files.Rules).Concat(l.Files.Events).Concat(l.Files.Knowns).Concat(l.Files.Settings).Select(Relative)],
                [.. l.Definitions.SelectMany(d => d.DependsOn).Distinct()],
                [.. model.Classes.Where(c => c.Layer == l.Name).Select(c => new ClassSummary(c.Name, c.FullName, c.Base, c.Properties.Count, c.Interfaces))],
                [.. model.Classes.SelectMany(c => c.Properties.Where(p => p.Layer == l.Name && p.Interface == null && c.Layer != l.Name).Select(_ => c.FullName)).Distinct()]))],
            WebApp.Of(project.Path));
    }
}

/// <summary>A project this one builds on; <see cref="Path"/> null: from its package, in <see cref="Version"/> or a later fix.</summary>
public sealed record ReferenceSummary(Guid? Id, string Name, string? Version, string? Path, string? Git, string? Branch);

/// <summary>
/// A module as it is used: a layer of the project <see cref="Project"/> (one may hold several, e.g. Not: System and
/// Security), that project's version, its file, where that was found, and the project whose reference it is
/// (<see cref="Via"/>; null: the opened one's own). <see cref="Id"/>: that project's identity (id, else name), to remove
/// it by, if it is <see cref="Removable"/>.
/// </summary>
public sealed record ModuleSummary(string Name, string Project, string? Version, string Path, ReferenceSource Source, string? Branch, string? Via,
    string Id, bool Removable);

/// <summary>A layer; <see cref="Editable"/>: own, or of a project reference; <see cref="Extends"/>: classes of lower layers it adds properties to.</summary>
public sealed record LayerSummary(string Name, string Namespace, bool Own, bool Editable, IReadOnlyList<string> Files, IReadOnlyList<string> DependsOn,
    IReadOnlyList<ClassSummary> Classes, IReadOnlyList<string> Extends);

public sealed record ClassSummary(string Name, string FullName, string? Base, int Properties, IReadOnlyList<string> Interfaces);
