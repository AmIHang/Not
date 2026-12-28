namespace Not.Schema;

/// <summary>
/// One model layer as written in its YAML file. A layer sees everything from the layers it depends on
/// and may add classes, add properties to lower classes and add associations (also to lower classes).
/// </summary>
public class LayerDefinition
{
    public const int MaxCidPrefix = short.MaxValue;
    public const int MaxCid = ushort.MaxValue;

    public string Name { get; set; } = "";
    public string Namespace { get; set; } = "";

    /// <summary>
    /// Upper bits of every cid this layer declares, unique among all layers; required once the layer declares types.
    /// Pick a random one for a new layer so independently built layers do not collide.
    /// </summary>
    public int CidPrefix { get; set; }

    public List<string> DependsOn { get; set; } = [];
    public List<InterfaceDefinition> Interfaces { get; set; } = [];
    public List<ClassDefinition> Classes { get; set; } = [];
    public List<ViewModelDefinition> ViewModels { get; set; } = [];
    public List<ExtensionDefinition> Extensions { get; set; } = [];
    public List<AssociationDefinition> Associations { get; set; } = [];

    /// <summary>15 bit prefix and 16 bit local cid, so the result stays a positive int.</summary>
    public static int FullCid(int cidPrefix, int cid) => (cidPrefix << 16) | cid;
}

public class ClassDefinition
{
    /// <summary>Class id within the layer (1..65535); the full cid adds the layer's cidPrefix.</summary>
    public int Cid { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Defaults to the layer's namespace.</summary>
    public string? Namespace { get; set; }
    public string? Base { get; set; }
    /// <summary>"TPT" (default) or "TPH"; only on root classes, derived classes use their root's mapping.</summary>
    public string? Mapping { get; set; }
    /// <summary>Table of the class; default: the last part of its namespace and its name (Not.Modules.Org.Person -> OrgPerson).</summary>
    public string? Table { get; set; }
    public List<string> Interfaces { get; set; } = [];
    public List<PropertyDefinition> Properties { get; set; } = [];
}

/// <summary>A set of properties any class can take on, also a class from a lower layer (via an extension).</summary>
public class InterfaceDefinition
{
    /// <summary>Shares the id space with classes, see <see cref="ClassDefinition.Cid"/>.</summary>
    public int Cid { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Defaults to the layer's namespace.</summary>
    public string? Namespace { get; set; }
    /// <summary>
    /// The interface exists in code (e.g. of the framework, as Not.Core.Model.IKnown): the generator does not write
    /// it, the classes only implement it; its properties here must match it.
    /// </summary>
    public bool External { get; set; }
    public List<PropertyDefinition> Properties { get; set; } = [];
    /// <summary>References every implementing class gets; the target has no collection of them.</summary>
    public List<InterfaceReferenceDefinition> References { get; set; } = [];
}

/// <summary>
/// What a dialog of a workflow edits that is no entity: it has no table and nobody saves it. It may refer to entities;
/// an entity never refers to it.
/// </summary>
public class ViewModelDefinition
{
    /// <summary>Shares the id space with classes and interfaces, see <see cref="ClassDefinition.Cid"/>.</summary>
    public int Cid { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Defaults to the layer's namespace.</summary>
    public string? Namespace { get; set; }
    public List<ValuePropertyDefinition> Properties { get; set; } = [];
    public List<ViewModelReferenceDefinition> References { get; set; } = [];
    /// <summary>
    /// How a workflow can create it, told apart by the names of their parameters; the one without parameters is always
    /// there. Constructors that need more than values are written in C#.
    /// </summary>
    public List<ConstructorDefinition> Constructors { get; set; } = [];
}

/// <summary>A constructor of a view model: what it takes, and what the view model starts with.</summary>
public class ConstructorDefinition
{
    public List<ParameterDefinition> Parameters { get; set; } = [];
    /// <summary>By property or reference, the C# expression it starts with, e.g. company.City; the others stay empty.</summary>
    public Dictionary<string, string> Values { get; set; } = [];
}

/// <summary>A parameter of a constructor: a value (<see cref="Type"/>) or an entity (<see cref="Class"/>).</summary>
public class ParameterDefinition
{
    public string Name { get; set; } = "";
    public PropertyType? Type { get; set; }
    /// <summary>The class of the entity, as the view model's layer sees it.</summary>
    public string? Class { get; set; }
}

/// <summary>A reference of a view model to an entity.</summary>
public class ViewModelReferenceDefinition
{
    public string Name { get; set; } = "";
    /// <summary>The class it points to, as the view model's layer sees it.</summary>
    public string Class { get; set; } = "";
    public bool Required { get; set; }
}

/// <summary>A reference of an interface, e.g. Tenant of ITenantObject.</summary>
public class InterfaceReferenceDefinition
{
    /// <summary>Unique among the interface's references; with the layer and interface its stable identity.</summary>
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The class it points to, as the interface's layer sees it.</summary>
    public string Class { get; set; } = "";
    public bool Required { get; set; }
}

/// <summary>A property that is no column, so it needs no id (of a view model).</summary>
public record ValuePropertyDefinition
{
    public string Name { get; set; } = "";
    public PropertyType Type { get; set; }
    public bool Required { get; set; }
    public int? MaxLength { get; set; }
    public int? Precision { get; set; }
    public int? Scale { get; set; }
}

public record PropertyDefinition : ValuePropertyDefinition
{
    /// <summary>Property id, unique per class within the declaring layer. Stays stable on rename.</summary>
    public int Id { get; set; }
}

/// <summary>Adds properties and interfaces to a class declared in a lower layer.</summary>
public class ExtensionDefinition
{
    public string Class { get; set; } = "";
    public List<string> Interfaces { get; set; } = [];
    public List<PropertyDefinition> Properties { get; set; } = [];
}

public class AssociationDefinition
{
    /// <summary>Association id, unique within the declaring layer.</summary>
    public int Id { get; set; }
    public AssociationEndDefinition Source { get; set; } = new();
    public AssociationEndDefinition Target { get; set; } = new();
}

public class AssociationEndDefinition
{
    public string Class { get; set; } = "";
    /// <summary>Navigation property on this class; required on both ends.</summary>
    public string Property { get; set; } = "";
    /// <summary>"0..1", "1" or "*": how many of the other side this property holds.</summary>
    public string Multiplicity { get; set; } = "0..1";
}

public enum PropertyType
{
    String, LocalizedString, Bool, Byte, Char, Short, Int, Long, Float, Double, Decimal, DateTime, Guid
}
