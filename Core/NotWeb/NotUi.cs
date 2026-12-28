using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Model.Metadata.Property;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Schema;
using MetaProperty = Not.Core.Model.Metadata.Property.PropertyInfo;

namespace Not.Web;

/// <summary>
/// Endpoints that serve the views of the merged UI declaration together with the data they show.
/// The client renders them and sends back form values; the server decides what is visible, editable and valid.
/// <code>
/// GET    {prefix}/menu/{name}?entity=                                     a global menu, or the menu of an entity
/// GET    {prefix}/list/{entity}?list=&amp;lookup=&amp;skip=&amp;take=&amp;q=&amp;f.Feature=&amp;orderBy=  columns and one page of rows
/// GET    {prefix}/form/{entity}/{oid|new}?form=                           the form's items and values
/// POST   {prefix}/form/{entity}/{oid|new}?form=                           save form values, 400 with errors per feature
/// POST   {prefix}/form/{entity}/{oid|new}/evaluate?form=                  the form with unsaved values (conditions, custom features)
/// DELETE {prefix}/form/{entity}/{oid}
/// GET    {prefix}/lookup/{entity}?lookup=&amp;list=&amp;q=&amp;f.Feature=&amp;take=         objects found by a lookup of the entity
/// GET    {prefix}/lookup/{entity}/{feature}?lookup=&amp;oid=&amp;q=&amp;f.Feature=&amp;take=    choices for a feature (or a lookup's filter feature)
/// POST   {prefix}/workflow/run/{id}/evaluate                              the form a workflow's dialog shows, with unsaved values
/// POST   {prefix}/reload                                                  read the UI files again (UiSource.FromFiles only)
/// </code>
/// Without a name, a list is "complete", a form "default" and a lookup "default"; a lookup shows its objects with the
/// list its style names, else "short". A list is filtered by a lookup (q: its text filter, f.Feature: its filter
/// features). Texts are resolved for the current UI culture (use ASP.NET request localization).
/// </summary>
public static partial class NotUi
{
    public const int DefaultPageSize = 50;
    public const int MaxTake = 1000;

    /// <summary>
    /// Registers the UI to serve and the <see cref="UiRepository"/> for C# code, e.g.
    /// <c>AddNotUi(UiSource.FromJson(ProductUi.Json))</c> or <c>AddNotUi(UiSource.FromFiles(...))</c> for reloading.
    /// The lookup filters and module services the UI names come from the layers (AddNotLayers), before or after this.
    /// </summary>
    public static NotUiBuilder AddNotUi(this IServiceCollection services, UiSource source)
    {
        var filters = services.Instance<LookupFilters>();
        services.AddSingleton(source).AddSingleton<UiWorkflowRuns>().AddSingleton<UiRepository>()
            .AddSingleton<ICommitInterceptor, UiEvents>().AddSingleton<ICommitInterceptor, UiRules>();   // events first, then rules check the result
        if (source.Watched)
            services.AddHostedService<UiWatcher>();
        return new NotUiBuilder(services, filters);
    }

    /// <summary>Maps the UI endpoints for the source registered with <see cref="AddNotUi"/>.</summary>
    public static RouteGroupBuilder MapNotUi(this IEndpointRouteBuilder app, string prefix = "/ui")
    {
        var repository = app.ServiceProvider.GetRequiredService<UiRepository>();
        using (var session = app.ServiceProvider.GetRequiredService<ISessionFactory>().Create())
            Check(repository.Source.Definition, new ModelAccess(session), repository); // fail at startup

        var security = app.ServiceProvider.GetService<NotSecurityOptions>();
        MapAuth(app, prefix, security);
        var group = app.MapGroup(prefix);
        if (security != null)
            group.AddEndpointFilter(SignedIn);
        group.MapGet("/menu/{name}", Menu);
        group.MapGet("/list/{entity}", List);
        group.MapGet("/form/{entity}/{oid}", GetForm);
        group.MapPost("/form/{entity}/{oid}", SaveForm);
        group.MapPost("/form/{entity}/{oid}/evaluate", EvaluateForm);
        group.MapDelete("/form/{entity}/{oid:int}", Delete);
        group.MapGet("/form/{entity}/{oid:int}/collection/{feature}", Collection);
        group.MapGet("/lookup/{entity}", Lookup);
        group.MapGet("/lookup/{entity}/{feature}", Choices);
        group.MapPost("/workflow/{entity}/{name}", StartWorkflow);
        group.MapPost("/workflow/run/{id:guid}", ContinueWorkflow);
        group.MapPost("/workflow/run/{id:guid}/evaluate", EvaluateWorkflowForm);
        group.MapDelete("/workflow/run/{id:guid}", CancelWorkflow);
        group.MapPost("/reload", Reload);
        return group;
    }

    // ── Reload and checks ─────────────────────────────────────────────────────

    private static IResult Reload(UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        if (!session.Auth.IsPermitted(SecurityKnown.ReloadUi))
            return Problem(403, ui.GetMessage(UiMessages.NotPermitted));
        if (!ui.Source.CanReload)
            return Problem(409, "The UI is compiled into the model and cannot be reloaded; serve it with UiSource.FromFiles.");
        try
        {
            ui.Source.Reload(next => Check(next, new ModelAccess(session), ui));
            return Results.NoContent();
        }
        catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
        {
            return Problem(400, $"The UI was not reloaded: {e.Message}");
        }
    }

    /// <summary>
    /// What the build cannot check: the UI files may be newer than the compiled model, entities that are no model
    /// classes (e.g. System.DateTime) must exist as types with the members the UI uses, initial values must fit the
    /// property types and lookup filters must be registered in code.
    /// </summary>
    internal static void Check(UiDefinition ui, ModelAccess model, UiRepository repository)
    {
        var filters = repository.LookupFilters;
        UiExpressions.AllowMethodsOf([.. model.Types, .. repository.ModuleServices?.Types ?? [], typeof(Not.Core.Persistence.ISession), typeof(IEntityBroker), typeof(IAuthorization)]);
        var byName = ui.AllEntities().ToDictionary(e => e.FullName);
        IReadOnlyDictionary<string, UiCustomFeature>? CustomFeaturesOf(Type t) => byName.GetValueOrDefault(t.FullName!)?.CustomFeatures;
        foreach (var view in ui.AllEntities())
        {
            var where = $"UI of '{view.FullName}'";
            if (model.TypeOf(view.FullName) is { } modelType && modelType.Namespace == view.Package)
            {
                // Its own constructors in C# take away the one a "create" step, initial values and lookups use.
                if (typeof(IViewModel).IsAssignableFrom(modelType) && modelType.GetConstructor(Type.EmptyTypes) == null)
                    throw new ModelDefinitionException($"{where}: '{modelType.Name}' needs a public constructor without parameters as well.");
                CheckModelEntity(view, modelType, model, filters, CustomFeaturesOf, where);
            }
            else if (FindType(view.FullName) is not { } type)
                throw new ModelDefinitionException($"{where}: there is no such type in the model or the loaded assemblies.");
            else
            {
                foreach (var member in UsedMembers(view))
                    if (type.GetProperty(member) == null)
                        throw new ModelDefinitionException($"{where}: '{type.FullName}' has no property '{member}'.");
                CheckExpressions(view, type, _ => null, CustomFeaturesOf, where);
            }
        }
        CheckWorkflows(ui, model, repository.ServiceType);
    }

    private static void CheckModelEntity(UiEntityDefinition view, Type type, ModelAccess model, LookupFilters filters,
        Func<Type, IReadOnlyDictionary<string, UiCustomFeature>?> customFeaturesOf, string where)
    {
        var properties = model.PropertiesOf(type).ToDictionary(p => p.PropertyName);
        CheckExpressions(view, type, name => properties.TryGetValue(name, out var p) ? ModelAccess.ReferenceTarget(p) : null, customFeaturesOf, where);
        foreach (var feature in UsedMembers(view).Where(f => !view.CustomFeatures.ContainsKey(f)))
            if (!properties.ContainsKey(feature))
                throw new ModelDefinitionException($"{where}: the compiled model has no member '{feature}'.");
        foreach (var range in view.Rules.Select(r => r.Range).OfType<UiRangeRule>())
            foreach (var bound in new[] { range.Min, range.Max }.OfType<string>())
                try
                {
                    var p = properties[range.Feature].PropertyType;
                    Convert.ChangeType(bound, Nullable.GetUnderlyingType(p) ?? p, CultureInfo.InvariantCulture);
                }
                catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
                {
                    throw new ModelDefinitionException($"{where}, rule 'range:{range.Feature}': '{bound}' is no value of the feature.");
                }
        foreach (var (name, feature) in view.Features)
        {
            if (feature.Style.GetValueOrDefault(UiStyles.InitialValue) is { } initial
                && InitialValue(model, properties[name], InitialJson(initial)?.ToJsonString() ?? "null") is { } error)
                throw new ModelDefinitionException($"{where}, feature '{name}': initial value '{initial}' does not fit: {error}");
            if (feature.Lookup is not { } lookup || ModelAccess.ReferenceTarget(properties[name]) is not { } target)
                continue;
            if (lookup.Filter != null && filters.Find(target, lookup.Filter) == null)
                throw new ModelDefinitionException($"{where}, feature '{name}': no lookup filter '{lookup.Filter}' is registered (a layer's LookupFilter, or AddLookupFilter).");
            foreach (var f in LookupFeatures(lookup).Where(f => customFeaturesOf(target)?.ContainsKey(f) != true))
                if (model.PropertiesOf(target).All(p => p.PropertyName != f))
                    throw new ModelDefinitionException($"{where}, feature '{name}': the compiled model has no member '{f}'.");
        }
        foreach (var (name, lookup) in view.Lookups)
            foreach (var filter in lookup.FilterFeatures ?? [])
                if (InitialText(filter) is { } first && FilterValue(model, view, type, filter.Name, first) == null)
                    throw new ModelDefinitionException($"{where}, lookup '{name}', filter feature '{filter.Name}': initial value '{first}' does not fit.");
        foreach (var (name, lookup) in view.Lookups.Where(l => l.Value.Filter != null))
            if (filters.Find(type, lookup.Filter!) == null)
                throw new ModelDefinitionException($"{where}, lookup '{name}': no filter '{lookup.Filter}' is registered (a layer's LookupFilter, or AddLookupFilter).");
        foreach (var (name, lookup) in view.Lookups)
            foreach (var filter in (lookup.FilterFeatures ?? []).Where(f => f.Lookup?.Filter != null))
                if (ModelAccess.ReferenceTarget(properties[filter.Name]) is { } target && filters.Find(target, filter.Lookup!.Filter!) == null)
                    throw new ModelDefinitionException($"{where}, lookup '{name}', filter feature '{filter.Name}': no lookup filter '{filter.Lookup.Filter}' is registered (a layer's LookupFilter, or AddLookupFilter).");
    }

    /// <summary>
    /// Parses every expression of the entity's UI against its type: conditions, tests and custom features on the object,
    /// filter expressions on the objects to choose (a feature's lookup with the entity as its context).
    /// </summary>
    private static void CheckExpressions(UiEntityDefinition view, Type type, Func<string, Type?> targetOf,
        Func<Type, IReadOnlyDictionary<string, UiCustomFeature>?> customFeaturesOf, string where)
    {
        void Parse(Type on, string? expression, Type result, string at, Type? context = null)
        {
            if (expression != null && UiExpressions.Error(on, expression, result, context, customFeaturesOf(on)) is { } error)
                throw new ModelDefinitionException($"{at}: expression '{expression}' does not work: {error}");
        }
        void Commands(IReadOnlyDictionary<string, object?> style, string at)
        {
            foreach (var command in UiStyles.CollectionCommands)
                if (style.GetValueOrDefault(command) is string condition)
                    Parse(type, condition, typeof(bool), $"{at}, {command}");
        }
        void Items(IEnumerable<UiFormItem> items, string at)
        {
            foreach (var i in items)
            {
                Commands(i.Style, at);
                Parse(type, i.VisibilityCondition, typeof(bool), at);
                Parse(type, i.EditCondition, typeof(bool), at);
                if ((i.Section ?? i.Tile ?? i.Tabs) is { } part)
                {
                    Parse(type, part.VisibilityCondition, typeof(bool), at);
                    Parse(type, part.EditCondition, typeof(bool), at);
                }
                foreach (var when in i.Choose?.When ?? [])
                    Parse(type, when.Test, typeof(bool), at);
                if (i.Feature == null)
                    Items(Children(i), at);
            }
        }
        void Lookup(UiLookupDefinition? lookup, Type? on, string at, Type? context = null)
        {
            if (lookup == null || on == null) return;
            Parse(on, lookup.FilterExpression, typeof(bool), at, context);
            foreach (var filter in lookup.FilterFeatures ?? [])
                Lookup(filter.Lookup, on == type ? targetOf(filter.Name) : null, $"{at}, filter feature '{filter.Name}'");
        }

        foreach (var (name, custom) in view.CustomFeatures)
            Parse(type, custom.Expression, UiExpressions.TypeOf(custom), $"{where}, custom feature '{name}'");
        foreach (var (name, feature) in view.Features)
        {
            Parse(type, feature.EditCondition, typeof(bool), $"{where}, feature '{name}'");
            Commands(feature.Style, $"{where}, feature '{name}'");
            Lookup(feature.Lookup, targetOf(name), $"{where}, feature '{name}', lookup", context: type);
        }
        foreach (var (name, lookup) in view.Lookups)
            Lookup(lookup, type, $"{where}, lookup '{name}'");
        foreach (var (name, form) in view.Forms)
            Items(form.Items, $"{where}, form '{name}'");
        void MenuFilters(IEnumerable<UiMenuItem> items, string at)
        {
            foreach (var item in items)
            {
                Parse(typeof(object), item.Group?.Filter ?? item.Command?.Filter, typeof(bool), at);
                MenuFilters(item.Group?.Items ?? [], at);
            }
        }
        foreach (var (name, menu) in view.Menus)
            MenuFilters(menu.Items, $"{where}, menu '{name}'");
        foreach (var rule in view.Rules)
        {
            var at = $"{where}, rule '{rule.Name}'";
            Parse(type, rule.Filter, typeof(bool), at);
            Parse(type, rule.Expression, typeof(bool), at);
            Parse(type, rule.Fail, typeof(bool), at);
            foreach (var arg in rule.Args)
                Parse(type, arg, typeof(object), at);
        }
        foreach (var e in view.Events.Where(e => e.CascadeDelete != null))
            Parse(type, e.Condition, typeof(bool), $"{where}, event '{e.Name}'");
    }

    /// <summary>Every member name the entity's UI uses.</summary>
    private static IEnumerable<string> UsedMembers(UiEntityDefinition view)
        => view.Lists.Values.SelectMany(l => l.Columns.Concat(l.GroupBy).Concat(Features(l.OrderBy)))
            .Concat(view.Forms.Values.SelectMany(f => AllFeatures(f.Items)))
            .Concat(view.Lookups.Values.SelectMany(LookupFeatures))
            .Concat(view.Features.Keys)
            .Append(view.Style.GetValueOrDefault(UiStyles.Text) as string).OfType<string>();

    /// <summary>A type by its full name, from the loaded assemblies.</summary>
    private static Type? FindType(string fullName)
        => Type.GetType(fullName) ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(fullName)).FirstOrDefault(t => t != null);

    private static IEnumerable<string> LookupFeatures(UiLookupDefinition l)
        => (l.TextFilter ?? []).Concat((l.FilterFeatures ?? []).Select(f => f.Name)).Concat(Features(l.OrderBy));

    private static IEnumerable<string> Features(List<string>? orderBy) => (orderBy ?? []).Select(o => UiNames.ParseOrder(o).Field);

    private static IEnumerable<string> AllFeatures(IEnumerable<UiFormItem> items)
        => items.SelectMany(i => i.Feature != null ? [i.Feature] : AllFeatures(Children(i)));

    /// <summary>The items in a part, or in every branch of a choose.</summary>
    private static IEnumerable<UiFormItem> Children(UiFormItem i)
        => i.Choose is { } choose ? choose.When.SelectMany(w => w.Items).Concat(choose.Else ?? []) : (i.Section ?? i.Tile ?? i.Tabs)!.Items;

    /// <summary>Every feature a form can show (any branch), including those of the forms its sections refer to, with its placement.</summary>
    private static IEnumerable<UiFormItem> FormFeatures(UiEntityDefinition view, IEnumerable<UiFormItem> items)
        => items.SelectMany(i => i.Feature != null ? [i]
            : (i.Section ?? i.Tile ?? i.Tabs) is { Ref: { } form } ? FormFeatures(view, view.Forms[form].Items)
            : FormFeatures(view, Children(i)));

    /// <summary>Checks an initial value by setting it on a throwaway object; returns an error or null.</summary>
    private static string? InitialValue(ModelAccess model, MetaProperty p, string json)
    {
        try
        {
            var probe = Activator.CreateInstance(p.ClassType.IsAbstract ? p.PropertyType : p.ClassType)!;
            return ModelAccess.IsReference(p) ? (JsonNode.Parse(json)?.GetValue<int>() is null ? "expected an OID" : null)
                : model.SetValue(probe, p, JsonNode.Parse(json));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or MissingMethodException)
        {
            return e.Message;
        }
    }

    /// <summary>An initial value as JSON: YAML gives a number or boolean as such, and text as text (JSON or a plain string).</summary>
    private static JsonNode? InitialJson(object value)
    {
        if (value is not string text)
            return JsonSerializer.SerializeToNode(value);
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return JsonValue.Create(text); }
    }

    // ── Menu ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// A menu of an entity (a model entity by name, or any entity by its full name), else of its base entities, else
    /// of System.Object; without an entity, a menu of System.Object.
    /// </summary>
    /// <summary>A menu of an entity; with <paramref name="oid"/>, for that object: its Custom commands say whether they are available.</summary>
    private static async Task<IResult> Menu(string name, string? entity, int? oid, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var owner = Owner(ui, model, entity ?? Root);
        if (owner == null || FindMenu(ui, owner, name) is not var (menuOwner, menu))
            return Results.NotFound();
        BusinessObject? context = null;
        if (oid is { } id && (entity == null || model.FindClass(entity) is not { } classInfo || (context = await model.FindAsync(classInfo.Type, id, [])) == null))
            return Results.NotFound();
        return Results.Ok(new JsonObject
        {
            ["name"] = name,
            ["entity"] = menuOwner.FullName,
            ["style"] = Style(menu.Style),
            ["items"] = MenuItems(menu.Items, owner, ui, model, context),
        });
    }

    private const string Root = $"{UiNames.RootPackage}.{UiNames.RootEntity}";

    /// <summary>The entity a menu request names: a model entity by name, or any declared entity by its full name.</summary>
    private static UiEntityDefinition? Owner(UiRepository ui, ModelAccess model, string entity)
        => model.FindClass(entity) is { } classInfo ? ui.FindEntity(classInfo.Type) : ui.Source.Current.ByFullName.GetValueOrDefault(entity);

    /// <summary>A model entity holds its base entities' menus already; what it lacks comes from System.Object.</summary>
    private static (UiEntityDefinition Owner, UiMenuDefinition Menu)? FindMenu(UiRepository ui, UiEntityDefinition owner, string name)
    {
        if (owner.Menus.TryGetValue(name, out var menu))
            return (owner, menu);
        return ui.Source.Current.ByFullName.GetValueOrDefault(Root) is { } root && root.Menus.TryGetValue(name, out menu) ? (root, menu) : null;
    }

    /// <summary>Groups and commands, in priority order; references show the referred menu's items in their place.</summary>
    private static JsonArray MenuItems(List<UiMenuItem> items, UiEntityDefinition owner, UiRepository ui, ModelAccess model,
        BusinessObject? context)
    {
        var result = new List<(int Priority, JsonObject Json)>();
        foreach (var item in items)
        {
            if (item.Reference is { } reference)
            {
                var target = reference.Entity == null ? owner : Owner(ui, model, reference.Entity)!;
                var (_, menu) = FindMenu(ui, target, reference.Menu)!.Value;
                foreach (var node in MenuItems(menu.Items, target, ui, model, context))
                    result.Add((node!["priority"]?.GetValue<int>() ?? 0, (JsonObject)node.DeepClone()));
            }
            else if (item.Group is { } group)
            {
                if (!Shows(model, group.Filter))
                    continue;
                result.Add((group.Priority ?? 0, new JsonObject
                {
                    ["kind"] = "group",
                    ["priority"] = group.Priority ?? 0,
                    ["name"] = group.Name,
                    ["title"] = UiRepository.Resolve(group.Title, group.Name),
                    ["icon"] = group.Icon,
                    ["style"] = Style(group.Style),
                    ["items"] = MenuItems(group.Items, owner, ui, model, context),
                }));
            }
            else if (item.Command is { } hidden && !Shows(model, hidden.Filter))
                continue;
            else if (item.Command is { WorkflowType: "Custom" } custom)
                result.Add((custom.Priority ?? 0, CustomCommand(custom, owner, ui, model, context)));
            else if (item.Command is { } command)
            {
                var target = Owner(ui, model, command.WorkflowEntity!)!;
                var style = command.Style;
                result.Add((command.Priority ?? 0, new JsonObject
                {
                    ["kind"] = "command",
                    ["name"] = command.Name,
                    ["title"] = UiRepository.Resolve(command.Title, command.WorkflowType == "View"
                        ? UiRepository.Resolve(target.Texts.GetValueOrDefault(UiNames.Plural), target.Name)
                        : UiRepository.Resolve(target.Style.GetValueOrDefault(UiStyles.Title), target.Name)),
                    ["icon"] = command.Icon,
                    ["shortcut"] = command.Shortcut,
                    ["priority"] = command.Priority ?? 0,
                    ["style"] = Style(style),
                    ["workflowType"] = command.WorkflowType,
                    ["workflowEntity"] = command.WorkflowEntity,
                    ["open"] = command.WorkflowType == "View"
                        ? new JsonObject
                        {
                            ["list"] = command.WorkflowEntity,
                            ["name"] = style.GetValueOrDefault(UiStyles.List)?.ToString() ?? UiNames.CompleteList,
                            ["lookup"] = style.GetValueOrDefault(UiStyles.Lookup)?.ToString() ?? UiNames.DefaultLookup,
                        }
                        : new JsonObject
                        {
                            ["form"] = command.WorkflowEntity,
                            ["name"] = style.GetValueOrDefault(UiStyles.FormName)?.ToString() ?? UiNames.DefaultForm,
                            ["oid"] = "new",
                        },
                }));
            }
        }
        return new JsonArray([.. result.Select((x, i) => (x, i)).OrderByDescending(x => x.x.Priority).ThenBy(x => x.i).Select(x => (JsonNode)x.x.Json)]);
    }

    private static readonly object MenuContext = new();

    /// <summary>Whether a menu item's filter (an expression with <c>session</c>) lets it show.</summary>
    private static bool Shows(ModelAccess model, string? filter) => UiExpressions.Holds(MenuContext, filter, model.Session);

    /// <summary>
    /// A command that runs a workflow: for the object the menu is shown for (contextObject "this"; available only for a
    /// saved object that meets the workflow's condition), or for none.
    /// </summary>
    private static JsonObject CustomCommand(UiMenuCommand command, UiEntityDefinition owner, UiRepository ui, ModelAccess model,
        BusinessObject? context)
    {
        var forObject = command.ContextObject == "this";
        var on = command.WorkflowEntity == null ? owner : Owner(ui, model, command.WorkflowEntity)!;
        var entity = forObject && context != null ? ui.GetEntity(context.GetType()) : on;
        var available = (!forObject || context != null)
            && UiWorkflows.Find(entity, RootEntity(ui), command.WorkflowName!) is var (declaredOn, workflow)
            && ProgramOf(ui, model, declaredOn, workflow).IsAvailable(forObject ? context : null, model.Session);
        return new JsonObject
        {
            ["kind"] = "command",
            ["name"] = command.Name,
            ["title"] = UiRepository.Resolve(command.Title, command.Name),
            ["icon"] = command.Icon,
            ["shortcut"] = command.Shortcut,
            ["priority"] = command.Priority ?? 0,
            ["style"] = Style(command.Style),
            ["workflowType"] = command.WorkflowType,
            ["workflowEntity"] = on.FullName,
            ["run"] = new JsonObject { ["entity"] = entity.FullName, ["workflow"] = command.WorkflowName, ["forObject"] = forObject },
            ["available"] = available,
        };
    }

    /// <summary>Styles go to the client as they are, text keys resolved; several styles for one element are combined, later keys win.</summary>
    private static JsonObject Style(params IReadOnlyDictionary<string, object?>?[] styles)
    {
        var json = new JsonObject();
        foreach (var style in styles.OfType<IReadOnlyDictionary<string, object?>>())
            foreach (var (key, value) in style)
                json[key] = UiStyles.TextKeys.Contains(key) ? UiRepository.Resolve(value, "") : JsonSerializer.SerializeToNode(value);
        return json;
    }

    // ── List ──────────────────────────────────────────────────────────────────

    private static async Task<IResult> List(string entity, string? list, string? lookup, int? skip, int? take, string? q, string? orderBy,
        bool? mobile, HttpRequest request, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (Find(model, ui, entity) is not var (classInfo, view)
            || Pick(view.Lists, list ?? UiNames.CompleteList, l => l.Style, mobile) is not var (listName, definition)
            || view.Lookups.GetValueOrDefault(lookup ?? UiNames.DefaultLookup) is not { } finder)
            return Results.NotFound();
        return await ListPage(ui, model, classInfo.Type, view, definition, listName, finder, lookup ?? UiNames.DefaultLookup,
            Condition(ui, model, classInfo.Type, finder.FilterExpression), skip, take, q, orderBy, request);
    }

    /// <summary>
    /// The list or form of that name, or with <paramref name="mobile"/> (a small screen) the one its style
    /// <c>mobile-alternative</c> names; null if there is none.
    /// </summary>
    private static (string Name, T Definition)? Pick<T>(Dictionary<string, T> declared, string name, Func<T, Dictionary<string, object?>> styleOf, bool? mobile)
        => !declared.TryGetValue(name, out var definition) ? null
            : mobile == true && styleOf(definition).GetValueOrDefault(UiStyles.MobileAlternative)?.ToString() is { } other ? (other, declared[other])
            : (name, definition);

    /// <summary>
    /// The objects of a collection of an object, as a list of the target entity (style <c>list</c> of the collection,
    /// else <paramref name="list"/>, else "short"): only those whose reference points to the object, paged in the database.
    /// </summary>
    private static async Task<IResult> Collection(string entity, int oid, string feature, string? list, int? skip, int? take, string? orderBy,
        bool? mobile, HttpRequest request, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (Find(model, ui, entity) is not var (classInfo, _) || await model.FindAsync(classInfo.Type, oid, []) is not { } owner
            || model.PropertiesOf(owner.GetType()).FirstOrDefault(p => p.PropertyName == feature) is not NavigationPropertyInfo { InverseNavigation: { } inverse } collection)
            return Results.NotFound();
        var view = ui.GetEntity(collection.TargetType);
        var wanted = list ?? ui.GetStyle(collection, null).GetValueOrDefault(UiStyles.List)?.ToString() ?? UiNames.ShortList;
        if (Pick(view.Lists, wanted, l => l.Style, mobile) is not var (listName, definition))
            return Results.NotFound();
        var x = Expression.Parameter(collection.TargetType);
        var ofOwner = Expression.Lambda(Expression.Equal(Expression.Property(Expression.Property(x, inverse), nameof(BusinessObject.OID)),
            Expression.Constant(owner.OID)), x);
        return await ListPage(ui, model, collection.TargetType, view, definition, listName, new UiLookupDefinition(), UiNames.DefaultLookup,
            ofOwner, skip, take, null, orderBy, request);
    }

    /// <summary>One page of a list: its columns, ordered and filtered by the lookup and <paramref name="condition"/>, in the database.</summary>
    private static async Task<IResult> ListPage(UiRepository ui, ModelAccess model, Type type, UiEntityDefinition view, UiListDefinition definition,
        string listName, UiLookupDefinition finder, string lookupName, LambdaExpression? condition, int? skip, int? take, string? q, string? orderBy,
        HttpRequest request)
    {
        var pageSize = definition.Style.GetValueOrDefault(UiStyles.PageLength) is long length ? (int)length : DefaultPageSize;
        if (skip < 0 || take is < 1 or > MaxTake)
            return Problem(400, $"skip must be 0 or more and take between 1 and {MaxTake}.");
        if (Filled(request, q, model, view, type, finder, lookupName, out var filled, initial: true) is { } invalid)
            return Problem(400, invalid);

        var columns = definition.Columns.Select(name => ShownOf(model, view, type, name)).ToList();
        var sortable = definition.Style.GetValueOrDefault(UiStyles.Sortable) is not false;
        var order = definition.GroupBy.Select(g => (g, false)).ToList();
        if (orderBy != null)
        {
            var (field, descending) = UiNames.ParseOrder(orderBy);
            if (!sortable || columns.FirstOrDefault(c => c.Name == field) is not { } column
                || definition.ColumnStyles.GetValueOrDefault(field)?.GetValueOrDefault(UiStyles.Sortable) is false
                || (column.Property is { } p && (ModelAccess.IsReference(p) || p.PropertyType == typeof(LocalizedString))))
                return Problem(400, $"List '{listName}' of '{type.FullName}' cannot be sorted by '{orderBy}'.");
            order.Add((field, descending));
        }
        else
            order.AddRange(definition.OrderBy.Select(UiNames.ParseOrder));

        var (items, total) = await model.QueryAsync(type, new ModelAccess.Query(
            Filter(ui, type, finder), finder.TextFilter ?? [], q, filled, order,
            columns.Where(c => c.IsReference).Select(c => c.Name), skip ?? 0, take ?? pageSize)
            {
                Condition = condition,
                Computed = Computed(model, view, type, columns, order, filled),
            });

        return Results.Ok(new JsonObject
        {
            ["entity"] = type.FullName,
            ["list"] = listName,
            ["lookup"] = lookupName,
            ["title"] = UiRepository.Resolve(definition.Style.GetValueOrDefault(UiStyles.Title) ?? view.Texts.GetValueOrDefault(UiNames.Plural), type.Name),
            ["sortable"] = sortable,
            ["searchable"] = finder.TextFilter is { Count: > 0 },
            ["filters"] = await FiltersWithValues(ui, model, type, finder, filled),
            ["texts"] = new JsonObject
            {
                ["search"] = ui.GetMessage(UiMessages.Search),
                ["filter"] = ui.GetMessage(UiMessages.Filter),
                ["removeFilter"] = ui.GetMessage(UiMessages.RemoveFilter),
                ["clear"] = ui.GetMessage(UiMessages.ClearSearch),
            },
            ["groupBy"] = new JsonArray([.. definition.GroupBy.Select(g => (JsonNode)g)]),
            ["pageSize"] = pageSize,
            ["total"] = total,
            ["style"] = Style(definition.Style),
            ["columns"] = new JsonArray([.. columns.Select(c => Describe(ui, c, null, definition.ColumnStyles.GetValueOrDefault(c.Name)))]),
            ["rows"] = new JsonArray([.. items.Select(item => Row(ui, model, item, columns))]),
        });
    }

    /// <summary>A row of a list or of choices; the values of custom features come computed with the query.</summary>
    private static JsonObject Row(UiRepository ui, ModelAccess model, ModelAccess.Found found, IEnumerable<Shown> columns) => new()
    {
        ["entity"] = model.ClassOf(found.Item).Type.FullName,
        ["oid"] = found.Item.OID,
        ["version"] = model.VersionOf(found.Item),
        ["text"] = ui.GetDisplayText(found.Item),
        ["values"] = new JsonObject(columns.Select(c => KeyValuePair.Create(c.Name,
            c.Custom != null ? ModelAccess.ScalarToJson(found.Values[c.Name]) : FieldValue(ui, model, found.Item, c)))),
    };

    /// <summary>The custom features a list query shows, orders or filters by, computed in the database; null if there are none.</summary>
    private static ModelAccess.Computed? Computed(ModelAccess model, UiEntityDefinition view, Type type, IEnumerable<Shown> columns,
        IEnumerable<(string Field, bool Descending)> order, IEnumerable<(string Field, object Value)> filled)
    {
        var names = columns.Select(c => c.Name).Concat(order.Select(o => o.Field)).Concat(filled.Select(f => f.Field))
            .Where(view.CustomFeatures.ContainsKey).ToList();
        if (names.Count == 0)
            return null;
        var (it, values) = UiExpressions.Computed(type, names, view.CustomFeatures, model.Session);
        return new ModelAccess.Computed(it, values);
    }

    /// <summary>A feature the endpoints show: a property of the model, or a custom feature computed on the object.</summary>
    private sealed record Shown(string Name, MetaProperty? Property, UiCustomFeature? Custom)
    {
        public bool IsReference => Property != null && ModelAccess.IsReference(Property);
    }

    private static Shown ShownOf(ModelAccess model, UiEntityDefinition view, Type type, string name)
        => view.CustomFeatures.TryGetValue(name, out var custom) ? new(name, null, custom) : new(name, model.Property(type, name), null);

    private static (Core.Model.Metadata.ClassInfo, UiEntityDefinition)? Find(ModelAccess model, UiRepository ui, string entity)
        => model.FindClass(entity) is { } classInfo && ui.FindEntity(classInfo.Type) is { } view ? (classInfo, view) : null;

    // ── Form ──────────────────────────────────────────────────────────────────

    /// <summary>With <paramref name="mobile"/>, maybe the form's mobile alternative; the answer names the form to save and evaluate with.</summary>
    private static async Task<IResult> GetForm(string entity, string oid, string? form, string? parent, int? parentOid, string? habitat,
        bool? mobile, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var loaded = await Load(ui, model, entity, oid, form, forSave: false, Parent.Of(parent, parentOid, habitat), mobile);
        return loaded.Error ?? Results.Ok(Form(ui, model, loaded.Item!, loaded.Name!, loaded.Form!));
    }

    /// <summary>
    /// Saves the values of a form. With <paramref name="version"/> (of the form the user sees) only if nobody else saved the
    /// object since: else 409 with a conflict (see <see cref="Changed"/>).
    /// </summary>
    private static async Task<IResult> SaveForm(string entity, string oid, string? form, string? parent, int? parentOid, string? habitat,
        bool? acceptWarnings, int? version, JsonObject values, UiRepository ui,
        ISessionFactory sessions)
    {
        using var session = sessions.Create();
        session.AcceptWarnings = acceptWarnings == true;
        var model = new ModelAccess(session);
        var (item, name, definition, error) = await Load(ui, model, entity, oid, form, forSave: true, Parent.Of(parent, parentOid, habitat));
        if (error != null)
            return version != null && await IsGone(ui, model, entity, oid) ? Gone(ui) : error;
        if (oid != "new" && !model.Expect(item!, version))
            return Changed(ui, item!, model.VersionOf(item!), UiMessages.ChangedMeanwhile, UiMessages.Overwrite);

        var errors = await SetValues(ui, model, item!, definition!, values);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        try
        {
            await session.CommitAsync();
        }
        catch (RuleException e)
        {
            return RulesBroken(ui, model, item!, e, inForm: true);
        }
        catch (DbUpdateConcurrencyException e) when (version != null && IsAbout(e, item!))
        {
            return await ConflictNow(ui, sessions, item!, UiMessages.ChangedMeanwhile, UiMessages.Overwrite);
        }
        catch (DbUpdateException e)
        {
            return Problem(409, e.InnerException?.Message ?? e.Message);
        }
        var result = Form(ui, model, item!, name!, definition!);
        return oid == "new" ? Results.Created($"{entity}/{item!.OID}", result) : Results.Ok(result);
    }

    /// <summary>Sets the values of a form that was confirmed and checks what it shows then; returns the errors by feature.</summary>
    private static async Task<Dictionary<string, string[]>> SetValues(UiRepository ui, ModelAccess model, object item, UiFormDefinition form, JsonObject values)
    {
        var view = ui.GetEntity(item.GetType());
        var errors = new Dictionary<string, string[]>();
        var changed = await Apply(ui, model, item, view, form, values, errors);

        // Conditions see the new values: what is hidden or not editable now must not have been changed, and only
        // what the form shows now must be valid.
        var shown = Placements(ui, model, item, view, form.Items, readOnly: false).ToList();
        foreach (var feature in changed.Where(c => !shown.Any(s => s.Placement.Feature == c && s.Editable)))
            errors[feature] = [ui.GetMessage(UiMessages.ReadOnly)];
        foreach (var (placement, _, _) in shown.Where(s => !errors.ContainsKey(s.Placement.Feature!) && !view.CustomFeatures.ContainsKey(s.Placement.Feature!)))
            if (Validate(ui, item, model.Property(item.GetType(), placement.Feature!), placement) is { } message)
                errors[placement.Feature!] = [message];
        return errors;
    }

    /// <summary>Sets the initial values the UI gives the features of a new object.</summary>
    private static void SetInitialValues(ModelAccess model, UiEntityDefinition view, object item, string[]? alreadySet = null)
    {
        foreach (var (name, feature) in view.Features)
            if (feature.Style.GetValueOrDefault(UiStyles.InitialValue) is { } initial && alreadySet?.Contains(name) != true)
                model.SetValue(item, model.Property(item.GetType(), name), InitialJson(initial));
    }

    /// <summary>A view model is always new: nothing of it is saved.</summary>
    private static bool IsNew(object item) => item is not BusinessObject { OID: not 0 };

    /// <summary>
    /// The form as it would be with the values set, without saving anything: conditions and custom features see the
    /// unsaved values, so the client shows what they change while the user types.
    /// </summary>
    private static async Task<IResult> EvaluateForm(string entity, string oid, string? form, string? parent, int? parentOid, string? habitat,
        JsonObject values, UiRepository ui,
        ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var (item, name, definition, error) = await Load(ui, model, entity, oid, form, forSave: false, Parent.Of(parent, parentOid, habitat));
        if (error != null)
            return error;
        // The session is never committed, so the changes go away with it.
        await Apply(ui, model, item!, ui.GetEntity(item!.GetType()), definition!, values, []);
        return Results.Ok(Form(ui, model, item!, name!, definition!));
    }

    /// <summary>Sets the values of features the form places (in any branch); returns the names set, errors go to <paramref name="errors"/>.</summary>
    private static async Task<List<string>> Apply(UiRepository ui, ModelAccess model, object item, UiEntityDefinition view,
        UiFormDefinition form, JsonObject values, Dictionary<string, string[]> errors)
    {
        var known = FormFeatures(view, form.Items)
            .GroupBy(i => i.Feature!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var set = new List<string>();
        foreach (var (key, value) in values)
        {
            if (!known.TryGetValue(key, out var placement))
                errors[key] = [ui.GetMessage(UiMessages.NotAFeature)];
            else if (view.CustomFeatures.ContainsKey(placement.Feature!))
                errors[placement.Feature!] = [ui.GetMessage(UiMessages.ReadOnly)];
            else if (await SetField(ui, model, item, model.Property(item.GetType(), placement.Feature!), placement, value) is { } message)
                errors[placement.Feature!] = [message];
            else
                set.Add(placement.Feature!);
        }
        return set;
    }

    /// <summary>The features a form shows for the object as it is (conditions and choose applied), and whether each is editable.</summary>
    private static IEnumerable<(UiFormItem Placement, bool Editable, bool InReadOnlyPart)> Placements(UiRepository ui, ModelAccess model, object item,
        UiEntityDefinition view, IEnumerable<UiFormItem> items, bool readOnly)
    {
        foreach (var i in items)
        {
            if (i.Choose is { } choose)
            {
                foreach (var shown in Placements(ui, model, item, view, Branch(ui, model, item, choose), readOnly))
                    yield return shown;
                continue;
            }
            if (i.Feature != null)
            {
                if (Holds(ui, model, item, i.VisibilityCondition))
                    yield return (i, !readOnly && Editable(ui, model, ShownOf(model, view, item.GetType(), i.Feature), i, item), readOnly);
                continue;
            }
            var part = (i.Section ?? i.Tile ?? i.Tabs)!;
            if (!Holds(ui, model, item, part.VisibilityCondition))
                continue;
            foreach (var shown in Placements(ui, model, item, view, part.Ref == null ? part.Items : view.Forms[part.Ref].Items,
                         readOnly || !Holds(ui, model, item, part.EditCondition)))
                yield return shown;
        }
    }

    /// <summary>Whether a condition holds for the object, with the request's session and the entity's custom features.</summary>
    private static bool Holds(UiRepository ui, ModelAccess model, object item, string? condition)
        => UiExpressions.Holds(item, condition, model.Session, ui.FindEntity(item.GetType())?.CustomFeatures);

    /// <summary>A filter expression on <paramref name="type"/> for the database, with <paramref name="context"/> as its <c>context</c>.</summary>
    private static LambdaExpression? Condition(UiRepository ui, ModelAccess model, Type type, string? expression, object? context = null)
        => expression == null ? null : UiExpressions.Filter(type, expression, context, model.Session, ui.FindEntity(type)?.CustomFeatures);

    private static List<UiFormItem> Branch(UiRepository ui, ModelAccess model, object item, UiChoose choose)
        => choose.When.FirstOrDefault(w => Holds(ui, model, item, w.Test))?.Items ?? choose.Else ?? [];

    /// <summary>Whether a placed feature can be edited now: a property, not read-only, its edit conditions true.</summary>
    private static bool Editable(UiRepository ui, ModelAccess model, Shown shown, UiFormItem placement, object item)
        => shown.Property is { } p && !ReadOnly(ui, p, placement, IsNew(item))
           && Holds(ui, model, item, placement.EditCondition) && Holds(ui, model, item, ui.GetFeature(p).EditCondition);

    /// <summary>Whether a placed feature is read-only: the placement's edit mode, else the feature's; "add" allows new objects only.</summary>
    private static bool ReadOnly(UiRepository ui, MetaProperty p, UiFormItem? placement, bool isNew)
        => p is PrincipalPropertyInfo or NavigationPropertyInfo || (placement?.Edit ?? ui.GetFeature(p).Edit) switch { "none" => true, "add" => !isNew, _ => false };

    /// <summary>Sets a form feature; read-only features, values outside the lookup's items and references outside its filter are refused.</summary>
    private static async Task<string?> SetField(UiRepository ui, ModelAccess model, object item, MetaProperty p, UiFormItem placement, JsonNode? value)
    {
        if (ReadOnly(ui, p, placement, IsNew(item)))
            return ui.GetMessage(UiMessages.ReadOnly);
        if (model.SetValue(item, p, value, ui.GetMessage(UiMessages.NotFound)) is { } error)
            return error;
        if (ui.GetFeature(p).Lookup?.Items is { } items && ModelAccess.Value(item, p) is { } chosen
            && !items.Contains(Convert.ToString(chosen, CultureInfo.InvariantCulture) ?? ""))
            return ui.GetMessage(UiMessages.NotAChoice, $"'{chosen}'");
        if (p is ReferencePropertyInfo reference && ModelAccess.Value(item, p) is BusinessObject target
            && ChoicesOf(ui, p).Lookup is var lookup && (lookup.Filter != null || lookup.FilterExpression != null)
            && !await model.PassesAsync(reference.TargetType, target.OID, Filter(ui, reference.TargetType, lookup),
                Condition(ui, model, reference.TargetType, lookup.FilterExpression, item)))
            return ui.GetMessage(UiMessages.NotAChoice, $"{reference.TargetType.Name} {target.OID}");
        return null;
    }

    /// <summary>
    /// Deletes an object; from a collection (parent, parentOid, habitat), only while its delete-command allows it. With
    /// <paramref name="version"/> only if nobody else saved it since, as in <see cref="SaveForm"/>.
    /// </summary>
    private static async Task<IResult> Delete(string entity, int oid, string? parent, int? parentOid, string? habitat, bool? acceptWarnings,
        int? version, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        session.AcceptWarnings = acceptWarnings == true;
        var model = new ModelAccess(session);
        var id = oid.ToString(CultureInfo.InvariantCulture);
        var (item, _, _, error) = await Load(ui, model, entity, id, null, forSave: false);
        if (error != null)
            return version != null && await IsGone(ui, model, entity, id) ? Gone(ui) : error;
        if (Parent.Of(parent, parentOid, habitat) is { } from)
        {
            if (model.FindClass(from.Entity) is not { } parentClass || await model.FindAsync(parentClass.Type, from.Oid, []) is not { } owner
                || model.PropertiesOf(owner.GetType()).FirstOrDefault(p => p.PropertyName == from.Habitat) is not NavigationPropertyInfo { InverseNavigation: { } inverse } collection
                || !ReferenceEquals(item!.GetType().GetProperty(inverse)?.GetValue(item), owner))
                return Results.NotFound();
            if (!Permits(ui, model, owner, collection, UiStyles.DeleteCommand, false))
                return Problem(403, ui.GetMessage(UiMessages.NotPermitted));
        }

        if (!model.Expect(item!, version))
            return Changed(ui, item!, model.VersionOf(item!), UiMessages.ChangedBeforeDelete, UiMessages.DeleteAnyway);

        session.Broker.Delete(item!);
        try
        {
            await session.CommitAsync();
        }
        catch (RuleException e)
        {
            return RulesBroken(ui, model, item!, e, inForm: false);
        }
        catch (DbUpdateConcurrencyException e) when (version != null && IsAbout(e, item!))
        {
            return await ConflictNow(ui, sessions, item!, UiMessages.ChangedBeforeDelete, UiMessages.DeleteAnyway);
        }
        catch (DbUpdateException e)
        {
            return Problem(409, e.InnerException?.Message ?? e.Message);
        }
        return Results.NoContent();
    }

    /// <summary>
    /// Loads the object ("new" creates one with its initial values) with the references the forms show and picks
    /// the form, or returns the error result.
    /// </summary>
    /// <summary>
    /// Puts a new object into the collection of its parent: sets the reference that points back to the parent, once
    /// a form of the parent lets the user add to the collection.
    /// </summary>
    private static async Task<IResult?> AddTo(UiRepository ui, ModelAccess model, BusinessObject item, Parent parent)
    {
        if (model.FindClass(parent.Entity) is not { } parentClass || await model.FindAsync(parentClass.Type, parent.Oid, []) is not { } owner
            || model.PropertiesOf(owner.GetType()).FirstOrDefault(p => p.PropertyName == parent.Habitat) is not NavigationPropertyInfo { InverseNavigation: { } inverse } collection
            || !collection.TargetType.IsInstanceOfType(item))
            return Results.NotFound();
        if (!Permits(ui, model, owner, collection, UiStyles.AddCommand, true))
            return Problem(409, ui.GetMessage(UiMessages.NotAvailable));
        item.GetType().GetProperty(inverse)!.SetValue(item, owner);
        return null;
    }

    /// <summary>The object a new object is added to: its collection <see cref="Habitat"/> (from the query: parent, parentOid, habitat).</summary>
    private sealed record Parent(string Entity, int Oid, string Habitat)
    {
        public static Parent? Of(string? entity, int? oid, string? habitat)
            => entity != null && oid != null && habitat != null ? new Parent(entity, oid.Value, habitat) : null;
    }

    private static async Task<(BusinessObject? Item, string? Name, UiFormDefinition? Form, IResult? Error)> Load(UiRepository ui,
        ModelAccess model, string entity, string oid, string? formName, bool forSave, Parent? parent = null,
        bool? mobile = null)
    {
        if (Find(model, ui, entity) is not var (classInfo, view))
            return (null, null, null, Results.NotFound());

        BusinessObject item;
        if (oid == "new")
        {
            if (classInfo.Type.IsAbstract)
                return (null, null, null, Problem(400, $"'{entity}' is abstract; create a derived entity instead."));
            // Only a save adds the object to the session; showing an empty form must not.
            item = forSave ? model.Create(classInfo.Type) : model.New(classInfo.Type);
            SetInitialValues(model, view, item);
            if (parent != null && await AddTo(ui, model, item, parent) is { } refused)
                return (null, null, null, refused);
        }
        else
        {
            if (!int.TryParse(oid, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                return (null, null, null, Results.NotFound());
            // References of every form of the entity: which form applies is only known once the object's type is.
            var references = view.Forms.Values.SelectMany(f => AllFeatures(f.Items)).Distinct()
                .Where(f => !view.CustomFeatures.ContainsKey(f) && ModelAccess.IsReference(model.Property(classInfo.Type, f)));
            if (await model.FindAsync(classInfo.Type, id, references) is not { } found)
                return (null, null, null, Results.NotFound());
            item = found;
            view = ui.GetEntity(item.GetType());
        }

        return Pick(view.Forms, formName ?? UiNames.DefaultForm, f => f.Style, mobile) is var (shown, form)
            ? (item, shown, form, null) : (null, null, null, Results.NotFound());
    }

    private static JsonObject Form(UiRepository ui, ModelAccess model, object item, string name, UiFormDefinition form)
    {
        var view = ui.GetEntity(item.GetType());
        var isNew = IsNew(item);
        return new JsonObject
        {
            ["entity"] = item.GetType().FullName,
            ["form"] = name,
            ["oid"] = isNew ? null : ((BusinessObject)item).OID,
            // Goes back with a save or delete, which then refuses if someone else saved the object in the meantime.
            ["version"] = isNew ? null : model.VersionOf((BusinessObject)item),
            ["title"] = UiRepository.Resolve(form.Style.GetValueOrDefault(UiStyles.Title) ?? view.Style.GetValueOrDefault(UiStyles.Title), view.Name),
            ["text"] = isNew ? null : ui.GetDisplayText(item),
            ["style"] = Style(form.Style),
            ["entityStyle"] = Style(view.Style),
            // Conditions or custom features: the client asks again (evaluate) when values change.
            ["dynamic"] = Dynamic(view, form.Items, []),
            ["items"] = FormItems(ui, model, item, view, form.Items, isNew, readOnly: false),
        };
    }

    /// <summary>Whether what the form shows depends on the object's values: conditions, choose or custom features that update.</summary>
    private static bool Dynamic(UiEntityDefinition view, IEnumerable<UiFormItem> items, HashSet<string> seen)
        => items.Any(i => i.Choose != null || i.VisibilityCondition != null || i.EditCondition != null
            || (i.Feature != null && (Updates(view, i) || view.Features.GetValueOrDefault(i.Feature)?.EditCondition != null))
            || ((i.Section ?? i.Tile ?? i.Tabs) is { } part && (part.VisibilityCondition != null || part.EditCondition != null
                || (part.Ref == null ? Dynamic(view, part.Items, seen) : seen.Add(part.Ref) && Dynamic(view, view.Forms[part.Ref].Items, seen)))));

    /// <summary>Whether a placed custom feature is computed again on every change: auto-update of the placement, else of the feature.</summary>
    private static bool Updates(UiEntityDefinition view, UiFormItem placement)
        => view.CustomFeatures.TryGetValue(placement.Feature!, out var custom)
           && (placement.Style.GetValueOrDefault(UiStyles.AutoUpdate) ?? custom.Style.GetValueOrDefault(UiStyles.AutoUpdate)) is not false;

    /// <summary>
    /// A form's items in order, as the object is now: hidden ones left out, a choose replaced by its branch, a section
    /// that refers to another form with that form's items.
    /// </summary>
    private static JsonArray FormItems(UiRepository ui, ModelAccess model, object item, UiEntityDefinition view,
        List<UiFormItem> items, bool isNew, bool readOnly)
        => new([.. items.SelectMany(i => FormItem(ui, model, item, view, i, isNew, readOnly))]);

    private static IEnumerable<JsonNode> FormItem(UiRepository ui, ModelAccess model, object item, UiEntityDefinition view,
        UiFormItem i, bool isNew, bool readOnly)
    {
        if (i.Choose is { } choose)
            return Branch(ui, model, item, choose).SelectMany(b => FormItem(ui, model, item, view, b, isNew, readOnly));
        if (i.Feature != null)
        {
            if (!Holds(ui, model, item, i.VisibilityCondition))
                return [];
            var shown = ShownOf(model, view, item.GetType(), i.Feature);
            var feature = Describe(ui, shown, i, i.Style, isNew);
            if (readOnly || !Editable(ui, model, shown, i, item))
                feature["readOnly"] = true;
            feature["kind"] = "feature";
            if (shown.Property is NavigationPropertyInfo collection)
                feature["collection"] = CollectionOf(ui, model, item, collection, i, readOnly);
            // An editable localized text in several languages: all of them, by code; read-only, the current one.
            else if (UiLanguages.Many && (bool?)feature["readOnly"] != true && ModelAccess.Value(item, shown.Property!) is LocalizedString text)
            {
                feature["languages"] = UiLanguages.Describe(ui);
                feature["value"] = UiLanguages.ToJson(text);
            }
            else
                feature["value"] = FieldValue(ui, model, item, shown);
            return [feature];
        }
        var (kind, part) = i.Section != null ? ("section", i.Section) : i.Tile != null ? ("tile", i.Tile) : ("tabs", i.Tabs!);
        if (!Holds(ui, model, item, part.VisibilityCondition))
            return [];
        return [new JsonObject
        {
            ["kind"] = kind,
            ["name"] = part.Name,
            ["ref"] = part.Ref,
            ["title"] = UiRepository.Resolve(part.Style.GetValueOrDefault(UiStyles.Title), ""),
            ["style"] = Style(part.Style),
            ["items"] = FormItems(ui, model, item, view, part.Ref == null ? part.Items : view.Forms[part.Ref].Items, isNew,
                readOnly || !Holds(ui, model, item, part.EditCondition)),
        }];
    }

    /// <summary>
    /// How a form shows a collection: the target's list (its rows come from the collection endpoint, page by page) and
    /// what the user may do. Adding and deleting need a saved object and a form that is not read-only there; each
    /// command is a style of the placement or the feature: true, false or an expression on the object.
    /// </summary>
    private static JsonObject CollectionOf(UiRepository ui, ModelAccess model, object item, NavigationPropertyInfo collection,
        UiFormItem placement, bool readOnly)
    {
        var style = ui.GetStyle(collection, placement.Style);
        bool Allowed(string command, bool fallback) => Allows(ui, model, item, style, command, fallback);
        var changeable = !readOnly && !IsNew(item);
        return new JsonObject
        {
            ["list"] = style.GetValueOrDefault(UiStyles.List)?.ToString() ?? UiNames.ShortList,
            ["add"] = changeable && Allowed(UiStyles.AddCommand, true),
            ["edit"] = !IsNew(item) && Allowed(UiStyles.EditCommand, true),
            ["delete"] = changeable && Allowed(UiStyles.DeleteCommand, false),
            ["addForm"] = style.GetValueOrDefault(UiStyles.AddForm)?.ToString(),
            ["editForm"] = style.GetValueOrDefault(UiStyles.EditForm)?.ToString(),
            ["texts"] = new JsonObject
            {
                ["new"] = ui.GetMessage(UiMessages.New),
                ["deleteQuestion"] = ui.GetMessage(UiMessages.DeleteQuestion),
                ["yes"] = ui.GetMessage(UiMessages.Yes),
                ["no"] = ui.GetMessage(UiMessages.No),
            },
        };
    }

    /// <summary>Whether a collection command is allowed for the object: its style is true, false or an expression on the object.</summary>
    /// <summary>
    /// Whether a form of <paramref name="owner"/> shows the collection where it can be changed and lets the user run
    /// <paramref name="command"/> there, as the form shows it: any form, since the client may open each by name.
    /// </summary>
    private static bool Permits(UiRepository ui, ModelAccess model, BusinessObject owner, NavigationPropertyInfo collection, string command,
        bool fallback)
    {
        var view = ui.GetEntity(owner.GetType());
        return view.Forms.Values.Any(form => Placements(ui, model, owner, view, form.Items, readOnly: false).Any(s =>
            s.Placement.Feature == collection.PropertyName && !s.InReadOnlyPart
            && Allows(ui, model, owner, ui.GetStyle(collection, s.Placement.Style), command, fallback)));
    }

    private static bool Allows(UiRepository ui, ModelAccess model, object item, IReadOnlyDictionary<string, object?> style, string command,
        bool fallback) => style.GetValueOrDefault(command) switch
    {
        bool allowed => allowed,
        string condition => Holds(ui, model, item, condition),
        _ => fallback,
    };

    // ── Lookup ────────────────────────────────────────────────────────────────

    /// <summary>Objects found by a named lookup of the entity, shown with its list, or with <paramref name="list"/>.</summary>
    private static async Task<IResult> Lookup(string entity, string? lookup, string? list, string? q, int? take,
        HttpRequest request, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (Find(model, ui, entity) is not var (classInfo, view)
            || view.Lookups.GetValueOrDefault(lookup ?? UiNames.DefaultLookup) is not { } definition)
            return Results.NotFound();
        return await Choose(ui, model, classInfo.Type, view, definition, lookup ?? UiNames.DefaultLookup, list, q, take, request, context: null);
    }

    /// <summary>
    /// Choices for a feature of the entity: for a reference, the objects its lookup finds (what the lookup leaves out
    /// comes from the target's default lookup), shown with its list; for a value feature, its lookup's items. With
    /// <paramref name="lookup"/>, the choices for the filter feature of that lookup of the entity. <paramref name="oid"/>
    /// names the object the choice is made for: the <c>context</c> of a filter expression (else a new object).
    /// </summary>
    private static async Task<IResult> Choices(string entity, string feature, string? lookup, int? oid, string? q, int? take,
        HttpRequest request, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (model.TypeOf(entity) is not { } type || ui.FindEntity(type) is not { } view
            || model.PropertiesOf(type).FirstOrDefault(p => p.PropertyName == feature) is not { } p)
            return Results.NotFound();

        UiLookupDefinition? own;
        IReadOnlyDictionary<string, object?> style;
        if (lookup == null)
            (own, style) = (ui.GetFeature(p).Lookup, ui.GetFeature(p).Style);
        else if (view.Lookups.GetValueOrDefault(lookup)?.FilterFeatures?.FirstOrDefault(f => f.Name == feature) is { } filter)
            (own, style) = (filter.Lookup, ui.GetStyle(p, filter.Style));
        else
            return Results.NotFound();

        if (own?.Items is { } values)
            return Results.Ok(new JsonObject
            {
                ["entity"] = view.FullName,
                ["feature"] = feature,
                ["items"] = new JsonArray([.. values.Select(v => (JsonNode)new JsonObject { ["value"] = v, ["text"] = v })]),
            });
        if (p is not ReferencePropertyInfo || ModelAccess.ReferenceTarget(p) is not { } targetType)
            return Results.NotFound();
        var (effective, list) = Effective(ui, targetType, own, style);
        object? context = null;
        if (lookup == null && effective.FilterExpression != null)
            context = oid is { } id && typeof(BusinessObject).IsAssignableFrom(type) ? await model.FindAsync(type, id, []) : null;
        if (lookup == null && effective.FilterExpression != null && context == null && !type.IsAbstract)
            context = Activator.CreateInstance(type);
        return await Choose(ui, model, targetType, ui.GetEntity(targetType), effective,
            lookup == null ? $"{entity}.{feature}" : $"{entity}/{lookup}.{feature}", list, q, take, request, context);
    }

    /// <summary>The effective lookup of a reference feature and the list that shows its choices.</summary>
    private static (UiLookupDefinition Lookup, string? List) ChoicesOf(UiRepository ui, MetaProperty reference)
        => Effective(ui, ModelAccess.ReferenceTarget(reference)!, ui.GetFeature(reference).Lookup, ui.GetFeature(reference).Style);

    private static (UiLookupDefinition Lookup, string? List) Effective(UiRepository ui, Type target, UiLookupDefinition? own,
        IReadOnlyDictionary<string, object?> style)
    {
        var fallback = ui.GetEntity(target).Lookups[UiNames.DefaultLookup];
        var lookup = own == null ? fallback : new UiLookupDefinition
        {
            Style = own.Style.Count > 0 ? own.Style : fallback.Style,
            Filter = own.Filter ?? fallback.Filter,
            FilterExpression = own.FilterExpression ?? fallback.FilterExpression,
            TextFilter = own.TextFilter ?? fallback.TextFilter,
            FilterFeatures = own.FilterFeatures ?? fallback.FilterFeatures,
            OrderBy = own.OrderBy ?? fallback.OrderBy,
        };
        return (lookup, style.GetValueOrDefault(UiStyles.List)?.ToString());
    }

    private static async Task<IResult> Choose(UiRepository ui, ModelAccess model, Type type, UiEntityDefinition view,
        UiLookupDefinition lookup, string lookupName, string? list, string? q, int? take, HttpRequest request, object? context)
    {
        if (take is < 1 or > MaxTake)
            return Problem(400, $"take must be between 1 and {MaxTake}.");
        var listName = list ?? lookup.Style.GetValueOrDefault(UiStyles.List)?.ToString() ?? UiNames.ShortList;
        if (view.Lists.GetValueOrDefault(listName) is not { } shown)
            return Results.NotFound();
        if (Filled(request, q, model, view, type, lookup, lookupName, out var filled) is { } invalid)
            return Problem(400, invalid);

        var columns = shown.Columns.Select(name => ShownOf(model, view, type, name)).ToList();
        var text = view.Style.GetValueOrDefault(UiStyles.Text) as string;
        var order = (lookup.OrderBy ?? (shown.OrderBy.Count > 0 ? shown.OrderBy : null))?.Select(UiNames.ParseOrder).ToList()
            ?? (text != null && !type.IsAssignableTo(typeof(IOrdered)) && model.Property(type, text).PropertyType == typeof(string) ? [(text, false)] : []);
        var (items, total) = await model.QueryAsync(type, new ModelAccess.Query(
            Filter(ui, type, lookup), lookup.TextFilter ?? [], q, filled, order,
            columns.Where(c => c.IsReference).Select(c => c.Name), 0, take ?? DefaultPageSize)
            {
                Condition = Condition(ui, model, type, lookup.FilterExpression, context),
                Computed = Computed(model, view, type, columns, order, filled),
            });

        return Results.Ok(new JsonObject
        {
            ["entity"] = view.FullName,
            ["lookup"] = lookupName,
            ["list"] = listName,
            ["searchable"] = lookup.TextFilter is { Count: > 0 },
            ["filters"] = Filters(ui, model, type, lookup),
            ["total"] = total,
            ["style"] = Style(lookup.Style),
            ["columns"] = new JsonArray([.. columns.Select(c => Describe(ui, c, null, shown.ColumnStyles.GetValueOrDefault(c.Name)))]),
            ["items"] = new JsonArray([.. items.Select(item => Row(ui, model, item, columns))]),
        });
    }

    private static Delegate? Filter(UiRepository ui, Type type, UiLookupDefinition lookup)
        => lookup.Filter == null ? null : ui.LookupFilters.Find(type, lookup.Filter);

    /// <summary>The filter features of a lookup, described like columns, for the client to build inputs from.</summary>
    private static JsonArray Filters(UiRepository ui, ModelAccess model, Type type, UiLookupDefinition lookup)
        => new([.. (lookup.FilterFeatures ?? []).Select(f =>
        {
            var filter = Describe(ui, ShownOf(model, ui.GetEntity(type), type, f.Name), new UiFormItem { Feature = f.Name, Gui = f.Gui, Edit = "" }, f.Style);
            filter["readOnly"] = false;   // a filter input is never read-only, even for a custom feature
            return (JsonNode)filter;
        })]);

    /// <summary>
    /// The filter features of a list with the value each filters by (a reference with its text), so the client can show
    /// them for a link, too; "initial" marks one that filters unless the request says otherwise.
    /// </summary>
    private static async Task<JsonArray> FiltersWithValues(UiRepository ui, ModelAccess model, Type type, UiLookupDefinition lookup,
        List<(string Field, object Value)> filled)
    {
        var filters = Filters(ui, model, type, lookup);
        foreach (var (filter, definition) in filters.Zip(lookup.FilterFeatures ?? []))
        {
            if (InitialText(definition) != null)
                filter!["initial"] = true;
            if (filled.FirstOrDefault(f => f.Field == definition.Name).Value is not { } value)
                continue;
            if (ShownOf(model, ui.GetEntity(type), type, definition.Name).Property is { } p && ModelAccess.ReferenceTarget(p) is { } target)
            {
                var chosen = await model.FindAsync(target, (int)value, []);
                filter!["value"] = new JsonObject
                {
                    ["entity"] = (chosen == null ? target : model.ClassOf(chosen).Type).FullName,
                    ["oid"] = (int)value,
                    ["text"] = chosen == null ? $"#{value}" : ui.GetDisplayText(chosen),
                };
            }
            else
                filter!["value"] = ModelAccess.ScalarToJson(value);
        }
        return filters;
    }

    /// <summary>What a filter feature filters by at first: its own initial-value; the feature's is for new objects only.</summary>
    private static string? InitialText(UiFilterFeature filter)
    {
        var initial = filter.Style.GetValueOrDefault(UiStyles.InitialValue) is { } value ? InitialJson(value) : null;
        var text = initial is JsonValue json && json.TryGetValue<string>(out var plain) ? plain : initial?.ToJsonString();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    /// <summary>The value of a filter feature from its text; null if the text does not fit.</summary>
    private static object? FilterValue(ModelAccess model, UiEntityDefinition view, Type type, string feature, string text)
        => view.CustomFeatures.TryGetValue(feature, out var custom) ? ModelAccess.FilterValue(UiExpressions.TypeOf(custom), text)
            : ModelAccess.FilterValue(model.Property(type, feature), text);

    /// <summary>
    /// Checks the quick search and reads the filled filter features of a request ("f.Name=value"); returns an error or
    /// null. With <paramref name="initial"/>, a filter feature the request does not name has its initial value ("f.Name="
    /// is none).
    /// </summary>
    private static string? Filled(HttpRequest request, string? q, ModelAccess model, UiEntityDefinition view, Type type, UiLookupDefinition lookup, string name,
        out List<(string Field, object Value)> filled, bool initial = false)
    {
        filled = [];
        if (q != null && lookup.TextFilter is not { Count: > 0 })
            return $"Lookup '{name}' has no text filter.";
        foreach (var (key, text) in request.Query.Where(p => p.Key.StartsWith("f.", StringComparison.Ordinal)))
        {
            var feature = key[2..];
            if (lookup.FilterFeatures?.Any(f => f.Name == feature) != true)
                return $"Lookup '{name}' has no filter feature '{feature}'.";
            if (string.IsNullOrEmpty(text))
                continue;
            if (FilterValue(model, view, type, feature, text.ToString()) is not { } value)
                return $"'{text}' is no valid value for filter feature '{feature}'.";
            filled.Add((feature, value));
        }
        if (initial)
            foreach (var filter in (lookup.FilterFeatures ?? []).Where(f => !request.Query.ContainsKey($"f.{f.Name}")))
                if (InitialText(filter) is { } first)
                    filled.Add((filter.Name, FilterValue(model, view, type, filter.Name, first)!));   // checked at the start
        return null;
    }

    // ── Features ──────────────────────────────────────────────────────────────

    /// <summary>Everything the client needs to show and edit a feature: title, control, format, rules.</summary>
    private static JsonObject Describe(UiRepository ui, Shown shown, UiFormItem? placement, Dictionary<string, object?>? placementStyle,
        bool isNew = false)
        => shown.Property is { } p ? Describe(ui, p, placement, placementStyle, isNew) : DescribeCustom(ui, shown.Name, shown.Custom!, placement, placementStyle);

    /// <summary>A custom feature: computed, so never editable, required or sortable; its type comes from its data-type.</summary>
    private static JsonObject DescribeCustom(UiRepository ui, string name, UiCustomFeature custom, UiFormItem? placement,
        Dictionary<string, object?>? placementStyle)
    {
        var clr = UiExpressions.TypeOf(custom);
        var style = new Dictionary<string, object?>(ui.GetTypeStyle(clr));
        foreach (var (key, value) in custom.Style.Concat(placementStyle ?? []))
            style[key] = value;
        var type = TypeName(clr);
        return new JsonObject
        {
            ["name"] = name,
            ["title"] = UiRepository.Resolve(style.GetValueOrDefault(UiStyles.Title), name),
            ["style"] = Style(style),
            ["type"] = type,
            ["gui"] = placement?.Gui ?? custom.Gui ?? DefaultGui(type),
            ["required"] = false,
            ["readOnly"] = true,
            ["computed"] = true,
        };
    }

    private static JsonObject Describe(UiRepository ui, MetaProperty p, UiFormItem? placement, Dictionary<string, object?>? placementStyle,
        bool isNew = false)
    {
        var settings = ui.GetFeature(p);
        var style = ui.GetStyle(p, placementStyle);
        var field = new JsonObject
        {
            ["name"] = p.PropertyName,
            ["title"] = UiRepository.Resolve(style.GetValueOrDefault(UiStyles.Title), p.PropertyName),
            ["style"] = Style(style),
            ["type"] = FieldType(p),
            ["gui"] = placement?.Gui ?? settings.Gui ?? DefaultGui(FieldType(p)),
            ["required"] = p.IsRequired || style.GetValueOrDefault(UiStyles.Mandatory) is true,
            ["readOnly"] = ReadOnly(ui, p, placement, isNew),
        };
        if (UiRepository.Resolve(style.GetValueOrDefault(UiStyles.Description), "") is { Length: > 0 } description)
            field["description"] = description;
        if (p is IMaxLengthProperty { MaxLength: > 0 } text)
            field["maxLength"] = text.MaxLength;
        if ((ModelAccess.ReferenceTarget(p) ?? (p as NavigationPropertyInfo)?.TargetType) is { } target)
            field["target"] = target.FullName;
        if (settings.Lookup?.Items is { } items)
            field["items"] = new JsonArray([.. items.Select(i => (JsonNode)i)]);
        return field;
    }

    private static string FieldType(MetaProperty p) => ModelAccess.IsReference(p) ? "reference" : p is NavigationPropertyInfo ? "collection" : TypeName(p.PropertyType);

    private static string TypeName(Type clr)
    {
        var type = Nullable.GetUnderlyingType(clr) ?? clr;
        return type == typeof(bool) ? "boolean"
            : type == typeof(DateTime) ? "dateTime"
            : type == typeof(Guid) ? "guid"
            : type == typeof(byte) || type == typeof(short) || type == typeof(int) || type == typeof(long) ? "integer"
            : type == typeof(float) || type == typeof(double) || type == typeof(decimal) ? "number"
            : "string";
    }

    private static string DefaultGui(string type) => type switch
    {
        "reference" => "lookup",
        "collection" => "table",
        "boolean" => "checkbox",
        "dateTime" => "date",
        "integer" or "number" => "number",
        _ => "text",
    };

    private static JsonNode? FieldValue(UiRepository ui, ModelAccess model, object item, Shown shown)
        => shown.Property is { } p ? FieldValue(ui, model, item, p)
            : ModelAccess.ScalarToJson(UiExpressions.Evaluate(item, shown.Custom!.Expression, UiExpressions.TypeOf(shown.Custom),
                model.Session, ui.FindEntity(item.GetType())?.CustomFeatures));

    private static JsonNode? FieldValue(UiRepository ui, ModelAccess model, object item, MetaProperty p)
    {
        var value = ModelAccess.Value(item, p);
        return ModelAccess.IsReference(p)
            ? value is BusinessObject target ? new JsonObject
            {
                ["entity"] = model.ClassOf(target).Type.FullName,
                ["oid"] = target.OID,
                ["text"] = ui.GetDisplayText(target),
            } : null
            : ModelAccess.ScalarToJson(value);
    }

    private static string? Validate(UiRepository ui, object item, MetaProperty p, UiFormItem placement)
    {
        if (p is NavigationPropertyInfo)
            return null;   // a collection is not edited in the form, and reading it would load it
        var value = ModelAccess.Value(item, p);
        var mandatory = (placement.Style.GetValueOrDefault(UiStyles.Mandatory) ?? ui.GetFeature(p).Style.GetValueOrDefault(UiStyles.Mandatory)) is true;
        if (value is LocalizedString localized)
        {
            // Required: the default text, which every language falls back to; the most characters: in every language.
            var many = UiLanguages.Many;
            string In(string code, string message) => many ? $"{UiLanguages.Title(ui, code)}: {message}" : message;
            if ((p.IsRequired || mandatory) && localized[""] == "")
                return In("", ui.GetMessage(UiMessages.Required));
            if (p is IMaxLengthProperty { MaxLength: > 0 } most
                && UiLanguages.Codes.FirstOrDefault(c => localized[c].Length > most.MaxLength) is { } tooLong)
                return In(tooLong, ui.GetMessage(UiMessages.MaxLength, most.MaxLength));
            return null;
        }
        var text = value as string;
        if ((p.IsRequired || mandatory) && (value == null || text == ""))
            return ui.GetMessage(UiMessages.Required);
        if (p is IMaxLengthProperty { MaxLength: > 0 } limit && text?.Length > limit.MaxLength)
            return ui.GetMessage(UiMessages.MaxLength, limit.MaxLength);
        return null;
    }

    private static IResult Problem(int status, string message) => Results.Problem(message, statusCode: status);

    // ── Conflicts: someone else saved the object since the client loaded it ───

    /// <summary>
    /// 409 with a <c>conflict</c>, which no other 409 has: its version now (to send if the user goes on nevertheless) and the
    /// texts of what the user can do.
    /// </summary>
    private static IResult Changed(UiRepository ui, BusinessObject item, int version, string message, string goOn)
        => Conflict(ui, ui.GetMessage(message, ui.GetDisplayText(item)), new Dictionary<string, object?>
        {
            ["reason"] = "changed",
            ["version"] = version,
            ["reload"] = ui.GetMessage(UiMessages.Reload),
            ["goOn"] = ui.GetMessage(goOn),
        });

    /// <summary>409 with a <c>conflict</c>: the object is not there any more, so there is nothing to load or overwrite.</summary>
    private static IResult Gone(UiRepository ui)
        => Conflict(ui, ui.GetMessage(UiMessages.DeletedMeanwhile), new Dictionary<string, object?> { ["reason"] = "deleted" });

    private static IResult Conflict(UiRepository ui, string message, Dictionary<string, object?> conflict)
    {
        conflict["close"] = ui.GetMessage(conflict.ContainsKey("version") ? UiMessages.Cancel : UiMessages.Ok);
        return Results.Problem(message, statusCode: 409, extensions: new Dictionary<string, object?> { ["conflict"] = conflict });
    }

    private static bool IsAbout(DbUpdateConcurrencyException e, BusinessObject item) => e.Entries.Any(x => ReferenceEquals(x.Entity, item));

    private static async Task<bool> IsGone(UiRepository ui, ModelAccess model, string entity, string oid)
        => Find(model, ui, entity) is var (classInfo, _) && int.TryParse(oid, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
           && await model.FindAsync(classInfo.Type, id, []) == null;

    /// <summary>The conflict of a commit that came just after someone else's: with the object as it is now.</summary>
    private static async Task<IResult> ConflictNow(UiRepository ui, ISessionFactory sessions, BusinessObject item, string message,
        string goOn)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        return await model.FindAsync(item.GetType(), item.OID, []) is { } now
            ? Changed(ui, now, model.VersionOf(now), message, goOn) : Gone(ui);
    }

    /// <summary>
    /// Rules stopped a commit. Only warnings: 409 with the warnings and the question whether to go on (the client asks
    /// and repeats the request with acceptWarnings). Errors: in a form, at the features they are about (others, and
    /// those of other objects, for the form as a whole, key ""); else one problem.
    /// </summary>
    private static IResult RulesBroken(UiRepository ui, ModelAccess model, BusinessObject item, RuleException e, bool inForm)
    {
        // Away from its features: the other object it is about and, for a warning, the titles of its features.
        string Text(RuleViolation v)
        {
            var features = v.IsWarning ? v.Features.Select(f => model.PropertiesOf(v.Object.GetType()).FirstOrDefault(p => p.PropertyName == f) is { } p ? ui.GetTitle(p) : f) : [];
            var about = string.Join(", ", features.Prepend(ReferenceEquals(v.Object, item) ? "" : ui.GetDisplayText(v.Object)).Where(s => s != ""));
            return about == "" ? v.Message : $"{about}: {v.Message}";
        }
        if (e.OnlyWarnings)
            return Warned(ui, [.. e.Violations.Select(Text)]);
        var errors = e.Violations.Where(v => !v.IsWarning).ToList();
        if (!inForm)
            return Problem(409, string.Join(" ", errors.Select(Text)));
        return Results.ValidationProblem(errors
            .SelectMany(v => ReferenceEquals(v.Object, item) && v.Features.Count > 0 ? v.Features.Select(f => (Key: f, Text: v.Message)) : [(Key: "", Text: Text(v))])
            .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Select(x => x.Text).Distinct().ToArray()));
    }

    /// <summary>Only warnings: the client asks whether to go on and repeats the request with acceptWarnings.</summary>
    private static IResult Warned(UiRepository ui, string[] warnings)
        => Results.Problem(string.Join(" ", warnings), statusCode: 409, extensions: new Dictionary<string, object?>
        {
            ["warnings"] = warnings,
            ["question"] = ui.GetMessage(UiMessages.GoOnAnyway),
            ["yes"] = ui.GetMessage(UiMessages.Yes),
            ["no"] = ui.GetMessage(UiMessages.No),
        });
}
