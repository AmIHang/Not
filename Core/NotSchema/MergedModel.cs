namespace Not.Schema;

/// <summary>The merged model of a top layer and all layers below it.</summary>
public class MergedModel
{
    public required IReadOnlyList<string> Layers { get; init; }
    /// <summary>Namespace of the top layer.</summary>
    public required string Namespace { get; init; }
    public required IReadOnlyList<ModelInterface> Interfaces { get; init; }
    public required IReadOnlyList<ModelClass> Classes { get; init; }
    public required IReadOnlyList<ModelAssociation> Associations { get; init; }
    /// <summary>UI of all layers merged, with an entry (defaults filled in) for every class.</summary>
    public required UiDefinition Ui { get; init; }

    public ModelClass GetClass(string name) => Classes.Single(c => c.Name == name);
}

public class ModelClass(string layer, int cid, ClassDefinition definition, string ns)
{
    /// <summary>Layer that declares the class.</summary>
    public string Layer { get; } = layer;
    public ClassDefinition Definition { get; } = definition;
    /// <summary>Full cid including the layer prefix.</summary>
    public int Cid { get; } = cid;
    public string Name => Definition.Name;
    public string Namespace { get; } = ns;
    /// <summary>Mapping strategy of the class hierarchy ("TPT" or "TPH"), taken from the root class.</summary>
    public string Mapping { get; internal set; } = "";
    public List<string> Interfaces { get; } = [];
    /// <summary>Own, extension and interface properties in layer order. Inherited ones live on the base class.</summary>
    public List<ModelProperty> Properties { get; } = [];
}

/// <summary>Cid is the full cid including the layer prefix.</summary>
public record ModelInterface(string Layer, int Cid, InterfaceDefinition Definition, string Namespace);

/// <summary>
/// A property and where it was declared; (Layer, Interface, Definition.Id) is its stable identity.
/// Interface is null for properties declared on a class or in an extension.
/// </summary>
public record ModelProperty(string Layer, string? Interface, PropertyDefinition Definition);

public record ModelAssociation(string Layer, int Id, ModelAssociationEnd Source, ModelAssociationEnd Target);

public record ModelAssociationEnd(string Class, string Property, Multiplicity Multiplicity);

public enum Multiplicity { ZeroOrOne, One, Many }
