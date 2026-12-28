using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Not.Schema;
using YamlDotNet.RepresentationModel;

namespace Not.Designer;

/// <summary>What the designer draws of a project: every layer's classes and interfaces, their references, and the sheets they are drawn on.</summary>
/// <param name="Version">Of the files the designer changes; a save names it, so changes made meanwhile elsewhere are not overwritten.</param>
/// <param name="Associations">Of the merged model, those of interfaces' references included.</param>
/// <param name="Own">What the editable layers (the project's own and those of project references) declare, as their files have it.</param>
public sealed record ModelView(string Version, IReadOnlyList<string> Types, IReadOnlyList<ModelLayerView> Layers, IReadOnlyList<ModelClassView> Classes,
    IReadOnlyList<ModelInterfaceView> Interfaces, IReadOnlyList<ModelAssociation> Associations, IReadOnlyDictionary<string, OwnLayerView> Own,
    IReadOnlyDictionary<string, SheetsDefinition> Sheets, IReadOnlyList<ModelViewModelView> ViewModels);

public sealed record ModelLayerView(string Name, string Namespace, bool Own);

public sealed record ModelClassView(string Layer, string Name, string Namespace, string FullName, string? Base, IReadOnlyList<string> Interfaces,
    IReadOnlyList<ModelProperty> Properties);

/// <summary>An interface; <see cref="ReferenceTargets"/>: the full name of the class each reference points to.</summary>
public sealed record ModelInterfaceView(string Layer, string Name, string Namespace, string FullName, InterfaceDefinition Definition,
    IReadOnlyDictionary<string, string> ReferenceTargets);

/// <summary>A view model; <see cref="ReferenceTargets"/>: the full name of the class each reference points to.</summary>
public sealed record ModelViewModelView(string Layer, string Name, string Namespace, string FullName, ViewModelDefinition Definition,
    IReadOnlyDictionary<string, string> ReferenceTargets);

/// <param name="Extensions">What the layer adds to classes of the layers below: one per class, as the files name it.</param>
public sealed record OwnLayerView(IReadOnlyList<ClassDefinition> Classes, IReadOnlyList<InterfaceDefinition> Interfaces, IReadOnlyList<AssociationDefinition> Associations,
    IReadOnlyList<ExtensionDefinition> Extensions, IReadOnlyList<ViewModelDefinition> ViewModels);

/// <summary>A save: the editable layers that changed, checked and written together, so one may use what another renames or adds.</summary>
public sealed record ModelChange(string Path, string Version, IReadOnlyList<LayerChange> Layers);

/// <summary>What a layer declares as it shall be (ids decide what stays the same) and its sheets.</summary>
public sealed record LayerChange(string Layer, IReadOnlyList<ClassDefinition> Classes, IReadOnlyList<InterfaceDefinition> Interfaces,
    IReadOnlyList<AssociationDefinition> Associations, IReadOnlyList<ExtensionDefinition> Extensions,
    IReadOnlyList<ViewModelDefinition> ViewModels, SheetsDefinition Sheets);

/// <summary>Where the designer writes a project's files: the local disk; a hosted designer would commit them to git instead.</summary>
public interface IProjectStore
{
    void Write(IReadOnlyDictionary<string, string> files);
}

public sealed class DiskStore : IProjectStore
{
    public void Write(IReadOnlyDictionary<string, string> files)
    {
        // Each file whole or not at all: written next to it, then moved over it.
        foreach (var (path, text) in files)
        {
            var temp = path + ".saving";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
    }
}

/// <summary>
/// The model of a project for the designer, and saving changes to it: the editable layers' files are changed in place
/// (<see cref="YamlText"/>), so their comments and layout stay; nothing is written unless the merged model checks.
/// </summary>
public static class ModelDesign
{
    private static ResolvedProject Resolve(string path)
    {
        var file = NotProjectLoader.FileIn(path);
        return NotProjectLoader.Resolve(file, ModuleCatalog.Restored(file));
    }

    public static ModelView Load(string path) => View(Resolve(path));

    private static ModelView View(ResolvedProject project)
    {
        var model = project.Merge();
        return new ModelView(Version(project), Enum.GetNames<PropertyType>(),
            [.. project.Layers.Select(l => new ModelLayerView(l.Name, ClassNames.NamespaceOf(l), l.Own))],
            [.. model.Classes.Select(c => new ModelClassView(c.Layer, c.Name, c.Namespace, c.FullName, c.Base, c.Interfaces, c.Properties))],
            [.. model.Interfaces.Select(i => new ModelInterfaceView(i.Layer, i.Definition.Name, i.Namespace, i.FullName, i.Definition, i.ReferenceTargets))],
            model.Associations,
            project.Layers.Where(l => l.Editable).ToDictionary(l => l.Name, l => new OwnLayerView(
                [.. l.Definitions.SelectMany(d => d.Classes)], [.. l.Definitions.SelectMany(d => d.Interfaces)], [.. l.Definitions.SelectMany(d => d.Associations)],
                Merged(l.Definitions.SelectMany(d => d.Extensions), e => e.Class), [.. l.Definitions.SelectMany(d => d.ViewModels)])),
            project.Layers.Where(l => l.Files.Sheets.Count > 0 && File.Exists(l.Files.Sheets[0]))
                .ToDictionary(l => l.Name, l => SheetsDefinition.Parse(File.ReadAllText(l.Files.Sheets[0]))),
            [.. model.ViewModels.Select(v => new ModelViewModelView(v.Layer, v.Name, v.Namespace, v.FullName, v.Definition, v.ReferenceTargets))]);
    }

    /// <summary>The extensions with those of the same class in one (a layer may extend a class in several places).</summary>
    private static List<ExtensionDefinition> Merged(IEnumerable<ExtensionDefinition> extensions, Func<ExtensionDefinition, string> of)
        => [.. extensions.GroupBy(of).Select(g => new ExtensionDefinition
        {
            Class = g.First().Class, Interfaces = [.. g.SelectMany(e => e.Interfaces).Distinct()], Properties = [.. g.SelectMany(e => e.Properties)],
        })];

    private static string FullName(string ns, string name) => ModelMerger.FullName(ns, name);

    /// <summary>Of the editable layers' project, model and sheets files.</summary>
    private static string Version(ResolvedProject project)
    {
        var editable = project.Layers.Where(l => l.Editable).ToList();
        var files = editable.Select(l => l.Project).Distinct().Concat(editable.SelectMany(l => l.Files.Model.Concat(l.Files.Sheets)));
        var text = string.Join("\0", files.Select(f => f + "\0" + (File.Exists(f) ? File.ReadAllText(f) : "")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>
    /// Saves what layers declare and their sheets: gives the model as it is then and the files written. A renamed class gets
    /// its new name in the editable layers' UI, workflow, rule, event and known object files too.
    /// </summary>
    public static (ModelView Model, IReadOnlyList<string> Written) Save(ModelChange change, IProjectStore store)
    {
        var project = Resolve(change.Path);
        if (Version(project) != change.Version)
            throw new InvalidOperationException("The project's files have changed since they were opened: open them again (the unsaved changes are lost).");
        if (change.Layers.GroupBy(l => l.Layer).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"The layer '{twice.Key}' is there twice.");
        var layers = change.Layers.Select(c => (Change: c, Layer: project.Layers.FirstOrDefault(l => l.Editable && l.Name == c.Layer)
            ?? throw new ArgumentException($"The project has no layer '{c.Layer}' to edit."))).ToList();
        var before = ClassNames.Of(project, []);
        var after = ClassNames.Of(project, change.Layers);
        var files = new Dictionary<string, string>();
        foreach (var (layerChange, layer) in layers)
            foreach (var (file, text) in Changed(layer, layerChange, before, after))
                files[file] = text;
        var renames = before.RenamedIn(after);
        if (renames.Count > 0)
            foreach (var file in project.Layers.Where(l => l.Editable).SelectMany(l => l.Files.Ui.Concat(l.Files.Workflows).Concat(l.Files.Rules).Concat(l.Files.Events).Concat(l.Files.Knowns)))
            {
                var text = File.ReadAllText(file);
                if (EntityNames.Rename(text, renames, before.All, after.All) is var renamed && renamed != text)
                    files[file] = renamed;
            }

        // The check: the merged model of every layer, the changed files as they would be written.
        string Text(string file) => files.GetValueOrDefault(file) ?? File.ReadAllText(file);
        void Check(ResolvedProject of)
        {
            var definitions = of.Layers.SelectMany(l => l.Files.Model.Any(files.ContainsKey) ? l.Files.Model.Select(f => LayerLoader.Parse(Text(f))) : l.Definitions).ToList();
            var model = ModelMerger.Merge(definitions, of.Top,
                of.UiFiles.Select(f => LayerLoader.ParseUi(Text(f))).Concat(of.WorkflowFiles.Select(f => LayerLoader.ParseWorkflows(Text(f))))
                    .Concat(of.RuleFiles.Select(f => LayerLoader.ParseRules(Text(f)))).Concat(of.EventFiles.Select(f => LayerLoader.ParseEvents(Text(f))))
                    .Concat(of.KnownFiles.Select(f => LayerLoader.ParseKnowns(Text(f)))));
            var types = model.Classes.Select(c => c.FullName).Concat(model.Interfaces.Select(i => i.FullName)).Concat(model.ViewModels.Select(v => v.FullName)).ToHashSet();
            foreach (var (package, sheets) in change.Layers.Where(c => of.Layers.Any(l => l.Name == c.Layer)).SelectMany(l => l.Sheets.Packages))
                foreach (var sheet in sheets.Sheets)
                {
                    if (sheet.Name.Trim() == "" || sheets.Sheets.Count(s => s.Name == sheet.Name) > 1)
                        throw new ArgumentException($"Package {package}: every sheet needs a name of its own.");
                    if (sheet.Classes.Keys.FirstOrDefault(k => !types.Contains(k.Contains('.') ? k : FullName(package, k))) is { } missing)
                        throw new ArgumentException($"Sheet {sheet.Name} of {package}: the model has no class, interface or view model {missing}.");
                }
        }
        Check(project);
        CheckAlone(project.Layers.Where(l => change.Layers.Any(c => c.Layer == l.Name)
            || l.Files.Ui.Concat(l.Files.Workflows).Concat(l.Files.Rules).Concat(l.Files.Events).Concat(l.Files.Knowns).Any(files.ContainsKey)), Check);

        foreach (var (layerChange, layer) in layers)
            Sheets(layer, layerChange.Sheets, files);
        store.Write(files);
        var folder = System.IO.Path.GetDirectoryName(project.Path)!;
        return (View(Resolve(project.Path)), [.. files.Keys.Select(f => System.IO.Path.GetRelativePath(folder, f).Replace('\\', '/'))]);
    }

    /// <summary>
    /// Checks the projects of changed layers that are not the opened one's as they are without it: others build on them, too.
    /// One that did not hold on its own before (e.g. its packages are not restored) is not checked.
    /// </summary>
    internal static void CheckAlone(IEnumerable<ResolvedLayer> changed, Action<ResolvedProject> check)
    {
        foreach (var path in changed.Where(l => !l.Own).Select(l => l.Project).Distinct())
        {
            ResolvedProject alone;
            try
            {
                alone = Resolve(path);
                alone.Merge();
            }
            catch (Exception e) when (Problems.IsUsers(e))
            {
                continue;
            }
            try
            {
                check(alone);
            }
            catch (Exception e) when (Problems.IsUsers(e))
            {
                throw new InvalidOperationException($"{alone.Definition.Name} must hold without this project, too: {e.Message}", e);
            }
        }
    }

    // ── Model files ───────────────────────────────────────────────────────────

    private static string Type(PropertyType type) => JsonNamingPolicy.CamelCase.ConvertName(type.ToString());

    private static string Id(object id) => Convert.ToString(id, CultureInfo.InvariantCulture)!;

    private static void Unique<T>(IEnumerable<T> items, Func<T, object> id, string what, string key = "id")
    {
        if (items.GroupBy(id).FirstOrDefault(g => g.Count() > 1) is { } dupe)
            throw new ArgumentException($"Two {what} have the {key} {dupe.Key}.");
    }

    // The order the keys are written in: a new one goes before those after it.
    private static readonly string[] LayerKeys = ["name", "namespace", "cidPrefix", "dependsOn", "interfaces", "classes", "viewModels", "extensions", "associations"];
    private static readonly string[] ClassKeys = ["cid", "name", "namespace", "base", "mapping", "table", "interfaces", "properties"];
    private static readonly string[] ViewModelKeys = ["cid", "name", "namespace", "properties", "references", "constructors"];
    private static readonly string[] ExtensionKeys = ["class", "interfaces", "properties"];
    private static readonly string[] InterfaceKeys = ["cid", "name", "namespace", "external", "properties", "references"];
    private static readonly string[] PropertyKeys = ["id", "name", "type", "required", "maxLength", "precision", "scale"];
    private static readonly string[] ReferenceKeys = ["id", "name", "class", "required"];
    private static readonly string[] EndKeys = ["class", "property", "multiplicity"];

    private static string[] After(string[] keys, string key) => keys[(Array.IndexOf(keys, key) + 1)..];

    /// <summary>The texts of the layer's model files that change, by path.</summary>
    private static Dictionary<string, string> Changed(ResolvedLayer layer, LayerChange change, ClassNames before, ClassNames after)
    {
        Unique(change.Classes.Select(c => c.Cid).Concat(change.Interfaces.Select(i => i.Cid)).Concat(change.ViewModels.Select(v => v.Cid)), c => c, "classes, interfaces or view models");
        Unique(change.Associations, a => a.Id, "associations");
        var classes = change.Classes.ToDictionary(c => c.Cid);
        var interfaces = change.Interfaces.ToDictionary(i => i.Cid);
        var viewModels = change.ViewModels.ToDictionary(v => v.Cid);
        var associations = change.Associations.ToDictionary(a => a.Id);
        var texts = new Dictionary<string, string>();
        for (var f = 0; f < layer.Files.Model.Count; f++)
        {
            var file = layer.Files.Model[f];
            var definition = layer.Definitions[f];
            var yaml = new YamlText(File.ReadAllText(file));
            Items(yaml, r => r, "classes", definition.Classes, f == 0 ? change.Classes.Where(c => !layer.Definitions.Any(d => d.Classes.Any(o => o.Cid == c.Cid))).ToList() : [],
                c => c.Cid, "cid", classes.GetValueOrDefault, (at, old, want) => Class(yaml, at, old, want), NewClass, After(LayerKeys, "classes"), reorder: false);
            Items(yaml, r => r, "interfaces", definition.Interfaces, f == 0 ? change.Interfaces.Where(i => !layer.Definitions.Any(d => d.Interfaces.Any(o => o.Cid == i.Cid))).ToList() : [],
                i => i.Cid, "cid", interfaces.GetValueOrDefault, (at, old, want) => Interface(yaml, at, old, want), NewInterface, After(LayerKeys, "interfaces"), reorder: false);
            Items(yaml, r => r, "viewModels", definition.ViewModels, f == 0 ? change.ViewModels.Where(v => !layer.Definitions.Any(d => d.ViewModels.Any(o => o.Cid == v.Cid))).ToList() : [],
                v => v.Cid, "cid", viewModels.GetValueOrDefault, (at, old, want) => ViewModel(yaml, at, old, want), NewViewModel, After(LayerKeys, "viewModels"), reorder: false);
            Items(yaml, r => r, "associations", definition.Associations, f == 0 ? change.Associations.Where(a => !layer.Definitions.Any(d => d.Associations.Any(o => o.Id == a.Id))).ToList() : [],
                a => a.Id, "id", associations.GetValueOrDefault, (at, old, want) =>
                {
                    End(yaml, r => (YamlMappingNode)YamlText.Get(at(r), "source")!, old.Source, want.Source);
                    End(yaml, r => (YamlMappingNode)YamlText.Get(at(r), "target")!, old.Target, want.Target);
                }, NewAssociation, [], reorder: false);
            texts[file] = yaml.Result;
        }
        Extensions(layer, texts, change.Extensions, before, after);
        foreach (var (file, text) in texts.ToList())
            if (text == File.ReadAllText(file))
                texts.Remove(file);
        return texts;
    }

    /// <summary>
    /// What the layer adds to classes of the layers below. The files may extend a class in several places: each keeps what it
    /// has of it, and what is new goes to the first; a renamed class gets its new name. One left without anything is removed.
    /// </summary>
    private static void Extensions(ResolvedLayer layer, Dictionary<string, string> texts, IReadOnlyList<ExtensionDefinition> wants, ClassNames before, ClassNames after)
    {
        // By the class's identity: its name may change with this save.
        var wanted = Merged(wants, w => after.Find(layer.Name, w.Class)
            ?? throw new ModelDefinitionException($"Layer '{layer.Name}' extends unknown class '{w.Class}'.")).ToDictionary(w => after.Find(layer.Name, w.Class)!);
        var olds = layer.Files.Model.SelectMany((f, i) => layer.Definitions[i].Extensions.Select((e, at) => (File: f, Index: at, Definition: e, Class: before.Find(layer.Name, e.Class)))).ToList();
        // The last first, so the places of the others stay.
        foreach (var (file, index, old, extended) in Enumerable.Reverse(olds))
        {
            var yaml = new YamlText(texts[file]);
            var same = olds.Where(o => o.Class == extended).Select(o => o.Definition).ToList();
            var want = extended == null ? null : wanted.GetValueOrDefault(extended);
            bool Here<T>(T item, Func<ExtensionDefinition, IEnumerable<T>> of) => of(old).Contains(item) || (same[0] == old && !same.Any(e => of(e).Contains(item)));
            List<PropertyDefinition> properties = [.. want?.Properties.Where(p => Here(p.Id, e => e.Properties.Select(o => o.Id))) ?? []];
            List<string> interfaces = [.. want?.Interfaces.Where(i => Here(i, e => e.Interfaces)) ?? []];
            var empty = properties.Count == 0 && interfaces.Count == 0;
            if (want == null || (empty && (old.Properties.Count > 0 || old.Interfaces.Count > 0)))
                yaml.RemoveAt(r => r, "extensions", index);
            else
            {
                YamlMappingNode At(YamlMappingNode r) => (YamlMappingNode)YamlText.Items(r, "extensions")[index];
                Set(yaml, At, ExtensionKeys, "class", old.Class, after.NameFor(layer.Name, extended!, old.Class));
                if (!old.Interfaces.SequenceEqual(interfaces))
                    yaml.Set(At, "interfaces", interfaces.Count == 0 ? null : YamlText.Flow(interfaces), After(ExtensionKeys, "interfaces"));
                Properties(yaml, At, old.Properties, properties, old.Class);
            }
            texts[file] = yaml.Result;
        }
        var first = layer.Files.Model[0];
        foreach (var (_, want) in wanted.Where(w => (w.Value.Properties.Count > 0 || w.Value.Interfaces.Count > 0) && olds.All(o => o.Class != w.Key)))
        {
            Unique(want.Properties, p => p.Id, $"properties of {want.Class}");
            var yaml = new YamlText(texts[first]);
            yaml.Insert(r => r, "extensions", YamlText.Items(yaml.Root, "extensions").Count, NewExtension(want), block: true, After(LayerKeys, "extensions"));
            texts[first] = yaml.Result;
        }
    }

    /// <summary>
    /// A list of items with ids (classes, properties, associations, ...; those of a view model have names only): those no longer wanted are removed, the others
    /// changed, new ones added at the end; with <paramref name="reorder"/> then put in the wanted order.
    /// </summary>
    private static void Items<T, TId>(YamlText yaml, YamlText.At parent, string key, IReadOnlyList<T> olds, IReadOnlyList<T> added, Func<T, TId> id, string idKey,
        Func<TId, T?> wanted, Action<YamlText.At, T, T> edit, Func<T, string> text, string[] before, bool reorder, IReadOnlyList<T>? order = null)
        where T : class where TId : notnull
    {
        YamlText.At At(TId itemId) => r => YamlText.Items(parent(r), key).OfType<YamlMappingNode>().First(i => YamlText.Value(i, idKey) == Id(itemId));
        foreach (var old in olds.Reverse())
            if (wanted(id(old)) is not { } want)
                yaml.RemoveAt(parent, key, YamlText.Items(parent(yaml.Root), key).ToList().IndexOf(At(id(old))(yaml.Root)));
            else
                edit(At(id(old)), old, want);
        foreach (var add in added)
            yaml.Insert(parent, key, YamlText.Items(parent(yaml.Root), key).Count, text(add), block: true, before);
        if (!reorder || order == null)
            return;
        for (var i = 0; i < order.Count; i++)
        {
            var ids = YamlText.Items(parent(yaml.Root), key).OfType<YamlMappingNode>().Select(p => YamlText.Value(p, idKey)).ToList();
            var from = ids.IndexOf(Id(id(order[i])));
            if (from != i)
                yaml.Move(parent, key, from, i);
        }
    }

    private static void Set(YamlText yaml, YamlText.At at, string[] keys, string key, object? from, object? to)
    {
        if (!Equals(from, to))
            yaml.Set(at, key, to == null ? null : YamlText.Scalar(to), After(keys, key));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Class(YamlText yaml, YamlText.At at, ClassDefinition old, ClassDefinition want)
    {
        Set(yaml, at, ClassKeys, "name", old.Name, want.Name);
        Set(yaml, at, ClassKeys, "namespace", old.Namespace, Blank(want.Namespace));
        Set(yaml, at, ClassKeys, "base", old.Base, Blank(want.Base));
        Set(yaml, at, ClassKeys, "mapping", old.Mapping, Blank(want.Mapping));
        Set(yaml, at, ClassKeys, "table", old.Table, Blank(want.Table));
        if (!old.Interfaces.SequenceEqual(want.Interfaces))
            yaml.Set(at, "interfaces", want.Interfaces.Count == 0 ? null : YamlText.Flow(want.Interfaces), After(ClassKeys, "interfaces"));
        Properties(yaml, at, old.Properties, want.Properties, want.Name);
    }

    private static void Interface(YamlText yaml, YamlText.At at, InterfaceDefinition old, InterfaceDefinition want)
    {
        Set(yaml, at, InterfaceKeys, "name", old.Name, want.Name);
        Set(yaml, at, InterfaceKeys, "namespace", old.Namespace, Blank(want.Namespace));
        Set(yaml, at, InterfaceKeys, "external", old.External ? true : null, want.External ? true : null);
        Properties(yaml, at, old.Properties, want.Properties, want.Name);
        Unique(want.References, r => r.Id, $"references of {want.Name}");
        var references = want.References.ToDictionary(r => r.Id);
        Items(yaml, at, "references", old.References, [.. want.References.Where(r => old.References.All(o => o.Id != r.Id))], r => r.Id, "id",
            references.GetValueOrDefault, (item, before, after) =>
            {
                Set(yaml, item, ReferenceKeys, "name", before.Name, after.Name);
                Set(yaml, item, ReferenceKeys, "class", before.Class, after.Class);
                Set(yaml, item, ReferenceKeys, "required", before.Required ? true : null, after.Required ? true : null);
            }, Reference, [], reorder: true, want.References);
    }

    // shortcut: without ids, a renamed property or reference is written anew (a comment behind it goes); give them ids if that hurts.
    private static void ViewModel(YamlText yaml, YamlText.At at, ViewModelDefinition old, ViewModelDefinition want)
    {
        Set(yaml, at, ViewModelKeys, "name", old.Name, want.Name);
        Set(yaml, at, ViewModelKeys, "namespace", old.Namespace, Blank(want.Namespace));
        Unique(want.Properties, p => p.Name, $"properties of {want.Name}", "name");
        var properties = want.Properties.ToDictionary(p => p.Name);
        Items(yaml, at, "properties", old.Properties, [.. want.Properties.Where(p => old.Properties.All(o => o.Name != p.Name))], p => p.Name, "name",
            properties.GetValueOrDefault, (item, before, after) => Value(yaml, item, before, after), Property, After(ViewModelKeys, "properties"), reorder: true, want.Properties);
        Unique(want.References, r => r.Name, $"references of {want.Name}", "name");
        var references = want.References.ToDictionary(r => r.Name);
        Items(yaml, at, "references", old.References, [.. want.References.Where(r => old.References.All(o => o.Name != r.Name))], r => r.Name, "name",
            references.GetValueOrDefault, (item, before, after) =>
            {
                Set(yaml, item, ReferenceKeys, "class", before.Class, after.Class);
                Set(yaml, item, ReferenceKeys, "required", before.Required ? true : null, after.Required ? true : null);
            }, Reference, After(ViewModelKeys, "references"), reorder: true, want.References);
        Constructors(yaml, at, old.Constructors, want.Constructors);
    }

    /// <summary>They have no ids: one that changed is written anew, the others stay as they are written.</summary>
    private static void Constructors(YamlText yaml, YamlText.At at, IReadOnlyList<ConstructorDefinition> olds, IReadOnlyList<ConstructorDefinition> wants)
    {
        var wanted = wants.Select(c => Constructor(c)).ToList();
        var there = olds.Select(c => Constructor(c)).ToList();
        for (var i = there.Count - 1; i >= 0; i--)
            if (!wanted.Contains(there[i]))
                Remove(i);
        for (var i = 0; i < wanted.Count; i++)
            if (there.ElementAtOrDefault(i) != wanted[i])
            {
                var map = at(yaml.Root);
                var flow = YamlText.IsFlow(map) || (YamlText.Get(map, "constructors") is YamlSequenceNode { Children.Count: > 0 } list && YamlText.IsFlow(list));
                yaml.Insert(at, "constructors", i, flow ? $"{{ {Constructor(wants[i], ", ")} }}" : wanted[i], block: true);
                there.Insert(i, wanted[i]);
            }
        while (there.Count > wanted.Count)
            Remove(there.Count - 1);
        if (olds.Count > 0 && wanted.Count == 0)
            yaml.Set(at, "constructors", null);

        void Remove(int index)
        {
            yaml.RemoveAt(at, "constructors", index);
            there.RemoveAt(index);
        }
    }

    private static string Constructor(ConstructorDefinition c, string separator = "\n") => string.Join(separator, new[]
    {
        c.Parameters.Count == 0 ? null : $"parameters: [{string.Join(", ", c.Parameters.Select(p => YamlText.Flow(("name", p.Name), ("type", p.Type is { } type ? Type(type) : null), ("class", p.Class))))}]",
        c.Values.Count == 0 ? null : $"values: {YamlText.Flow([.. c.Values.Select(v => (v.Key, (object?)v.Value))])}",
    }.OfType<string>());

    private static void Value(YamlText yaml, YamlText.At item, ValuePropertyDefinition before, ValuePropertyDefinition after)
    {
        Set(yaml, item, PropertyKeys, "name", before.Name, after.Name);
        Set(yaml, item, PropertyKeys, "type", Type(before.Type), Type(after.Type));
        Set(yaml, item, PropertyKeys, "required", before.Required ? true : null, after.Required ? true : null);
        Set(yaml, item, PropertyKeys, "maxLength", before.MaxLength, after.MaxLength);
        Set(yaml, item, PropertyKeys, "precision", before.Precision, after.Precision);
        Set(yaml, item, PropertyKeys, "scale", before.Scale, after.Scale);
    }

    private static void Properties(YamlText yaml, YamlText.At at, IReadOnlyList<PropertyDefinition> olds, IReadOnlyList<PropertyDefinition> wants, string owner)
    {
        Unique(wants, p => p.Id, $"properties of {owner}");
        var wanted = wants.ToDictionary(p => p.Id);
        Items(yaml, at, "properties", olds, [.. wants.Where(p => olds.All(o => o.Id != p.Id))], p => p.Id, "id", wanted.GetValueOrDefault, (item, before, after) => Value(yaml, item, before, after), Property, ["references"], reorder: true, wants);
    }

    private static void End(YamlText yaml, YamlText.At at, AssociationEndDefinition old, AssociationEndDefinition want)
    {
        Set(yaml, at, EndKeys, "class", old.Class, want.Class);
        Set(yaml, at, EndKeys, "property", old.Property, want.Property);
        Set(yaml, at, EndKeys, "multiplicity", old.Multiplicity, want.Multiplicity);
    }

    private static string Property(ValuePropertyDefinition p) => YamlText.Flow(("id", (p as PropertyDefinition)?.Id), ("name", p.Name), ("type", Type(p.Type)),
        ("required", p.Required ? true : null), ("maxLength", p.MaxLength), ("precision", p.Precision), ("scale", p.Scale));

    private static string Reference(InterfaceReferenceDefinition r) => YamlText.Flow(("id", r.Id), ("name", r.Name), ("class", r.Class), ("required", r.Required ? true : null));

    private static string Reference(ViewModelReferenceDefinition r) => YamlText.Flow(("name", r.Name), ("class", r.Class), ("required", r.Required ? true : null));

    private static string EndText(AssociationEndDefinition e) => YamlText.Flow(("class", e.Class), ("property", e.Property), ("multiplicity", e.Multiplicity));

    private static IEnumerable<string> Lines<T>(string key, IReadOnlyList<T> items, Func<T, string> text)
        => items.Count == 0 ? [$"{key}: []"] : [$"{key}:", .. items.Select(i => "  - " + text(i))];

    /// <summary>A new class as block lines.</summary>
    private static string NewClass(ClassDefinition c)
    {
        var lines = new List<string> { $"cid: {c.Cid}", $"name: {YamlText.Scalar(c.Name)}" };
        foreach (var (key, value) in new[] { ("namespace", c.Namespace), ("base", c.Base), ("mapping", c.Mapping), ("table", c.Table) })
            if (Blank(value) is { } v)
                lines.Add($"{key}: {YamlText.Scalar(v)}");
        if (c.Interfaces.Count > 0)
            lines.Add($"interfaces: {YamlText.Flow(c.Interfaces)}");
        lines.AddRange(Lines("properties", c.Properties, Property));
        return string.Join('\n', lines);
    }

    private static string NewExtension(ExtensionDefinition e)
    {
        var lines = new List<string> { $"class: {YamlText.Scalar(e.Class)}" };
        if (e.Interfaces.Count > 0)
            lines.Add($"interfaces: {YamlText.Flow(e.Interfaces)}");
        if (e.Properties.Count > 0)
            lines.AddRange(Lines("properties", e.Properties, Property));
        return string.Join('\n', lines);
    }

    private static string NewInterface(InterfaceDefinition i)
    {
        var lines = new List<string> { $"cid: {i.Cid}", $"name: {YamlText.Scalar(i.Name)}" };
        if (Blank(i.Namespace) is { } ns)
            lines.Add($"namespace: {YamlText.Scalar(ns)}");
        if (i.External)
            lines.Add("external: true");
        lines.AddRange(Lines("properties", i.Properties, Property));
        if (i.References.Count > 0)
            lines.AddRange(Lines("references", i.References, Reference));
        return string.Join('\n', lines);
    }

    private static string NewViewModel(ViewModelDefinition v)
    {
        var lines = new List<string> { $"cid: {v.Cid}", $"name: {YamlText.Scalar(v.Name)}" };
        if (Blank(v.Namespace) is { } ns)
            lines.Add($"namespace: {YamlText.Scalar(ns)}");
        lines.AddRange(Lines("properties", v.Properties, Property));
        if (v.References.Count > 0)
            lines.AddRange(Lines("references", v.References, Reference));
        if (v.Constructors.Count > 0)
            lines.AddRange(Lines("constructors", v.Constructors, c => $"{{ {Constructor(c, ", ")} }}"));
        return string.Join('\n', lines);
    }

    private static string NewAssociation(AssociationDefinition a)
        => string.Join('\n', $"id: {a.Id}", $"source: {EndText(a.Source)}", $"target: {EndText(a.Target)}");

    // ── Sheets ────────────────────────────────────────────────────────────────

    /// <summary>The layer's sheets file, and its entry in the project file if it has none yet.</summary>
    /// <summary>
    /// A new file of a layer, next to its first model file (shop.yaml: shop.sheets.yaml), entered in the layer's project file under
    /// <paramref name="key"/> (the project file's new text goes into <paramref name="files"/>). Gives its path.
    /// </summary>
    internal static string NewLayerFile(ResolvedLayer layer, string key, string extension, string[] before, Dictionary<string, string> files)
    {
        var folder = System.IO.Path.GetDirectoryName(layer.Project)!;
        var model = layer.Files.Model[0];
        var file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(model)!, System.IO.Path.GetFileNameWithoutExtension(model) + extension);
        var yaml = new YamlText(files.GetValueOrDefault(layer.Project) ?? File.ReadAllText(layer.Project));
        YamlMappingNode At(YamlMappingNode root) => YamlText.Items(root, "layers").OfType<YamlMappingNode>()
            .First(l => YamlText.Items(l, "model").OfType<YamlScalarNode>().Any(m => System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, m.Value!)) == model));
        yaml.Set(At, key, YamlText.Flow([System.IO.Path.GetRelativePath(folder, file).Replace('\\', '/')]), before);
        files[layer.Project] = yaml.Result;
        return file;
    }

    private static void Sheets(ResolvedLayer layer, SheetsDefinition sheets, Dictionary<string, string> files)
    {
        // No sheets yet, and none drawn (e.g. a change by an AI agent): no file for them.
        if (layer.Files.Sheets.Count == 0 && sheets.Packages.Values.All(p => p.Sheets.Count == 0))
            return;
        var file = layer.Files.Sheets.FirstOrDefault() ?? NewLayerFile(layer, "sheets", ".sheets.yaml", ["code"], files);
        var old = File.Exists(file) ? File.ReadAllText(file) : null;
        var header = old == null
            ? $"# Where the designer draws the classes of the {layer.Name} layer: the sheets of each package, the classes on them and their places.\n"
            : string.Concat(old.ReplaceLineEndings("\n").Split('\n').TakeWhile(l => l.StartsWith('#')).Select(l => l + "\n"));
        var text = SheetsDefinition.Write(sheets, header);
        if (old?.Contains("\r\n") == true)
            text = text.ReplaceLineEndings("\r\n");
        if (text != old)
            files[file] = text;
    }
}
