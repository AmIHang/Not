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
        - Its UI file (*.ui.yaml) says how entities look (features, lists, forms, lookups, menus); workflows, rules and events
          have files of their own (*.workflows.yaml, *.rules.yaml, *.events.yaml), laid out like the UI file. A higher layer
          overlays what a lower one says; only the project's own layers are changed.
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
    [Description("The merged model: every layer's classes with their properties, interfaces and associations; 'own' has what the project's own layers declare, as their files have it.")]
    public static string GetModel([Description(ProjectHelp)] string project) => Answer(() =>
    {
        var view = ModelDesign.Load(project);
        return new { view.Types, view.Layers, view.Classes, view.Interfaces, view.Associations, view.Own };
    });

    [McpServerTool(Name = "get_ui", ReadOnly = true, Idempotent = true)]
    [Description("A layer's UI, workflow, rule or event file per entity: 'below' is what the lower layers say, 'own' what the layer's file sets (as the file writes it), 'members' the entity's features.")]
    public static string GetUi([Description(ProjectHelp)] string project,
        [Description("ui (default), workflows, rules or events.")] string? kind = null,
        [Description("One of the project's own layers; default: its top layer.")] string? layer = null)
        => Answer(() => UiDesign.Load(project, layer, kind));

    [McpServerTool(Name = "get_schema", ReadOnly = true, Idempotent = true)]
    [Description("The JSON schema of a kind of project file: notproject, model, sheets, ui, workflows, rules or events.")]
    public static string GetSchema([Description("notproject, model, sheets, ui, workflows, rules or events.")] string kind)
        => Answer(() => NotJsonSchema.Generate(NotJsonSchema.Kind(kind)));

    [McpServerTool(Name = "add_class", Destructive = false)]
    [Description("Adds a class to one of the project's own layers, with a new cid and its properties; the whole model is checked before the file is written.")]
    public static string AddClass([Description(ProjectHelp)] string project,
        [Description("The layer, one of the project's own (project_summary lists them).")] string layer,
        [Description("The class name, e.g. Customer.")] string name,
        [Description("Default: the layer's namespace.")] string? @namespace = null,
        [Description("The base class, by its full name or as the layer sees it; none: a root class.")] string? @base = null,
        NewProperty[]? properties = null)
        => Change(project, layer, own =>
        {
            var cid = own.Classes.Select(c => c.Cid).Concat(own.Interfaces.Select(i => i.Cid)).DefaultIfEmpty(0).Max() + 1;
            var added = new ClassDefinition { Cid = cid, Name = name, Namespace = @namespace, Base = @base };
            Add(added.Properties, properties ?? []);
            return own with { Classes = [.. own.Classes, added] };
        });

    [McpServerTool(Name = "add_properties", Destructive = false)]
    [Description("Adds properties to a class of one of the project's own layers, each with a new id; the whole model is checked before the file is written.")]
    public static string AddProperties([Description(ProjectHelp)] string project,
        [Description("The layer that declares the class.")] string layer,
        [Description("The class's name (or full name).")] string @class,
        NewProperty[] properties)
        => Change(project, layer, own =>
        {
            var target = own.Classes.FirstOrDefault(c => c.Name == @class || $"{c.Namespace}.{c.Name}" == @class)
                ?? throw new ArgumentException($"Layer {layer} declares no class {@class} (a class of a lower layer gets properties through an extension: edit the file).");
            Add(target.Properties, properties);
            return own;
        });

    [McpServerTool(Name = "add_association", Destructive = false)]
    [Description("Adds an association between two classes to one of the project's own layers: a navigation property on each end. Multiplicity: how many of the other side the property holds, 0..1, 1 or *.")]
    public static string AddAssociation([Description(ProjectHelp)] string project, string layer,
        [Description("The source end: class, property (its navigation property) and multiplicity.")] AssociationEndDefinition source,
        [Description("The target end: class, property and multiplicity.")] AssociationEndDefinition target)
        => Change(project, layer, own =>
        {
            var id = own.Associations.Select(a => a.Id).DefaultIfEmpty(0).Max() + 1;
            return own with { Associations = [.. own.Associations, new AssociationDefinition { Id = id, Source = source, Target = target }] };
        });

    [McpServerTool(Name = "save_ui")]
    [Description("Sets what a layer's UI (or workflow, rule, event) file says for entities, as get_ui's 'own' has it: each entity given is written as it shall be (null: the file says nothing for it), the others stay. The whole model is checked before the file is written.")]
    public static string SaveUi([Description(ProjectHelp)] string project,
        [Description("By the entity's full name, e.g. Shop.Customer: what the file sets for it, in the file's own keys.")] Dictionary<string, JsonObject?> entities,
        [Description("ui (default), workflows, rules or events.")] string? kind = null,
        [Description("One of the project's own layers; default: its top layer.")] string? layer = null)
        => Answer(() =>
        {
            var view = UiDesign.Load(project, layer, kind);
            var (_, written) = UiDesign.Save(new UiChange(project, view.Version, view.Layer, entities, view.Kind), Store);
            return new { written, check = ProjectCheck.Check(project) };
        });

    // ── Changes of the model ──────────────────────────────────────────────────

    /// <summary>Changes what an own layer declares and saves it (with its sheets as they are), as the designer does.</summary>
    private static string Change(string project, string layer, Func<OwnLayerView, OwnLayerView> change) => Answer(() =>
    {
        var view = ModelDesign.Load(project);
        var own = view.Own.GetValueOrDefault(layer)
            ?? throw new ArgumentException($"'{layer}' is none of the project's own layers ({string.Join(", ", view.Own.Keys)}).");
        var changed = change(own);
        var (_, written) = ModelDesign.Save(new ModelChange(project, view.Version, layer, changed.Classes, changed.Interfaces, changed.Associations,
            view.Sheets.GetValueOrDefault(layer) ?? new SheetsDefinition()), Store);
        return new { written, check = ProjectCheck.Check(project) };
    });

    private static void Add(List<PropertyDefinition> to, IEnumerable<NewProperty> properties)
    {
        foreach (var p in properties)
        {
            if (!Enum.TryParse<PropertyType>(p.Type, ignoreCase: true, out var type))
                throw new ArgumentException($"'{p.Type}' is no property type; one of {string.Join(", ", Enum.GetNames<PropertyType>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]))}.");
            to.Add(new PropertyDefinition
            {
                Id = to.Select(x => x.Id).DefaultIfEmpty(0).Max() + 1, Name = p.Name, Type = type, Required = p.Required,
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
