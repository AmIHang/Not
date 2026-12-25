using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace Not.Schema;

/// <summary>
/// A UI file: per package (namespace), or by full name under <c>entities</c>, how entities look in lists, forms,
/// lookups and menus. Global things, such as
/// the main menu, belong to the entity <c>System.Object</c>, which every entity derives from.
/// <para>
/// Layering: UI files are loaded in the configured order, and each overlays what the files before it declared. Styles and texts are overlaid key by key (texts
/// per culture), features feature by feature. Lists and forms are replaced as a whole by a declaration with the same
/// name; lookups too, unless they set <c>overlay: true</c>. Menus are merged by name unless they set
/// <c>merge: false</c>. A derived entity starts from its base entity's features, lists, forms, lookups and menus.
/// </para>
/// <para>
/// Texts (style keys such as <c>title</c> and <c>description</c>, and <c>texts</c>) are a plain text, a map from
/// culture to text ("" being the fallback), or a reference <c>{ ref: ... }</c>: "Feature" (title of a feature of the
/// same entity), "Entity.Feature" or "Entity/Text" (a named text), the entity optionally with its namespace.
/// </para>
/// <para>
/// Every element has a <c>style</c>: well-known keys the server reads (see <see cref="UiStyles"/>) and any other
/// keys, passed to the client unchanged, so controls (also custom ones) can read their own settings.
/// </para>
/// </summary>
public class UiDefinition
{
    /// <summary>Entities by namespace.</summary>
    public Dictionary<string, UiPackageDefinition> Packages { get; set; } = [];
    /// <summary>Entities by full name (e.g. System.DateTime), a shorter way than a package of their own; merged into <see cref="Packages"/>.</summary>
    [JsonIgnore] public Dictionary<string, UiEntityDefinition> Entities { get; set; } = [];

    public IEnumerable<UiEntityDefinition> AllEntities() => Packages.Values.SelectMany(p => p.Entities.Values);
}

/// <summary>Names the server falls back to when a request names no list, form or lookup.</summary>
public static class UiNames
{
    /// <summary>The entity every entity derives from: global menus and texts live here.</summary>
    public const string RootPackage = "System";
    public const string RootEntity = "Object";
    public const string MainMenu = "main";
    public const string CompleteList = "complete";
    /// <summary>The list a lookup shows its choices with, unless its style names another.</summary>
    public const string ShortList = "short";
    public const string DefaultForm = "default";
    public const string DefaultLookup = "default";
    /// <summary>Named text of an entity with its plural title.</summary>
    public const string Plural = "Plural";

    /// <summary>An orderBy entry: "Name" or "Name desc".</summary>
    public static (string Field, bool Descending) ParseOrder(string entry)
    {
        var parts = entry.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts is [var field, "desc"] ? (field, true) : (entry.Trim(), false);
    }
}

/// <summary>Style keys the server reads; all others only go to the client.</summary>
public static class UiStyles
{
    /// <summary>Text keys: resolved for the current culture before they go to the client.</summary>
    public const string Title = "title";
    public const string Description = "description";
    /// <summary>Entity: the feature that represents an object (its display text).</summary>
    public const string Text = "text";
    /// <summary>Feature: value of a new object, in JSON notation for the property type (e.g. 5, true, "text").</summary>
    public const string InitialValue = "initial-value";
    /// <summary>Feature: required in forms, in addition to what the model requires.</summary>
    public const string Mandatory = "mandatory";
    /// <summary>Feature: display format, e.g. "0.00" or "dd.MM.yyyy".</summary>
    public const string Format = "format";
    /// <summary>
    /// Control that shows a value; set on an entity (for every feature of its type, e.g. System.DateTime), a feature,
    /// a column or where a form places a feature. The nearest one wins.
    /// </summary>
    public const string ControlSource = "control-source";
    /// <summary>Lookup, reference feature or menu command: the list that shows the objects.</summary>
    public const string List = "list";
    /// <summary>Menu command: the form a new object is edited in.</summary>
    public const string FormName = "form-name";
    /// <summary>Menu command: the lookup that filters a list.</summary>
    public const string Lookup = "lookup";
    /// <summary>List or column: false forbids sorting by the client.</summary>
    public const string Sortable = "sortable";
    /// <summary>List: rows per page.</summary>
    public const string PageLength = "list-page-length";
    /// <summary>Custom feature or its placement: false computes it once, when the form shows it, not again on every change.</summary>
    public const string AutoUpdate = "auto-update";

    public static readonly string[] TextKeys = [Title, Description, "sub-title"];
}

public class UiPackageDefinition
{
    /// <summary>Entities by class name; the class must live in the package's namespace.</summary>
    public Dictionary<string, UiEntityDefinition> Entities { get; set; } = [];
}

// ── Entities ──────────────────────────────────────────────────────────────────

public class UiEntityDefinition
{
    /// <summary>Class name; set when merging.</summary>
    [YamlIgnore] public string Name { get; set; } = "";
    /// <summary>Namespace (package); set when merging.</summary>
    [YamlIgnore] public string Package { get; set; } = "";
    public Dictionary<string, object?> Style { get; set; } = [];
    /// <summary>Named texts, e.g. "Plural" or messages of actions.</summary>
    public Dictionary<string, object?> Texts { get; set; } = [];
    /// <summary>How each property or reference looks and behaves wherever it is placed, by name.</summary>
    public Dictionary<string, UiFeatureDefinition> Features { get; set; } = [];
    public Dictionary<string, UiListDefinition> Lists { get; set; } = [];
    public Dictionary<string, UiFormDefinition> Forms { get; set; } = [];
    public Dictionary<string, UiLookupDefinition> Lookups { get; set; } = [];
    /// <summary>Menus of the entity by name; a request for an entity's menu falls back to its base entities, up to System.Object.</summary>
    public Dictionary<string, UiMenuDefinition> Menus { get; set; } = [];
    /// <summary>Features computed by an expression on the object, by name; shown like properties, never edited.</summary>
    public Dictionary<string, UiCustomFeature> CustomFeatures { get; set; } = [];

    [YamlIgnore, JsonIgnore] public string FullName => Package == "" ? Name : $"{Package}.{Name}";
}

/// <summary>
/// The look and behavior of one property or reference; also a feature's settings where a form places it.
/// </summary>
public class UiFeatureDefinition
{
    /// <summary>Control the client uses: "text", "label", "dropdown", "lookup", "link", "tel", ... or a custom control.</summary>
    public string? Gui { get; set; }
    /// <summary>"none": never editable; "add": editable only while the object is new.</summary>
    public string? Edit { get; set; }
    /// <summary>An expression on the object: the feature is editable only while it is true.</summary>
    [YamlMember(Alias = "edit-condition", ApplyNamingConventions = false)] public string? EditCondition { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
    /// <summary>For references: how the choices are found; parts it leaves out come from the target's default lookup.</summary>
    public UiLookupDefinition? Lookup { get; set; }
}

/// <summary>Which features a list shows as columns, how it is ordered and grouped.</summary>
public class UiListDefinition
{
    public Dictionary<string, object?> Style { get; set; } = [];
    /// <summary>Properties and references, no collections. An entry may carry a style: { name: Phone, style: { width: 120 } }.</summary>
    public List<string> Columns { get; set; } = [];
    /// <summary>Style of a column, on top of the feature's style; filled from the columns' inline styles.</summary>
    public Dictionary<string, Dictionary<string, object?>> ColumnStyles { get; set; } = [];
    /// <summary>Sort order, e.g. ["Name", "BeginDate desc"].</summary>
    public List<string> OrderBy { get; set; } = [];
    /// <summary>Columns the rows are grouped by, in order.</summary>
    public List<string> GroupBy { get; set; } = [];
}

// ── Forms ─────────────────────────────────────────────────────────────────────

public class UiFormDefinition
{
    public Dictionary<string, object?> Style { get; set; } = [];
    public List<UiFormItem> Items { get; set; } = [];
}

/// <summary>
/// One element of a form, in order: a feature, a section (stacked), a tile (next to its sibling tiles) or tabs (each
/// section in it is a tab). Exactly one is set.
/// </summary>
public class UiFormItem
{
    /// <summary>A property or reference; <see cref="Gui"/>, <see cref="Edit"/> and <see cref="Style"/> apply here only.</summary>
    public string? Feature { get; set; }
    public string? Gui { get; set; }
    public string? Edit { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
    public UiFormPart? Section { get; set; }
    public UiFormPart? Tile { get; set; }
    public UiFormPart? Tabs { get; set; }
    /// <summary>Shows the items of the first <c>when</c> whose test is true, else those of <c>else</c>.</summary>
    public UiChoose? Choose { get; set; }
    /// <summary>An expression on the object: a feature is shown only while it is true.</summary>
    [YamlMember(Alias = "visibility-condition", ApplyNamingConventions = false)] public string? VisibilityCondition { get; set; }
    /// <summary>An expression on the object: a feature is editable only while it is true.</summary>
    [YamlMember(Alias = "edit-condition", ApplyNamingConventions = false)] public string? EditCondition { get; set; }
}

public class UiFormPart
{
    public string? Name { get; set; }
    /// <summary>Sections only: a form of the same entity whose content this section shows instead of its own.</summary>
    public string? Ref { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
    /// <summary>An expression on the object: the part is shown only while it is true.</summary>
    [YamlMember(Alias = "visibility-condition", ApplyNamingConventions = false)] public string? VisibilityCondition { get; set; }
    /// <summary>An expression on the object: the part's features are editable only while it is true.</summary>
    [YamlMember(Alias = "edit-condition", ApplyNamingConventions = false)] public string? EditCondition { get; set; }
    /// <summary>Section: features, sections, tiles and tabs; tile: features and sections; tabs: sections.</summary>
    public List<UiFormItem> Items { get; set; } = [];
}

public class UiChoose
{
    public List<UiWhen> When { get; set; } = [];
    public List<UiFormItem>? Else { get; set; }
}

public class UiWhen
{
    /// <summary>An expression on the object.</summary>
    public string Test { get; set; } = "";
    public List<UiFormItem> Items { get; set; } = [];
}

/// <summary>A feature computed by an expression on the object, e.g. <c>Name + " (" + np(HomeStation.Code) + ")"</c>.</summary>
public class UiCustomFeature
{
    /// <summary>Type of the value, as for properties: string (default), int, decimal, bool, dateTime, ...</summary>
    [YamlMember(Alias = "data-type", ApplyNamingConventions = false)] public string? DataType { get; set; }
    public string Expression { get; set; } = "";
    public string? Gui { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
}

// ── Lookups ───────────────────────────────────────────────────────────────────

/// <summary>
/// Which objects of the entity can be chosen or found and how: a fixed filter, a text filter for a quick search and
/// filter features the user can fill in; or, for a value feature, a fixed set of <see cref="Items"/>. Its style's
/// <c>list</c> shows the objects (default "short").
/// </summary>
public class UiLookupDefinition
{
    /// <summary>Overlay the lower layers' lookup of the same name (or the same feature) instead of replacing it.</summary>
    public bool Overlay { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
    /// <summary>Name of a filter registered in code that restricts the objects (see the web layer's AddLookupFilter).</summary>
    public string? Filter { get; set; }
    /// <summary>
    /// An expression the objects must match, run in the database, e.g. <c>Region != null</c>; in a feature's lookup,
    /// <c>context</c> is the object the choice is made for.
    /// </summary>
    public string? FilterExpression { get; set; }
    /// <summary>String properties a quick search text is looked for in (ignoring case); a match in one is enough.</summary>
    public List<string>? TextFilter { get; set; }
    /// <summary>
    /// Features the user can filter by, in order, each with its own input: strings match when they contain the value
    /// (ignoring case), references when they are the chosen object, other values when equal. Filled features must
    /// all match. An entry is a feature name or { name: Region, gui: ..., style: { ... }, lookup: { ... } }.
    /// </summary>
    public List<UiFilterFeature>? FilterFeatures { get; set; }
    /// <summary>For a value feature: the values it may take, e.g. [None, Solid, Dash].</summary>
    public List<string>? Items { get; set; }
    /// <summary>Order of the choices; default: the list's order, else the display text.</summary>
    public List<string>? OrderBy { get; set; }
}

/// <summary>A feature of a lookup the user can filter by; its gui, style and lookup apply to its input only.</summary>
public class UiFilterFeature
{
    public string Name { get; set; } = "";
    public string? Gui { get; set; }
    /// <summary>On top of the feature's style, e.g. initial-value for the input's first value.</summary>
    public Dictionary<string, object?> Style { get; set; } = [];
    /// <summary>For references: how the input's choices are found, like a feature's lookup.</summary>
    public UiLookupDefinition? Lookup { get; set; }
}

// ── Menus ─────────────────────────────────────────────────────────────────────

/// <summary>A menu: groups, commands and references to other menus, in order.</summary>
public class UiMenuDefinition
{
    /// <summary>false: replaces the lower layers' menu of the same name instead of merging into it.</summary>
    public bool Merge { get; set; } = true;
    public Dictionary<string, object?> Style { get; set; } = [];
    public List<UiMenuItem> Items { get; set; } = [];
}

/// <summary>
/// A group, command or reference, in any order. Exactly one is set, and every item has a name, unique within its menu
/// or group. A later UI file changes an item by naming it again in the same place: a group or command is overlaid
/// (only what the file sets changes), a reference is replaced.
/// </summary>
public class UiMenuItem
{
    public UiMenuGroup? Group { get; set; }
    public UiMenuCommand? Command { get; set; }
    public UiMenuReference? Reference { get; set; }
}

public class UiMenuGroup
{
    public string Name { get; set; } = "";
    public object? Title { get; set; }
    public string? Icon { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
    public List<UiMenuItem> Items { get; set; } = [];
}

/// <summary>
/// Runs a workflow: "View" opens a list of the workflow entity (style <c>list</c>, <c>lookup</c>), "Add" a form for a
/// new object of it (style <c>form-name</c>).
/// </summary>
public class UiMenuCommand
{
    public string Name { get; set; } = "";
    /// <summary>Default: the plural of the entity (View) or its title (Add).</summary>
    public object? Title { get; set; }
    public string? Icon { get; set; }
    public string? Shortcut { get; set; }
    /// <summary>Higher priorities come first within their group; default 0.</summary>
    public int? Priority { get; set; }
    public string? WorkflowType { get; set; }
    /// <summary>Full name of the entity, with its namespace (e.g. Sample.Base.Contact).</summary>
    public string? WorkflowEntity { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
}

/// <summary>
/// Shows the items of another menu in place: of <see cref="Entity"/> (a model entity or a full type name such as
/// System.Object), else of the menu's own entity; either way falling back to base entities.
/// </summary>
public class UiMenuReference
{
    public string Name { get; set; } = "";
    public string Menu { get; set; } = "";
    public string? Entity { get; set; }
}
