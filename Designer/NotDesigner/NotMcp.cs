using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Not.Schema;

namespace Not.Designer;

/// <summary>
/// <c>not mcp</c>: a server for AI agents (Model Context Protocol, over stdin and stdout). Agents read a project as the
/// designer shows it, check it as its build does, and change it through the designer's own saves, which check the whole
/// model before they write and keep the files' comments and layout. For anything the tools do not cover, an agent edits
/// the YAML files itself (their schemas: get_schema) and calls validate.
/// </summary>
public static class NotMcp
{
    public const string Instructions = """
        Not projects describe an application or module as YAML files; a build generates the code from them.
        - The project file (*.notproject) lists the project's layers, lowest first, and the projects it builds on (e.g. the framework).
        - A layer's model file (*.yaml) declares classes with properties, interfaces and associations. Ids (cid, property id,
          association id) stay the same for good: never reuse or renumber them; a new one is the highest so far plus one.
        - Its UI file (*.ui.yaml) says how entities look (features, lists, forms, lookups, menus); workflows, rules, events
          and known objects have files of their own (*.workflows.yaml, *.rules.yaml, *.events.yaml, *.knowns.yaml), laid out
          like the UI file. A higher layer overlays what a lower one says, but not its known objects. Only editable layers are changed (project_summary: editable): the project's own and
          those of modules it refers to by a path without git; such a module must hold on its own, too.
        - A class of a lower layer is never changed itself: a higher layer adds properties to it with an entry in its own
          'extensions' (add_properties does that) and associations with add_association. No interface or derived class is needed.
        Start with project_summary, read with get_model and get_ui, change with add_class, add_properties, add_association and
        save_ui. For other changes edit the files directly (get_schema gives each kind's JSON schema) and always call validate
        afterwards: it checks the project as its build does.
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
        // stdout is the protocol's: logs go to stderr.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddFilter("ModelContextProtocol", LogLevel.Warning);
        builder.Services.AddMcpServer(o =>
            {
                o.ServerInfo = new() { Name = "not", Version = Framework.Version };
                o.ServerInstructions = Instructions;
            })
            .WithStdioServerTransport()
            .WithTools<NotTools>();
        await builder.Build().RunAsync();
        return 0;
    }
}

/// <summary>A new property: its type one of the model's (string, localizedString, bool, int, decimal, dateTime, guid, ...).</summary>
public sealed record NewProperty(
    [property: Description("The property's name, e.g. Email.")] string Name,
    [property: Description("string, localizedString, bool, byte, char, short, int, long, float, double, decimal, dateTime or guid.")] string Type,
    bool Required = false,
    [property: Description("For string properties.")] int? MaxLength = null,
    [property: Description("For decimal properties: all digits.")] int? Precision = null,
    [property: Description("For decimal properties: digits after the point.")] int? Scale = null);

/// <summary>The tools of <see cref="NotMcp"/>; each answers in JSON as the designer's own API does.</summary>
[McpServerToolType]
public sealed class NotTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private const string ProjectHelp = "The project's .notproject file, or the folder that holds it (absolute path).";

    private static readonly DiskStore Store = new();

    [McpServerTool(Name = "project_summary", ReadOnly = true, Idempotent = true)]
    [Description("The project: its name, kind and version, the projects it builds on, and its layers (own and referenced) with their files and classes.")]
    public static string ProjectSummaryOf([Description(ProjectHelp)] string project) => Answer(() => ProjectSummary.Open(project));

    [McpServerTool(Name = "validate", ReadOnly = true, Idempotent = true)]
    [Description("Checks the project as its build does: the project file, the projects it builds on and the merged model with every UI, workflow, rule and event file. Call it after every change of the files.")]
    public static string Validate([Description(ProjectHelp)] string project) => Serialize(ProjectCheck.Check(project));

    [McpServerTool(Name = "get_model", ReadOnly = true, Idempotent = true)]
    [Description("The merged model: every layer's classes with their properties, interfaces and associations, and the view models (no entities: what a workflow's editForm step edits); 'own' has what the editable layers declare (extensions: what they add to classes of lower layers), as their files have it.")]
    public static string GetModel([Description(ProjectHelp)] string project) => Answer(() =>
    {
        var view = ModelDesign.Load(project);
        return new { view.Types, view.Layers, view.Classes, view.Interfaces, view.ViewModels, view.Associations, view.Own };
    });

    [McpServerTool(Name = "get_ui", ReadOnly = true, Idempotent = true)]
    [Description("A layer's UI, workflow, rule, event or known object file per entity: 'below' is what the lower layers say, 'own' what the layer's file sets (as the file writes it), 'members' the entity's features.")]
    public static string GetUi([Description(ProjectHelp)] string project,
        [Description("ui (default), workflows, rules, events or knowns.")] string? kind = null,
        [Description("One of the editable layers; default: the project's top layer.")] string? layer = null)
        => Answer(() => UiDesign.Load(project, layer, kind));

    [McpServerTool(Name = "get_schema", ReadOnly = true, Idempotent = true)]
    [Description("The JSON schema of a kind of project file: notproject, model, sheets, ui, workflows, rules, events or knowns.")]
    public static string GetSchema([Description("notproject, model, sheets, ui, workflows, rules, events or knowns.")] string kind)
        => Answer(() => NotJsonSchema.Generate(NotJsonSchema.Kind(kind)));

    [McpServerTool(Name = "add_class", Destructive = false)]
    [Description("Adds a class to one of the editable layers, with a new cid and its properties; the whole model is checked before the file is written.")]
    public static string AddClass([Description(ProjectHelp)] string project,
        [Description("The layer, an editable one (project_summary lists them: editable).")] string layer,
        [Description("The class name, e.g. Customer.")] string name,
        [Description("Default: the layer's namespace.")] string? @namespace = null,
        [Description("The base class, by its full name or as the layer sees it; none: a root class.")] string? @base = null,
        NewProperty[]? properties = null)
        => Change(project, layer, (_, own) =>
        {
            var cid = own.Classes.Select(c => c.Cid).Concat(own.Interfaces.Select(i => i.Cid)).Concat(own.ViewModels.Select(v => v.Cid)).DefaultIfEmpty(0).Max() + 1;
            var added = new ClassDefinition { Cid = cid, Name = name, Namespace = @namespace, Base = @base };
            Add(added.Properties, properties ?? [], []);
            return own with { Classes = [.. own.Classes, added] };
        });

    [McpServerTool(Name = "add_properties", Destructive = false)]
    [Description("Adds properties to a class, each with a new id: to one the layer declares, or to one of a lower layer (e.g. User of Security), which the layer then extends. The whole model is checked before the file is written.")]
    public static string AddProperties([Description(ProjectHelp)] string project,
        [Description("The layer the properties go to, an editable one: the one that declares the class, or a higher one.")] string layer,
        [Description("The class's name, or its full name where another class has the same.")] string @class,
        NewProperty[] properties)
        => Change(project, layer, (view, own) =>
        {
            // The classes the layer sees: its own and those of the layers below, found as the model resolves names.
            var ns = view.Layers.First(l => l.Name == layer).Namespace;
            var lower = view.Layers.TakeWhile(l => l.Name != layer).Select(l => l.Name).Append(layer).ToHashSet();
            var classes = view.Classes.Where(c => lower.Contains(c.Layer)).ToDictionary(c => c.FullName);
            string Find(string name) => ModelMerger.Find(classes, name, "class", $"Layer '{layer}' extends", ns).FullName;

            var declared = own.Classes.FirstOrDefault(c => c.Name == @class || ModelMerger.FullName(c.Namespace ?? ns, c.Name) == @class);
            var full = declared != null ? ModelMerger.FullName(declared.Namespace ?? ns, declared.Name) : Find(@class);
            var extensions = own.Extensions.Where(e => Find(e.Class) == full).ToList();
            var used = extensions.SelectMany(e => e.Properties).Select(p => p.Id).ToList();
            if (declared != null)
            {
                Add(declared.Properties, properties, used);
                return own;
            }
            var extension = extensions.FirstOrDefault() ?? new ExtensionDefinition { Class = classes[full].Namespace == ns ? classes[full].Name : full };
            Add(extension.Properties, properties, used);
            return extensions.Count > 0 ? own : own with { Extensions = [.. own.Extensions, extension] };
        });

    [McpServerTool(Name = "add_association", Destructive = false)]
    [Description("Adds an association between two classes to one of the editable layers: a navigation property on each end. Multiplicity: how many of the other side the property holds, 0..1, 1 or *.")]
    public static string AddAssociation([Description(ProjectHelp)] string project, string layer,
        [Description("The source end: class, property (its navigation property) and multiplicity.")] AssociationEndDefinition source,
        [Description("The target end: class, property and multiplicity.")] AssociationEndDefinition target)
        => Change(project, layer, (_, own) =>
        {
            var id = own.Associations.Select(a => a.Id).DefaultIfEmpty(0).Max() + 1;
            return own with { Associations = [.. own.Associations, new AssociationDefinition { Id = id, Source = source, Target = target }] };
        });

    [McpServerTool(Name = "save_ui")]
    [Description("Sets what a layer's UI (or workflow, rule, event, known object) file says for entities, as get_ui's 'own' has it: each entity given is written as it shall be (null: the file says nothing for it), the others stay. The whole model is checked before the file is written.")]
    public static string SaveUi([Description(ProjectHelp)] string project,
        [Description("By the entity's full name, e.g. Shop.Customer: what the file sets for it, in the file's own keys.")] Dictionary<string, JsonObject?> entities,
        [Description("ui (default), workflows, rules, events or knowns.")] string? kind = null,
        [Description("One of the editable layers; default: the project's top layer.")] string? layer = null)
        => Answer(() =>
        {
            var view = UiDesign.Load(project, layer, kind);
            var (_, written) = UiDesign.Save(new UiChange(project, view.Version, view.Layer, entities, view.Kind), Store);
            return new { written, check = ProjectCheck.Check(project) };
        });

    // ── Changes of the model ──────────────────────────────────────────────────

    /// <summary>Changes what an editable layer declares and saves it (with its sheets as they are), as the designer does.</summary>
    private static string Change(string project, string layer, Func<ModelView, OwnLayerView, OwnLayerView> change) => Answer(() =>
    {
        var view = ModelDesign.Load(project);
        var own = view.Own.GetValueOrDefault(layer)
            ?? throw new ArgumentException($"'{layer}' is none of the layers to edit ({string.Join(", ", view.Own.Keys)}).");
        var changed = change(view, own);
        var (_, written) = ModelDesign.Save(new ModelChange(project, view.Version, [new LayerChange(layer, changed.Classes, changed.Interfaces, changed.Associations,
            changed.Extensions, changed.ViewModels, view.Sheets.GetValueOrDefault(layer) ?? new SheetsDefinition())]), Store);
        return new { written, check = ProjectCheck.Check(project) };
    });

    /// <param name="used">Ids the layer uses for the class elsewhere (its extensions of it).</param>
    private static void Add(List<PropertyDefinition> to, IEnumerable<NewProperty> properties, IReadOnlyList<int> used)
    {
        foreach (var p in properties)
        {
            if (!Enum.TryParse<PropertyType>(p.Type, ignoreCase: true, out var type))
                throw new ArgumentException($"'{p.Type}' is no property type; one of {string.Join(", ", Enum.GetNames<PropertyType>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]))}.");
            to.Add(new PropertyDefinition
            {
                Id = to.Select(x => x.Id).Concat(used).DefaultIfEmpty(0).Max() + 1, Name = p.Name, Type = type, Required = p.Required,
                MaxLength = p.MaxLength, Precision = p.Precision, Scale = p.Scale,
            });
        }
    }

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    /// <summary>The answer in JSON; what the user can fix comes back as the tool's error with its message.</summary>
    private static string Answer<T>(Func<T> work)
    {
        try
        {
            return Serialize(work()!);
        }
        catch (Exception e) when (Problems.IsUsers(e))
        {
            throw new McpException(e.Message);
        }
    }
}
