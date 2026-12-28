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
    /// <summary>
    /// The accent colour of the application (its buttons, links, the chosen entries): a colour of the client's palette, e.g.
    /// teal, or a hex colour in quotes (a # alone starts a comment), e.g. <c>"#12b886"</c>, for every theme, or a map from theme to colour, "" being the one for themes not named:
    /// <c>{ "": teal, dark: cyan }</c>. A higher layer that sets the colour for every theme replaces the lower one's as a
    /// whole; one that only names themes adds them. None set: the client's default.
    /// </summary>
    public object? Accent { get; set; }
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
    /// <summary>List or form: the one of the same entity that is shown instead on a small screen, e.g. a phone.</summary>
    public const string MobileAlternative = "mobile-alternative";
    /// <summary>List: rows per page.</summary>
    public const string PageLength = "list-page-length";
    /// <summary>Custom feature or its placement: false computes it once, when the form shows it, not again on every change.</summary>
    public const string AutoUpdate = "auto-update";
    /// <summary>Collection in a form: whether the user may add an object to it, open one, or delete one; true, false or an expression on the form's object.</summary>
    public const string AddCommand = "add-command";
    public const string EditCommand = "edit-command";
    public const string DeleteCommand = "delete-command";
    /// <summary>Collection in a form: the target's form for a new object, and for one the user opens.</summary>
    public const string AddForm = "add-form";
    public const string EditForm = "edit-form";

    public static readonly string[] CollectionCommands = [AddCommand, EditCommand, DeleteCommand];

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
    /// <summary>Workflows of the entity, declared in workflow files; found by type and name, else on base entities, else on System.Object.</summary>
    public List<UiWorkflow> Workflows { get; set; } = [];
    /// <summary>Rules of the entity, declared in rule files; they hold for derived entities too, which may replace or switch them off by name.</summary>
    public List<UiRule> Rules { get; set; } = [];
    /// <summary>Events of the entity, declared in event files; they hold for derived entities too, which may replace or switch them off by name.</summary>
    public List<UiEvent> Events { get; set; } = [];
    /// <summary>Known objects of the class, declared in known object files; derived classes do not have them, and no layer replaces a lower one's.</summary>
    public List<UiKnown> Knowns { get; set; } = [];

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
    /// <summary>E.g. mobile-alternative: the list of the entity shown instead on a small screen.</summary>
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
    /// <summary>E.g. mobile-alternative: the form of the entity shown instead on a small screen.</summary>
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
    /// <summary>On top of the feature's style, e.g. initial-value: what a list is filtered by at first (the feature's own is for new objects only).</summary>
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
    /// <summary>An expression with <c>session</c>: the group (and what it holds) is shown only while it is true, e.g. a permission.</summary>
    public string? Filter { get; set; }
    /// <summary>Higher priorities come first among their neighbours, like a command's; default 0.</summary>
    public int? Priority { get; set; }
    public Dictionary<string, object?> Style { get; set; } = [];
    public List<UiMenuItem> Items { get; set; } = [];
}

/// <summary>
/// Runs a workflow: "View" opens a list of the workflow entity (style <c>list</c>, <c>lookup</c>), "Add" a form for a
/// new object of it (style <c>form-name</c>), "Custom" the declared workflow <see cref="WorkflowName"/> (see
/// <see cref="UiWorkflow"/>) for the object the command is shown for (<see cref="ContextObject"/> "this") or for none.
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
    /// <summary>An expression with <c>session</c>: the command is shown only while it is true, e.g. <c>session.Auth.IsPermitted("...")</c>.</summary>
    public string? Filter { get; set; }
    public string? WorkflowType { get; set; }
    /// <summary>Full name of the entity, with its namespace (e.g. Sample.Base.Contact).</summary>
    public string? WorkflowEntity { get; set; }
    /// <summary>Custom: the name of the workflow to run.</summary>
    public string? WorkflowName { get; set; }
    /// <summary>Custom: "this" runs the workflow for the object the menu is shown for (e.g. a form's toolbar); default none.</summary>
    public string? ContextObject { get; set; }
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

// ── Workflows ─────────────────────────────────────────────────────────────────

/// <summary>
/// Steps the server runs for an object (the context) when a menu command starts them, in their own session: what they
/// change is kept only by a <c>save</c> step. A step may ask the user (message, question, selectObject); the workflow
/// then waits and goes on with the answer. Expressions see the context's members by name, <c>context</c> itself,
/// <c>session</c> and the variables of earlier steps.
/// </summary>
public class UiWorkflow
{
    /// <summary>"Custom" (the default): started by name from a command.</summary>
    public string Type { get; set; } = "Custom";
    public string Name { get; set; } = "";
    /// <summary>An expression on the context: the workflow, and a command that runs it, is available only while it is true.</summary>
    public string? Condition { get; set; }
    public List<UiWorkflowStep> Steps { get; set; } = [];
}

/// <summary>One step; exactly one of its kinds is set.</summary>
public class UiWorkflowStep
{
    /// <summary>An expression evaluated for what it does, e.g. a method of the object: <c>context.Approve()</c>.</summary>
    public string? Script { get; set; }
    public UiSetStep? Set { get; set; }
    public UiCreateStep? Create { get; set; }
    /// <summary>Saves what the workflow changed so far (commits its session).</summary>
    public UiSaveStep? Save { get; set; }
    public UiDeleteStep? Delete { get; set; }
    public UiIfStep? If { get; set; }
    public UiMessageStep? Message { get; set; }
    public UiQuestionStep? Question { get; set; }
    public UiSelectObjectStep? SelectObject { get; set; }
    public UiEditFormStep? EditForm { get; set; }
    public UiShowFormStep? ShowForm { get; set; }
    public UiServiceStep? Service { get; set; }
}

/// <summary>Sets <see cref="Feature"/> of <see cref="Object"/> (default: the context), or <see cref="Variable"/>, to <see cref="Value"/>.</summary>
public class UiSetStep
{
    public string? Feature { get; set; }
    public string? Object { get; set; }
    public string? Variable { get; set; }
    public string Value { get; set; } = "";
}

/// <summary>Creates a new object of <see cref="Entity"/> (an entity or view model, full name) as <see cref="Variable"/>.</summary>
public class UiCreateStep
{
    public string Entity { get; set; } = "";
    /// <summary>
    /// For a view model: an expression for each parameter of the constructor to call, by the parameter's name, e.g.
    /// { company: context }. None: the constructor without parameters.
    /// </summary>
    public Dictionary<string, string>? Arguments { get; set; }
    public string Variable { get; set; } = "";
}

public class UiSaveStep;

/// <summary>Deletes <see cref="Object"/> (an expression; default: the context).</summary>
public class UiDeleteStep
{
    public string? Object { get; set; }
}

public class UiIfStep
{
    public string Test { get; set; } = "";
    public List<UiWorkflowStep> Then { get; set; } = [];
    public List<UiWorkflowStep>? Else { get; set; }
}

/// <summary>
/// Shows a text and waits until the user confirms it. The text may hold placeholders {0}, {1}, ... for the values of
/// <see cref="Args"/>.
/// </summary>
public class UiMessageStep
{
    public object? Text { get; set; }
    public List<string> Args { get; set; } = [];
    /// <summary>"info" (default), "warning" or "error".</summary>
    public string? Severity { get; set; }
}

/// <summary>
/// Asks yes or no and waits. With <see cref="Variable"/> the answer is kept there (true or false); without, "no" ends
/// the workflow (a confirmation).
/// </summary>
public class UiQuestionStep
{
    public object? Text { get; set; }
    public List<string> Args { get; set; } = [];
    public string? Variable { get; set; }
}

/// <summary>Lets the user choose an object of <see cref="Entity"/> with one of its lookups and waits; cancelling ends the workflow.</summary>
public class UiSelectObjectStep
{
    public string Entity { get; set; } = "";
    public string Variable { get; set; } = "";
    public string? Lookup { get; set; }
    public string? List { get; set; }
    public object? Title { get; set; }
}

/// <summary>
/// Shows a form of <see cref="Object"/> (an entity or view model; default: the context) in a dialog and waits until the user
/// confirms it; then the object has the values, which only a save step keeps. Cancelling ends the workflow.
/// </summary>
public class UiEditFormStep
{
    public string? Object { get; set; }
    /// <summary>Default: the form "default".</summary>
    public string? Form { get; set; }
}

/// <summary>Opens a form of <see cref="Object"/> (default: the context) once the workflow is done; the object must be saved.</summary>
public class UiShowFormStep
{
    public string? Object { get; set; }
    public string? Form { get; set; }
}

/// <summary>
/// Puts the module service <see cref="Type"/> (the full name of its class or interface, e.g. Shop.Base.DocumentService)
/// into <see cref="Variable"/>, so later steps call its methods: <c>contacts.Count(session)</c>.
/// </summary>
public class UiServiceStep
{
    public string Type { get; set; } = "";
    public string Variable { get; set; } = "";
}

// ── Rules ─────────────────────────────────────────────────────────────────────

/// <summary>
/// A rule objects of the entity must keep; a commit checks it and stops on errors (a warning only until the user
/// confirms it). Exactly one kind is set, or none to switch the rule of <see cref="Name"/> on or off
/// (<c>{ name: X, enabled: false }</c>). A later rule file replaces a rule of the same name; one without a name takes
/// it from its kind and features, e.g. "unique:Username".
/// </summary>
public class UiRule
{
    public string? Name { get; set; }
    /// <summary>False: the rule does not hold (here and for derived entities, until one switches it on again).</summary>
    public bool? Enabled { get; set; }
    /// <summary>"save" (default: new and changed objects), "add" (new ones only) or "delete" (default of emptyOnDelete).</summary>
    public string? When { get; set; }
    /// <summary>"error" (default) or "warning".</summary>
    public string? Severity { get; set; }
    /// <summary>An expression on the object: the rule holds only where it is true.</summary>
    public string? Filter { get; set; }
    /// <summary>The message instead of the kind's own; placeholders {0}, {1}, ... for the values of <see cref="Args"/>.</summary>
    public object? Text { get; set; }
    public List<string> Args { get; set; } = [];
    /// <summary>Where a form shows the message of an expression or fail rule (default: for the object as a whole).</summary>
    public List<string>? Features { get; set; }

    /// <summary>No other object of <see cref="Scope"/> has the same values; an empty value is never compared.</summary>
    public List<string>? Unique { get; set; }
    public string? Required { get; set; }
    public UiRangeRule? Range { get; set; }
    public UiLengthRule? Length { get; set; }
    public UiRegexRule? Regex { get; set; }
    /// <summary>Following this reference from the object never comes back to it.</summary>
    public string? NoCycle { get; set; }
    /// <summary>The object may be deleted only while this collection is empty.</summary>
    public string? EmptyOnDelete { get; set; }
    /// <summary>An expression on the object that must be true.</summary>
    public string? Expression { get; set; }
    /// <summary>An expression on the object: true breaks the rule.</summary>
    public string? Fail { get; set; }
    /// <summary>Rules with a common filter; read as these rules, each with the group's filter as well.</summary>
    public UiRuleGroup? Group { get; set; }

    /// <summary>The entity that declares the rule (set when merging): unique compares the objects of this entity.</summary>
    public string? Scope { get; set; }

    /// <summary>The kinds of the rule that are set.</summary>
    public IEnumerable<string> Kinds()
    {
        if (Unique != null) yield return "unique";
        if (Required != null) yield return "required";
        if (Range != null) yield return "range";
        if (Length != null) yield return "length";
        if (Regex != null) yield return "regex";
        if (NoCycle != null) yield return "noCycle";
        if (EmptyOnDelete != null) yield return "emptyOnDelete";
        if (Expression != null) yield return "expression";
        if (Fail != null) yield return "fail";
        if (Group != null) yield return "group";
    }
}

public class UiRuleGroup
{
    public string? Filter { get; set; }
    public List<UiRule> Rules { get; set; } = [];
}

/// <summary>The value of <see cref="Feature"/> lies between <see cref="Min"/> and <see cref="Max"/> (each optional, both included).</summary>
public class UiRangeRule
{
    public string Feature { get; set; } = "";
    public string? Min { get; set; }
    public string? Max { get; set; }
}

/// <summary>The text of <see cref="Feature"/> has at least <see cref="Min"/> and at most <see cref="Max"/> characters.</summary>
public class UiLengthRule
{
    public string Feature { get; set; } = "";
    public int? Min { get; set; }
    public int? Max { get; set; }
}

/// <summary>The text of <see cref="Feature"/> matches <see cref="Pattern"/> (a .NET regular expression).</summary>
public class UiRegexRule
{
    public string Feature { get; set; } = "";
    public string Pattern { get; set; } = "";
}

// ── Events ────────────────────────────────────────────────────────────────────

/// <summary>
/// Steps the server runs when an object of the entity is created, saved or deleted, in the session that does it: the
/// steps of workflows that ask nothing and save nothing (script, set, create, delete, if, run). A later event file
/// replaces an event of the same name; one with only a name and enabled switches it on or off.
/// </summary>
public class UiEvent
{
    /// <summary>Required, except for cascadeDelete ("cascadeDelete:Children").</summary>
    public string? Name { get; set; }
    public bool? Enabled { get; set; }
    /// <summary>
    /// "created" (the object comes into the session, before the user fills it in), "saving" (a commit saves a new or
    /// changed object) or "deleting" (a commit deletes it; the default of cascadeDelete).
    /// </summary>
    public string? On { get; set; }
    /// <summary>Saving: only when one of these changed (always for a new object).</summary>
    public List<string>? Properties { get; set; }
    /// <summary>An expression on the object: the event runs only while it is true.</summary>
    public string? Condition { get; set; }
    public List<UiWorkflowStep> Steps { get; set; } = [];
    /// <summary>Deleting: deletes the objects of this collection too (their events and rules run as well).</summary>
    public string? CascadeDelete { get; set; }

    /// <summary>Whether the event says what to do; one that does not only switches the event of its name on or off.</summary>
    [YamlIgnore, JsonIgnore] public bool Acts => Steps.Count > 0 || CascadeDelete != null;
}

// ── Known objects ─────────────────────────────────────────────────────────────

/// <summary>
/// An object the application relies on, e.g. a permission or a role: found by its key and created when the server starts
/// if it is missing; what users change later stays. Its class implements Not.Core.Model.IKnown. The generator makes a
/// field of the layer's class of it, <c>ShopLayer.Dispatcher.Get(session)</c>, unless its name is "#".
/// </summary>
public class UiKnown
{
    /// <summary>The name of one that code never asks for: it is created, but gets no field. Any number may have it.</summary>
    public const string Unnamed = "#";

    /// <summary>
    /// The name code has for it, e.g. Dispatcher: unique in the layer. "#" (in quotes: a # alone starts a comment) for
    /// one that code never asks for, e.g. a role's permission: it is created all the same.
    /// </summary>
    public string Name { get; set; } = "";
    /// <summary>
    /// The values it is found by, by property or reference, mostly <c>{ ShortName: Shop.Dispatcher }</c>. A reference
    /// names another known object by its ShortName, also one declared in code.
    /// </summary>
    public Dictionary<string, object?> Key { get; set; } = [];
    /// <summary>What a new object gets besides, by property or reference; a localized text by culture, "" being the fallback.</summary>
    public Dictionary<string, object?> Values { get; set; } = [];

    /// <summary>The layer whose file declares it; set when a project's files are read.</summary>
    [YamlIgnore, JsonIgnore] public string Layer { get; set; } = "";
}
