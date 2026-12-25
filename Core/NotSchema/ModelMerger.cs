namespace Not.Schema;

public static class ModelMerger
{
    /// <summary>
    /// Merges <paramref name="top"/> and all layers it depends on (transitively) into one model.
    /// A layer may be split over several files; files with the same layer name are combined. <paramref name="ui"/>
    /// are the UI files in their configured load order.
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

        // shortcut: classes and interfaces are referenced by plain name, so names must be unique across all layers; switch to qualified names once modules collide
        var classes = new Dictionary<string, ModelClass>();
        var interfaces = new Dictionary<string, ModelInterface>();
        var prefixes = new Dictionary<int, string>();
        var navigations = new Dictionary<string, HashSet<string>>();
        var associations = new List<ModelAssociation>();

        foreach (var layer in order)
        {
            if (layer.Interfaces.Count > 0 || layer.Classes.Count > 0)
            {
                Require(layer.CidPrefix is > 0 and <= LayerDefinition.MaxCidPrefix,
                    $"Layer '{layer.Name}' declares types and needs a cidPrefix between 1 and {LayerDefinition.MaxCidPrefix}.");
                Require(prefixes.TryAdd(layer.CidPrefix, layer.Name),
                    $"Layer '{layer.Name}' uses cidPrefix {layer.CidPrefix}, which is already used by layer '{prefixes[layer.CidPrefix]}'.");
            }

            var cids = new Dictionary<int, string>();
            foreach (var i in layer.Interfaces)
            {
                var cid = AddType(layer, i.Cid, i.Name, cids, classes, interfaces);
                interfaces[i.Name] = new ModelInterface(layer.Name, cid, i, i.Namespace ?? layer.Namespace);
                CheckProperties(i.Name, layer.Name, i.Properties);
            }

            foreach (var c in layer.Classes)
            {
                var cid = AddType(layer, c.Cid, c.Name, cids, classes, interfaces);
                classes[c.Name] = new ModelClass(layer.Name, cid, c, c.Namespace ?? layer.Namespace);
                navigations[c.Name] = [];
            }

            foreach (var c in layer.Classes)
                Extend(classes[c.Name], layer.Name, c.Properties, c.Interfaces, interfaces, navigations);

            foreach (var e in layer.Extensions)
            {
                Require(classes.ContainsKey(e.Class), $"Layer '{layer.Name}' extends unknown class '{e.Class}'.");
                Extend(classes[e.Class], layer.Name, e.Properties, e.Interfaces, interfaces, navigations);
            }

            var associationIds = new HashSet<int>();
            foreach (var a in layer.Associations)
            {
                Require(a.Id > 0, $"Layer '{layer.Name}': an association has no id.");
                Require(associationIds.Add(a.Id), $"Layer '{layer.Name}': association id {a.Id} is used twice.");
                var source = ToEnd(a.Source, a.Id, layer.Name, classes, navigations);
                var target = ToEnd(a.Target, a.Id, layer.Name, classes, navigations);
                Require(source.Multiplicity != Multiplicity.Many || target.Multiplicity != Multiplicity.Many,
                    $"Layer '{layer.Name}': association {a.Id} is many-to-many, which is not supported.");
                associations.Add(new ModelAssociation(layer.Name, a.Id, source, target));
            }
        }

        foreach (var c in classes.Values)
            CheckBase(c, classes);
        MoveRedeclaredPropertiesToBase(classes, navigations);

        var classList = classes.Values.ToList();
        return new MergedModel
        {
            Layers = order.Select(l => l.Name).ToList(),
            Namespace = order[^1].Namespace,
            Interfaces = interfaces.Values.ToList(),
            Classes = classList,
            Associations = associations,
            Ui = UiMerger.Merge(ui ?? [], classList, associations),
        };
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

    /// <summary>Validates a class or interface and returns its full cid (layer prefix in the upper bits).</summary>
    private static int AddType(LayerDefinition layer, int cid, string name, Dictionary<int, string> layerCids,
        Dictionary<string, ModelClass> classes, Dictionary<string, ModelInterface> interfaces)
    {
        Require(name != "", $"Layer '{layer.Name}': a class or interface has no name.");
        Require(cid is > 0 and <= LayerDefinition.MaxCid, $"'{name}' needs a cid between 1 and {LayerDefinition.MaxCid}.");
        Require(!classes.ContainsKey(name) && !interfaces.ContainsKey(name), $"'{name}' is defined twice.");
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
        Dictionary<string, ModelInterface> interfaces, Dictionary<string, HashSet<string>> navigations)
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
            Require(interfaces.TryGetValue(name, out var i), $"'{c.Name}' uses unknown interface '{name}'.");
            if (c.Interfaces.Contains(name)) continue;
            c.Interfaces.Add(name);
            foreach (var p in i!.Definition.Properties)
                AddProperty(c, new ModelProperty(i.Layer, name, p), navigations);
        }
    }

    /// <summary>
    /// Adds a property; a property with the same name is merged: an exact duplicate is dropped and a text property
    /// keeps the longer maxLength. The first declaration keeps its identity.
    /// </summary>
    private static void AddProperty(ModelClass c, ModelProperty p, Dictionary<string, HashSet<string>> navigations)
    {
        var name = p.Definition.Name;
        Require(!navigations[c.Name].Contains(name), $"Class '{c.Name}' already has a member '{name}'.");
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
                for (var b = c.Definition.Base; b != null; b = classes[b].Definition.Base)
                {
                    var name = p.Definition.Name;
                    if (!classes[b].Properties.Any(x => x.Definition.Name == name) && !navigations[b].Contains(name))
                        continue;
                    AddProperty(classes[b], p, navigations);
                    c.Properties.Remove(p);
                    break;
                }
    }

    private static ModelAssociationEnd ToEnd(AssociationEndDefinition end, int id, string layer,
        Dictionary<string, ModelClass> classes, Dictionary<string, HashSet<string>> navigations)
    {
        Require(classes.TryGetValue(end.Class, out var c), $"Layer '{layer}': association {id} references unknown class '{end.Class}'.");
        Require(end.Property != "",
            $"Layer '{layer}': association {id} needs a navigation property on both sides ('{end.Class}' has none).");
        Require(!c!.Properties.Any(p => p.Definition.Name == end.Property) && navigations[end.Class].Add(end.Property),
            $"Class '{end.Class}' already has a member '{end.Property}'.");
        var multiplicity = end.Multiplicity switch
        {
            "0..1" => Multiplicity.ZeroOrOne,
            "1" => Multiplicity.One,
            "*" => Multiplicity.Many,
            _ => throw new ModelDefinitionException(
                $"Layer '{layer}': association {id} has invalid multiplicity '{end.Multiplicity}' (use 0..1, 1 or *)."),
        };
        return new ModelAssociationEnd(end.Class, end.Property, multiplicity);
    }

    private static void CheckBase(ModelClass c, Dictionary<string, ModelClass> classes)
    {
        var seen = new HashSet<string> { c.Name };
        var root = c;
        for (var b = c.Definition.Base; b != null; b = classes[b].Definition.Base)
        {
            Require(classes.ContainsKey(b), $"Class '{c.Name}' has unknown base class '{b}'.");
            Require(seen.Add(b), $"Class '{c.Name}' inherits from itself.");
            root = classes[b];
        }

        Require(c == root || c.Definition.Mapping == null,
            $"Class '{c.Name}' sets a mapping, but only the root class '{root.Name}' of its hierarchy may.");
        c.Mapping = root.Definition.Mapping ?? "TPT";
        Require(c.Mapping is "TPT" or "TPH", $"Class '{c.Name}' has unknown mapping '{c.Mapping}' (use TPT or TPH).");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }
}
