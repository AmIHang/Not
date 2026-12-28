namespace Not.Schema;

/// <summary>The merged model of a top layer and all layers below it.</summary>
public class MergedModel
{
    public required IReadOnlyList<string> Layers { get; init; }
    /// <summary>Namespace of each layer, by name (the generated &lt;Layer&gt;Layer class is in it).</summary>
    public required IReadOnlyDictionary<string, string> LayerNamespaces { get; init; }
    /// <summary>Namespace of the top layer.</summary>
    public required string Namespace { get; init; }
    public required IReadOnlyList<ModelInterface> Interfaces { get; init; }
    public required IReadOnlyList<ModelClass> Classes { get; init; }
    public required IReadOnlyList<ModelViewModel> ViewModels { get; init; }
    public required IReadOnlyList<ModelAssociation> Associations { get; init; }
    /// <summary>UI of all layers merged, with an entry (defaults filled in) for every class and view model.</summary>
    public required UiDefinition Ui { get; init; }

    /// <summary>A class by its full name, or by its plain name while that is unique.</summary>
    public ModelClass GetClass(string name) => ModelMerger.Find(Classes.ToDictionary(c => c.FullName), name, "class", "The model has no");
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
    public string FullName => ModelMerger.FullName(Namespace, Name);
    /// <summary>Full name of the base class, if any.</summary>
    public string? Base { get; internal set; }
    /// <summary>The declared table, else the last part of the namespace and the name (Not.Modules.Org.Person -> OrgPerson).</summary>
    public string TableName => Definition.Table ?? Namespace[(Namespace.LastIndexOf('.') + 1)..] + Name;
    /// <summary>Mapping strategy of the class hierarchy ("TPT" or "TPH"), taken from the root class.</summary>
    public string Mapping { get; internal set; } = "";
    /// <summary>Full names of the interfaces.</summary>
    public List<string> Interfaces { get; } = [];
    /// <summary>Own, extension and interface properties in layer order. Inherited ones live on the base class.</summary>
    public List<ModelProperty> Properties { get; } = [];
}

/// <summary>Cid is the full cid including the layer prefix.</summary>
public record ModelInterface(string Layer, int Cid, InterfaceDefinition Definition, string Namespace)
{
    public string FullName => ModelMerger.FullName(Namespace, Definition.Name);
    /// <summary>Full name of the class each of <see cref="InterfaceDefinition.References"/> points to, by reference name.</summary>
    public Dictionary<string, string> ReferenceTargets { get; } = [];
}

/// <summary>A view model: no class of the database, only what a dialog edits. Cid is the full cid including the layer prefix.</summary>
public record ModelViewModel(string Layer, int Cid, ViewModelDefinition Definition, string Namespace)
{
    public string Name => Definition.Name;
    public string FullName => ModelMerger.FullName(Namespace, Name);
    /// <summary>Full name of the class each of <see cref="ViewModelDefinition.References"/> points to, by reference name.</summary>
    public Dictionary<string, string> ReferenceTargets { get; } = [];
    /// <summary>Full name of each class the constructors' parameters name, by the name as written.</summary>
    public Dictionary<string, string> ParameterClasses { get; } = [];
}

/// <summary>
/// A property and where it was declared; (Layer, Interface, Definition.Id) is its stable identity.
/// Interface is null for properties declared on a class or in an extension.
/// </summary>
public record ModelProperty(string Layer, string? Interface, PropertyDefinition Definition);

/// <summary>(Layer, Id) is its stable identity; for a reference of an interface (Interface, Id).</summary>
public record ModelAssociation(string Layer, int Id, ModelAssociationEnd Source, ModelAssociationEnd Target, string? Interface = null);

/// <summary>Class is the full name of the class. Property is "" on the target of an interface's reference: it has no collection.</summary>
public record ModelAssociationEnd(string Class, string Property, Multiplicity Multiplicity);

public enum Multiplicity { ZeroOrOne, One, Many }
