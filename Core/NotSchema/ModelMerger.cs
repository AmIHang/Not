using System.Text.RegularExpressions;

namespace Not.Schema;

public static partial class ModelMerger
{
    /// <summary>
    /// Merges <paramref name="top"/> and all layers it depends on (transitively) into one model.
    /// A layer may be split over several files; files with the same layer name are combined. <paramref name="ui"/>
    /// are the UI files in their configured load order.
    /// <para>
    /// Classes, interfaces and view models are identified by namespace and name, so layers may declare the same name in different
    /// namespaces. A reference to one (base, interfaces, extensions, associations) may use the plain name while it is
    /// unique, else the full name.
    /// </para>
    /// </summary>
    public static MergedModel Merge(IEnumerable<LayerDefinition> layers, string top, IEnumerable<UiDefinition>? ui = null)
    {
        var byName = new Dictionary<string, LayerDefinition>();
        foreach (var layer in layers)
        {
            Require(layer.Name != "", "A layer has no name.");
            byName[layer.Name] = byName.TryGetValue(layer.Name, out var other) ? Combine(other, layer) : layer;
        }

        var order = new List<LayerDefinition>();
        AddInDependencyOrder(top, byName, order, []);

        // By full name (namespace and name).
        var classes = new Dictionary<string, ModelClass>();
        var interfaces = new Dictionary<string, ModelInterface>();
        var viewModels = new Dictionary<string, ModelViewModel>();
        var prefixes = new Dictionary<int, string>();
        var navigations = new Dictionary<string, HashSet<string>>();
        var associations = new List<ModelAssociation>();

        foreach (var layer in order)
        {
            if (layer.Interfaces.Count > 0 || layer.Classes.Count > 0 || layer.ViewModels.Count > 0)
            {
                Require(layer.CidPrefix is > 0 and <= LayerDefinition.MaxCidPrefix,
                    $"Layer '{layer.Name}' declares types and needs a cidPrefix between 1 and {LayerDefinition.MaxCidPrefix}.");
                Require(prefixes.TryAdd(layer.CidPrefix, layer.Name),
                    $"Layer '{layer.Name}' uses cidPrefix {layer.CidPrefix}, which is already used by layer '{prefixes[layer.CidPrefix]}'.");
            }

            var cids = new Dictionary<int, string>();
            foreach (var i in layer.Interfaces)
            {
                var ns = i.Namespace ?? layer.Namespace;
                var cid = AddType(layer, i.Cid, i.Name, FullName(ns, i.Name), cids, classes, interfaces, viewModels);
                interfaces[FullName(ns, i.Name)] = new ModelInterface(layer.Name, cid, i, ns);
                CheckProperties(i.Name, layer.Name, i.Properties);
            }

            foreach (var c in layer.Classes)
            {
                var ns = c.Namespace ?? layer.Namespace;
                var cid = AddType(layer, c.Cid, c.Name, FullName(ns, c.Name), cids, classes, interfaces, viewModels);
                classes[FullName(ns, c.Name)] = new ModelClass(layer.Name, cid, c, ns);
                navigations[FullName(ns, c.Name)] = [];
            }

            // An interface may point to a class of its own layer, so its references resolve once the classes are there.
            foreach (var i in layer.Interfaces)
            {
                var mi = interfaces[FullName(i.Namespace ?? layer.Namespace, i.Name)];
                foreach (var r in i.References)
                {
                    Require(r.Name != "" && r.Id > 0, $"Interface '{i.Name}': a reference needs a name and an id.");
                    Require(!mi.ReferenceTargets.ContainsKey(r.Name) && i.References.Count(x => x.Id == r.Id) == 1,
                        $"Interface '{i.Name}': reference '{r.Name}' or its id {r.Id} is used twice.");
                    mi.ReferenceTargets[r.Name] = Find(classes, r.Class, "class", $"Interface '{i.Name}' references", i.Namespace ?? layer.Namespace).FullName;
                }
            }

            foreach (var v in layer.ViewModels)
            {
                var ns = v.Namespace ?? layer.Namespace;
                var cid = AddType(layer, v.Cid, v.Name, FullName(ns, v.Name), cids, classes, interfaces, viewModels);
                viewModels[FullName(ns, v.Name)] = ViewModel(layer.Name, cid, v, ns, classes);
            }

            // References resolve against what this layer sees: its own and lower layers' types, so a higher layer
            // adding a type of the same name never makes them ambiguous. A name in the same namespace comes first.
            foreach (var c in layer.Classes.Where(c => c.Base != null))
                classes[FullName(c.Namespace ?? layer.Namespace, c.Name)].Base =
                    Find(classes, c.Base!, "base class", $"Class '{c.Name}' has", c.Namespace ?? layer.Namespace).FullName;

            foreach (var c in layer.Classes)
                Extend(classes[FullName(c.Namespace ?? layer.Namespace, c.Name)], layer.Name, c.Properties, c.Interfaces, interfaces, navigations,
                    associations, c.Namespace ?? layer.Namespace);

            foreach (var e in layer.Extensions)
                Extend(Find(classes, e.Class, "class", $"Layer '{layer.Name}' extends", layer.Namespace), layer.Name, e.Properties, e.Interfaces,
                    interfaces, navigations, associations, layer.Namespace);

            var associationIds = new HashSet<int>();
            foreach (var a in layer.Associations)
            {
                Require(a.Id > 0, $"Layer '{layer.Name}': an association has no id.");
                Require(associationIds.Add(a.Id), $"Layer '{layer.Name}': association id {a.Id} is used twice.");
                var source = ToEnd(a.Source, a.Id, layer, classes, navigations);
                var target = ToEnd(a.Target, a.Id, layer, classes, navigations);
                Require(source.Multiplicity != Multiplicity.Many || target.Multiplicity != Multiplicity.Many,
                    $"Layer '{layer.Name}': association {a.Id} is many-to-many, which is not supported.");
                associations.Add(new ModelAssociation(layer.Name, a.Id, source, target));
            }
        }

        foreach (var c in classes.Values)
            CheckBase(c, classes);
        CheckTables(classes.Values);
        MoveRedeclaredPropertiesToBase(classes, navigations);
        // An interface's reference a base class has already (the base takes on the interface too).
        associations.RemoveAll(a => a.Target.Property == "" && BasesOf(classes[a.Source.Class], classes)
            .Any(b => associations.Any(x => x.Source.Class == b.FullName && x.Source.Property == a.Source.Property)));

        var classList = classes.Values.ToList();
        var mergedUi = UiMerger.Merge(ui ?? [], classList, associations, viewModels.Values.ToList());
        return new MergedModel
        {
            Layers = order.Select(l => l.Name).ToList(),
            LayerNamespaces = order.ToDictionary(l => l.Name, l => l.Namespace),
            Namespace = order[^1].Namespace,
            Interfaces = interfaces.Values.ToList(),
            Classes = classList,
            ViewModels = viewModels.Values.ToList(),
            Associations = associations,
            Ui = mergedUi,
            Knowns = KnownMerger.Merge(mergedUi, classes, associations),
        };
    }

    private static ModelViewModel ViewModel(string layer, int cid, ViewModelDefinition v, string ns, Dictionary<string, ModelClass> classes)
    {
        var result = new ModelViewModel(layer, cid, v, ns);
        var names = new HashSet<string>();
        foreach (var name in v.Properties.Select(p => p.Name).Concat(v.References.Select(r => r.Name)))
        {
            Require(name != "", $"View model '{v.Name}': a property or reference has no name.");
            Require(names.Add(name), $"View model '{v.Name}' has two members '{name}'.");
        }
        foreach (var r in v.References)
            result.ReferenceTargets[r.Name] = Find(classes, r.Class, "class", $"View model '{v.Name}' references", ns).FullName;

        var byNames = new HashSet<string>();
        var byTypes = new HashSet<string>();
        foreach (var c in v.Constructors)
        {
            var at = $"View model '{v.Name}', constructor ({string.Join(", ", c.Parameters.Select(p => p.Name))})";
            foreach (var p in c.Parameters)
            {
                Require(ParameterName().IsMatch(p.Name) && !Keywords.Contains(p.Name), $"{at}: '{p.Name}' is no name for a parameter (letters, digits, _; no word of C#).");
                Require(c.Parameters.Count(x => x.Name == p.Name) == 1, $"{at} has two parameters '{p.Name}'.");
                Require((p.Type == null) != (p.Class == null), $"{at}: parameter '{p.Name}' needs either a type or a class.");
                if (p.Class != null)
                    result.ParameterClasses[p.Class] = Find(classes, p.Class, "class", $"{at} takes", ns).FullName;
            }
            foreach (var (name, value) in c.Values)
            {
                Require(names.Contains(name), $"{at} sets '{name}', which is no property or reference of it.");
                Require(!string.IsNullOrWhiteSpace(value), $"{at}: '{name}' has no value.");
            }
            Require(byNames.Add(string.Join(",", c.Parameters.Select(p => p.Name).Order(StringComparer.Ordinal))), $"{at} is there twice; a workflow tells constructors apart by the names of their parameters.");
            Require(byTypes.Add(string.Join(",", c.Parameters.Select(p => p.Class != null ? result.ParameterClasses[p.Class] : $"{p.Type}"))), $"{at}: another constructor takes the same types, C# cannot tell them apart.");
        }
        return result;
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ParameterName();

    private static readonly HashSet<string> Keywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out",
        "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while",
    ];

    public static string FullName(string ns, string name) => ns == "" ? name : $"{ns}.{name}";

    /// <summary>
    /// A class or interface by its full name, else by its plain name: in <paramref name="ns"/> if there is one, else
    /// while the plain name is unique.
    /// </summary>
    public static T Find<T>(IReadOnlyDictionary<string, T> types, string name, string what, string where, string? ns = null)
    {
        if (types.TryGetValue(name, out var exact) || (ns != null && types.TryGetValue(FullName(ns, name), out exact)))
            return exact;
        var matches = name.Contains('.') ? [] : types.Where(t => t.Key.EndsWith("." + name, StringComparison.Ordinal)).ToList();
        Require(matches.Count > 0, $"{where} unknown {what} '{name}'.");
        Require(matches.Count == 1,
            $"{where} {what} '{name}', which is ambiguous ({string.Join(", ", matches.Select(m => m.Key))}); use the full name.");
        return matches[0].Value;
    }

    private static LayerDefinition Combine(LayerDefinition a, LayerDefinition b)
    {
        Require(a.Namespace == "" || b.Namespace == "" || a.Namespace == b.Namespace,
            $"Layer '{a.Name}': its files declare different namespaces.");
        Require(a.CidPrefix == 0 || b.CidPrefix == 0 || a.CidPrefix == b.CidPrefix,
            $"Layer '{a.Name}': its files declare different cidPrefixes.");
        return new LayerDefinition
        {
            Name = a.Name,
            Namespace = a.Namespace != "" ? a.Namespace : b.Namespace,
            CidPrefix = a.CidPrefix != 0 ? a.CidPrefix : b.CidPrefix,
            DependsOn = [.. a.DependsOn.Union(b.DependsOn)],
            Interfaces = [.. a.Interfaces, .. b.Interfaces],
            Classes = [.. a.Classes, .. b.Classes],
            ViewModels = [.. a.ViewModels, .. b.ViewModels],
            Extensions = [.. a.Extensions, .. b.Extensions],
            Associations = [.. a.Associations, .. b.Associations],
        };
    }

    private static void AddInDependencyOrder(string name, Dictionary<string, LayerDefinition> byName,
        List<LayerDefinition> order, HashSet<string> visiting)
    {
        Require(byName.TryGetValue(name, out var layer), $"Layer '{name}' is not available.");
        if (order.Contains(layer!)) return;
        Require(visiting.Add(name), $"Layer '{name}' depends on itself.");
        foreach (var dependency in layer!.DependsOn)
            AddInDependencyOrder(dependency, byName, order, visiting);
        visiting.Remove(name);
        order.Add(layer);
    }

    /// <summary>Validates a class, interface or view model and returns its full cid (layer prefix in the upper bits).</summary>
    private static int AddType(LayerDefinition layer, int cid, string name, string fullName, Dictionary<int, string> layerCids,
        Dictionary<string, ModelClass> classes, Dictionary<string, ModelInterface> interfaces, Dictionary<string, ModelViewModel> viewModels)
    {
        Require(name != "", $"Layer '{layer.Name}': a class, interface or view model has no name.");
        Require(cid is > 0 and <= LayerDefinition.MaxCid, $"'{name}' needs a cid between 1 and {LayerDefinition.MaxCid}.");
        Require(!classes.ContainsKey(fullName) && !interfaces.ContainsKey(fullName) && !viewModels.ContainsKey(fullName), $"'{fullName}' is defined twice.");
        Require(layerCids.TryAdd(cid, name), $"Cid {cid} of '{name}' is already used by '{layerCids[cid]}'.");
        return LayerDefinition.FullCid(layer.CidPrefix, cid);
    }

    private static void CheckProperties(string owner, string layer, List<PropertyDefinition> properties)
    {
        var ids = new HashSet<int>();
        foreach (var p in properties)
        {
            Require(p.Name != "", $"'{owner}': a property from layer '{layer}' has no name.");
            Require(p.Id > 0, $"Property '{owner}.{p.Name}' has no id.");
            Require(ids.Add(p.Id), $"'{owner}': property id {p.Id} is used twice in layer '{layer}'.");
        }
    }

    private static void Extend(ModelClass c, string layer, List<PropertyDefinition> properties, List<string> interfaceNames,
        Dictionary<string, ModelInterface> interfaces, Dictionary<string, HashSet<string>> navigations, List<ModelAssociation> associations,
        string ns)
    {
        CheckProperties(c.Name, layer, properties);
        // Ids of this layer's earlier declarations on the same class (class body or another extension).
        foreach (var p in properties)
            Require(!c.Properties.Any(x => x.Layer == layer && x.Interface == null && x.Definition.Id == p.Id),
                $"'{c.Name}': property id {p.Id} is used twice in layer '{layer}'.");

        foreach (var p in properties)
            AddProperty(c, new ModelProperty(layer, null, p), navigations);

        foreach (var name in interfaceNames)
        {
            var i = Find(interfaces, name, "interface", $"'{c.Name}' uses", ns);
            if (c.Interfaces.Contains(i.FullName)) continue;
            c.Interfaces.Add(i.FullName);
            foreach (var p in i.Definition.Properties)
                AddProperty(c, new ModelProperty(i.Layer, i.FullName, p), navigations);
            foreach (var r in i.Definition.References)
            {
                Require(!c.Properties.Any(p => p.Definition.Name == r.Name) && navigations[c.FullName].Add(r.Name),
                    $"Class '{c.Name}' already has a member '{r.Name}'.");
                associations.Add(new ModelAssociation(i.Layer, r.Id,
                    new ModelAssociationEnd(c.FullName, r.Name, r.Required ? Multiplicity.One : Multiplicity.ZeroOrOne),
                    new ModelAssociationEnd(i.ReferenceTargets[r.Name], "", Multiplicity.Many), i.FullName));
            }
        }
    }

    /// <summary>
    /// Adds a property; a property with the same name is merged: an exact duplicate is dropped and a text property
    /// keeps the longer maxLength. The first declaration keeps its identity.
    /// </summary>
    private static void AddProperty(ModelClass c, ModelProperty p, Dictionary<string, HashSet<string>> navigations)
    {
        var name = p.Definition.Name;
        Require(!navigations[c.FullName].Contains(name), $"Class '{c.Name}' already has a member '{name}'.");
        var index = c.Properties.FindIndex(x => x.Definition.Name == name);
        if (index < 0)
        {
            c.Properties.Add(p);
            return;
        }

        var existing = c.Properties[index].Definition;
        var maxLength = existing.MaxLength is null || p.Definition.MaxLength is null
            ? null
            : (int?)Math.Max(existing.MaxLength.Value, p.Definition.MaxLength.Value);
        var isText = existing.Type is PropertyType.String or PropertyType.LocalizedString;
        var widened = existing with { MaxLength = maxLength };
        Require(widened == p.Definition with { Id = existing.Id, MaxLength = maxLength }
                && (isText || existing.MaxLength == p.Definition.MaxLength),
            $"Class '{c.Name}': property '{name}' is declared again with a different definition " +
            "(only exact duplicates or a different maxLength on text properties are allowed).");
        c.Properties[index] = c.Properties[index] with { Definition = widened };
    }

    /// <summary>A property a derived class declares again is merged into the nearest base class that has it.</summary>
    private static void MoveRedeclaredPropertiesToBase(Dictionary<string, ModelClass> classes,
        Dictionary<string, HashSet<string>> navigations)
    {
        foreach (var c in classes.Values)
            foreach (var p in c.Properties.ToList())
                for (var b = c.Base; b != null; b = classes[b].Base)
                {
                    var name = p.Definition.Name;
                    if (!classes[b].Properties.Any(x => x.Definition.Name == name) && !navigations[b].Contains(name))
                        continue;
                    AddProperty(classes[b], p, navigations);
                    c.Properties.Remove(p);
                    break;
                }
    }

    private static ModelAssociationEnd ToEnd(AssociationEndDefinition end, int id, LayerDefinition layer,
        Dictionary<string, ModelClass> classes, Dictionary<string, HashSet<string>> navigations)
    {
        var c = Find(classes, end.Class, "class", $"Layer '{layer.Name}': association {id} references", layer.Namespace);
        Require(end.Property != "",
            $"Layer '{layer.Name}': association {id} needs a navigation property on both sides ('{end.Class}' has none).");
        Require(!c.Properties.Any(p => p.Definition.Name == end.Property) && navigations[c.FullName].Add(end.Property),
            $"Class '{c.Name}' already has a member '{end.Property}'.");
        var multiplicity = end.Multiplicity switch
        {
            "0..1" => Multiplicity.ZeroOrOne,
            "1" => Multiplicity.One,
            "*" => Multiplicity.Many,
            _ => throw new ModelDefinitionException(
                $"Layer '{layer.Name}': association {id} has invalid multiplicity '{end.Multiplicity}' (use 0..1, 1 or *)."),
        };
        return new ModelAssociationEnd(c.FullName, end.Property, multiplicity);
    }

    private static IEnumerable<ModelClass> BasesOf(ModelClass c, Dictionary<string, ModelClass> classes)
    {
        for (var b = c.Base; b != null; b = classes[b].Base)
            yield return classes[b];
    }

    private static void CheckBase(ModelClass c, Dictionary<string, ModelClass> classes)
    {
        var seen = new HashSet<string> { c.FullName };
        var root = c;
        for (var b = c.Base; b != null; b = classes[b].Base)
        {
            Require(seen.Add(b), $"Class '{c.Name}' inherits from itself.");
            root = classes[b];
        }

        Require(c == root || c.Definition.Mapping == null,
            $"Class '{c.Name}' sets a mapping, but only the root class '{root.Name}' of its hierarchy may.");
        c.Mapping = root.Definition.Mapping ?? "TPT";
        Require(c.Mapping is "TPT" or "TPH", $"Class '{c.Name}' has unknown mapping '{c.Mapping}' (use TPT or TPH).");
    }

    /// <summary>
    /// Every class with a table of its own (all classes with TPT, the root with TPH) needs a distinct table name: the
    /// last part of its namespace and its name, e.g. Sample.Org.Person -> OrgPerson.
    /// </summary>
    private static void CheckTables(IEnumerable<ModelClass> classes)
    {
        var tables = new Dictionary<string, string>();
        foreach (var c in classes.Where(c => c.Mapping == "TPT" || c.Base == null))
            Require(tables.TryAdd(c.TableName, c.FullName),
                $"Classes '{tables.GetValueOrDefault(c.TableName)}' and '{c.FullName}' would both use table '{c.TableName}'; rename one or move it to another namespace.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }
}
