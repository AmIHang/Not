using System.Globalization;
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
/// DELETE {prefix}/form/{entity}/{oid}
/// GET    {prefix}/lookup/{entity}?lookup=&amp;list=&amp;q=&amp;f.Feature=&amp;take=         objects found by a lookup of the entity
/// GET    {prefix}/lookup/{entity}/{feature}?lookup=&amp;q=&amp;f.Feature=&amp;take=    choices for a feature (or a lookup's filter feature)
/// POST   {prefix}/reload                                                  read the UI files again (UiSource.FromFiles only)
/// </code>
/// Without a name, a list is "complete", a form "default" and a lookup "default"; a lookup shows its objects with the
/// list its style names, else "short". A list is filtered by a lookup (q: its text filter, f.Feature: its filter
/// features). Texts are resolved for the current UI culture (use ASP.NET request localization).
/// </summary>
public static class NotUi
{
    public const int DefaultPageSize = 50;
    public const int MaxTake = 1000;

    /// <summary>
    /// Registers the UI to serve and the <see cref="UiRepository"/> for C# code, e.g.
    /// <c>AddNotUi(UiSource.FromJson(ProductUi.Json))</c> or <c>AddNotUi(UiSource.FromFiles(...))</c> for reloading.
    /// </summary>
    public static NotUiBuilder AddNotUi(this IServiceCollection services, UiSource source)
    {
        var filters = new UiLookupFilters();
        services.AddSingleton(source).AddSingleton(filters).AddSingleton<UiRepository>();
        return new NotUiBuilder(services, filters);
    }

    /// <summary>Maps the UI endpoints for the source registered with <see cref="AddNotUi"/>.</summary>
    // shortcut: reload has no access control yet; restrict it once there are permissions
    public static RouteGroupBuilder MapNotUi(this IEndpointRouteBuilder app, string prefix = "/ui")
    {
        var repository = app.ServiceProvider.GetRequiredService<UiRepository>();
        using (var session = app.ServiceProvider.GetRequiredService<ISessionFactory>().Create())
            Check(repository.Source.Definition, new ModelAccess(session), repository.LookupFilters); // fail at startup

        var group = app.MapGroup(prefix);
        group.MapGet("/menu/{name}", Menu);
        group.MapGet("/list/{entity}", List);
        group.MapGet("/form/{entity}/{oid}", GetForm);
        group.MapPost("/form/{entity}/{oid}", SaveForm);
        group.MapDelete("/form/{entity}/{oid:int}", Delete);
        group.MapGet("/lookup/{entity}", Lookup);
        group.MapGet("/lookup/{entity}/{feature}", Choices);
        group.MapPost("/reload", Reload);
        return group;
    }

    // ── Reload and checks ─────────────────────────────────────────────────────

    private static IResult Reload(UiRepository ui, ISessionFactory sessions)
    {
        if (!ui.Source.CanReload)
            return Problem(409, "The UI is compiled into the model and cannot be reloaded; serve it with UiSource.FromFiles.");
        using var session = sessions.Create();
        try
        {
            ui.Source.Reload(next => Check(next, new ModelAccess(session), ui.LookupFilters));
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
    private static void Check(UiDefinition ui, ModelAccess model, UiLookupFilters filters)
    {
        foreach (var view in ui.AllEntities())
        {
            var where = $"UI of '{view.FullName}'";
            var classInfo = model.FindClass(view.FullName);
            if (classInfo != null && classInfo.Type.Namespace == view.Package)
                CheckModelEntity(view, classInfo.Type, model, filters, where);
            else if (FindType(view.FullName) is not { } type)
                throw new ModelDefinitionException($"{where}: there is no such type in the model or the loaded assemblies.");
            else
                foreach (var member in UsedMembers(view))
                    if (type.GetProperty(member) == null)
                        throw new ModelDefinitionException($"{where}: '{type.FullName}' has no property '{member}'.");
        }
    }

    private static void CheckModelEntity(UiEntityDefinition view, Type type, ModelAccess model, UiLookupFilters filters, string where)
    {
        var properties = model.PropertiesOf(type).ToDictionary(p => p.PropertyName);
        foreach (var feature in UsedMembers(view))
            if (!properties.ContainsKey(feature))
                throw new ModelDefinitionException($"{where}: the compiled model has no member '{feature}'.");
        foreach (var (name, feature) in view.Features)
        {
            if (feature.Style.GetValueOrDefault(UiStyles.InitialValue) is { } initial
                && InitialValue(model, properties[name], InitialJson(initial)?.ToJsonString() ?? "null") is { } error)
                throw new ModelDefinitionException($"{where}, feature '{name}': initial value '{initial}' does not fit: {error}");
            if (feature.Lookup is not { } lookup || ModelAccess.ReferenceTarget(properties[name]) is not { } target)
                continue;
            if (lookup.Filter != null && filters.Find(target, lookup.Filter) == null)
                throw new ModelDefinitionException($"{where}, feature '{name}': no lookup filter '{lookup.Filter}' is registered (AddLookupFilter).");
            foreach (var f in LookupFeatures(lookup))
                if (model.PropertiesOf(target).All(p => p.PropertyName != f))
                    throw new ModelDefinitionException($"{where}, feature '{name}': the compiled model has no member '{f}'.");
        }
        foreach (var (name, lookup) in view.Lookups.Where(l => l.Value.Filter != null))
            if (filters.Find(type, lookup.Filter!) == null)
                throw new ModelDefinitionException($"{where}, lookup '{name}': no filter '{lookup.Filter}' is registered (AddLookupFilter).");
        foreach (var (name, lookup) in view.Lookups)
            foreach (var filter in (lookup.FilterFeatures ?? []).Where(f => f.Lookup?.Filter != null))
                if (ModelAccess.ReferenceTarget(properties[filter.Name]) is { } target && filters.Find(target, filter.Lookup!.Filter!) == null)
                    throw new ModelDefinitionException($"{where}, lookup '{name}', filter feature '{filter.Name}': no lookup filter '{filter.Lookup.Filter}' is registered (AddLookupFilter).");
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
        => items.SelectMany(i => i.Feature != null ? [i.Feature] : AllFeatures((i.Section ?? i.Tile ?? i.Tabs)!.Items));

    /// <summary>Every feature a form shows, including those of the forms its sections refer to, with its placement.</summary>
    private static IEnumerable<UiFormItem> FormFeatures(UiEntityDefinition view, IEnumerable<UiFormItem> items)
        => items.SelectMany(i => i.Feature != null ? [i]
            : (i.Section ?? i.Tile ?? i.Tabs) is { Ref: { } form } ? FormFeatures(view, view.Forms[form].Items)
            : FormFeatures(view, (i.Section ?? i.Tile ?? i.Tabs)!.Items));

    /// <summary>Checks an initial value by setting it on a throwaway object; returns an error or null.</summary>
    private static string? InitialValue(ModelAccess model, MetaProperty p, string json)
    {
        try
        {
            var probe = (BusinessObject)Activator.CreateInstance(p.ClassType.IsAbstract ? p.PropertyType : p.ClassType)!;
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
    private static IResult Menu(string name, string? entity, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var owner = Owner(ui, model, entity ?? Root);
        if (owner == null || FindMenu(ui, owner, name) is not var (menuOwner, menu))
            return Results.NotFound();
        return Results.Ok(new JsonObject
        {
            ["name"] = name,
            ["entity"] = menuOwner.FullName,
            ["style"] = Style(menu.Style),
            ["items"] = MenuItems(menu.Items, owner, ui, model),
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
    private static JsonArray MenuItems(List<UiMenuItem> items, UiEntityDefinition owner, UiRepository ui, ModelAccess model)
    {
        var result = new List<(int Priority, JsonObject Json)>();
        foreach (var item in items)
        {
            if (item.Reference is { } reference)
            {
                var target = reference.Entity == null ? owner : Owner(ui, model, reference.Entity)!;
                var (_, menu) = FindMenu(ui, target, reference.Menu)!.Value;
                foreach (var node in MenuItems(menu.Items, target, ui, model))
                    result.Add((node!["priority"]?.GetValue<int>() ?? 0, (JsonObject)node.DeepClone()));
            }
            else if (item.Group is { } group)
                result.Add((0, new JsonObject
                {
                    ["kind"] = "group",
                    ["name"] = group.Name,
                    ["title"] = UiRepository.Resolve(group.Title, group.Name),
                    ["icon"] = group.Icon,
                    ["style"] = Style(group.Style),
                    ["items"] = MenuItems(group.Items, owner, ui, model),
                }));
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
        HttpRequest request, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (Find(model, ui, entity) is not var (classInfo, view)
            || view.Lists.GetValueOrDefault(list ?? UiNames.CompleteList) is not { } definition
            || view.Lookups.GetValueOrDefault(lookup ?? UiNames.DefaultLookup) is not { } finder)
            return Results.NotFound();

        var pageSize = definition.Style.GetValueOrDefault(UiStyles.PageLength) is long length ? (int)length : DefaultPageSize;
        if (skip < 0 || take is < 1 or > MaxTake)
            return Problem(400, $"skip must be 0 or more and take between 1 and {MaxTake}.");
        if (Filled(request, q, model, classInfo.Type, finder, lookup ?? UiNames.DefaultLookup, out var filled) is { } invalid)
            return Problem(400, invalid);

        var columns = definition.Columns.Select(name => model.Property(classInfo.Type, name)).ToList();
        var sortable = definition.Style.GetValueOrDefault(UiStyles.Sortable) is not false;
        var order = definition.GroupBy.Select(g => (g, false)).ToList();
        if (orderBy != null)
        {
            var (field, descending) = UiNames.ParseOrder(orderBy);
            if (!sortable || columns.FirstOrDefault(c => c.PropertyName == field) is not { } column
                || definition.ColumnStyles.GetValueOrDefault(field)?.GetValueOrDefault(UiStyles.Sortable) is false
                || ModelAccess.IsReference(column) || column.PropertyType == typeof(LocalizedString))
                return Problem(400, $"List '{list ?? UiNames.CompleteList}' of '{entity}' cannot be sorted by '{orderBy}'.");
            order.Add((field, descending));
        }
        else
            order.AddRange(definition.OrderBy.Select(UiNames.ParseOrder));

        var (items, total) = await model.QueryAsync(classInfo.Type, new ModelAccess.Query(
            Filter(ui, classInfo.Type, finder), finder.TextFilter ?? [], q, filled, order,
            columns.Where(ModelAccess.IsReference).Select(c => c.PropertyName), skip ?? 0, take ?? pageSize));

        return Results.Ok(new JsonObject
        {
            ["entity"] = classInfo.Type.FullName,
            ["list"] = list ?? UiNames.CompleteList,
            ["lookup"] = lookup ?? UiNames.DefaultLookup,
            ["title"] = UiRepository.Resolve(definition.Style.GetValueOrDefault(UiStyles.Title) ?? view.Texts.GetValueOrDefault(UiNames.Plural), entity),
            ["sortable"] = sortable,
            ["searchable"] = finder.TextFilter is { Count: > 0 },
            ["filters"] = Filters(ui, model, classInfo.Type, finder),
            ["groupBy"] = new JsonArray([.. definition.GroupBy.Select(g => (JsonNode)g)]),
            ["pageSize"] = pageSize,
            ["total"] = total,
            ["style"] = Style(definition.Style),
            ["columns"] = new JsonArray([.. columns.Select(c => Describe(ui, c, null, definition.ColumnStyles.GetValueOrDefault(c.PropertyName)))]),
            ["rows"] = new JsonArray([.. items.Select(item => Row(ui, model, item, columns))]),
        });
    }

    private static JsonObject Row(UiRepository ui, ModelAccess model, BusinessObject item, IEnumerable<MetaProperty> columns) => new()
    {
        ["entity"] = model.ClassOf(item).Type.FullName,
        ["oid"] = item.OID,
        ["text"] = ui.GetDisplayText(item),
        ["values"] = new JsonObject(columns.Select(c => KeyValuePair.Create(c.PropertyName, FieldValue(ui, model, item, c)))),
    };

    private static (Core.Model.Metadata.ClassInfo, UiEntityDefinition)? Find(ModelAccess model, UiRepository ui, string entity)
        => model.FindClass(entity) is { } classInfo && ui.FindEntity(classInfo.Type) is { } view ? (classInfo, view) : null;

    // ── Form ──────────────────────────────────────────────────────────────────

    private static async Task<IResult> GetForm(string entity, string oid, string? form, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var loaded = await Load(ui, model, entity, oid, form, forSave: false);
        return loaded.Error ?? Results.Ok(Form(ui, model, loaded.Item!, loaded.Name!, loaded.Form!));
    }

    private static async Task<IResult> SaveForm(string entity, string oid, string? form, JsonObject values, UiRepository ui,
        ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var (item, name, definition, error) = await Load(ui, model, entity, oid, form, forSave: true);
        if (error != null)
            return error;

        var placed = FormFeatures(ui.GetEntity(item!.GetType()), definition!.Items)
            .GroupBy(i => i.Feature!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var errors = new Dictionary<string, string[]>();
        foreach (var (key, value) in values)
        {
            if (!placed.TryGetValue(key, out var placement))
                errors[key] = [ui.GetMessage(UiMessages.NotAFeature)];
            else if (await SetField(ui, model, item!, model.Property(item!.GetType(), placement.Feature!), placement, value) is { } message)
                errors[placement.Feature!] = [message];
        }
        foreach (var placement in placed.Values.Where(p => !errors.ContainsKey(p.Feature!)))
            if (Validate(ui, item!, model.Property(item!.GetType(), placement.Feature!), placement) is { } message)
                errors[placement.Feature!] = [message];
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        try
        {
            await session.CommitAsync();
        }
        catch (DbUpdateException e)
        {
            return Problem(409, e.InnerException?.Message ?? e.Message);
        }
        var result = Form(ui, model, item!, name!, definition);
        return oid == "new" ? Results.Created($"{entity}/{item!.OID}", result) : Results.Ok(result);
    }

    /// <summary>Whether a placed feature is read-only: the placement's edit mode, else the feature's; "add" allows new objects only.</summary>
    private static bool ReadOnly(UiRepository ui, MetaProperty p, UiFormItem? placement, bool isNew)
        => p is PrincipalPropertyInfo || (placement?.Edit ?? ui.GetFeature(p).Edit) switch { "none" => true, "add" => !isNew, _ => false };

    /// <summary>Sets a form feature; read-only features, values outside the lookup's items and references outside its filter are refused.</summary>
    private static async Task<string?> SetField(UiRepository ui, ModelAccess model, BusinessObject item, MetaProperty p, UiFormItem placement, JsonNode? value)
    {
        if (ReadOnly(ui, p, placement, item.OID == 0))
            return ui.GetMessage(UiMessages.ReadOnly);
        if (model.SetValue(item, p, value, ui.GetMessage(UiMessages.NotFound)) is { } error)
            return error;
        if (ui.GetFeature(p).Lookup?.Items is { } items && ModelAccess.Value(item, p) is { } chosen
            && !items.Contains(Convert.ToString(chosen, CultureInfo.InvariantCulture) ?? ""))
            return ui.GetMessage(UiMessages.NotAChoice, $"'{chosen}'");
        if (p is ReferencePropertyInfo reference && ModelAccess.Value(item, p) is BusinessObject target
            && ChoicesOf(ui, p).Lookup is { Filter: { } filter }
            && !await model.PassesAsync(reference.TargetType, target.OID, ui.LookupFilters.Find(reference.TargetType, filter)!))
            return ui.GetMessage(UiMessages.NotAChoice, $"{reference.TargetType.Name} {target.OID}");
        return null;
    }

    private static async Task<IResult> Delete(string entity, int oid, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var (item, _, _, error) = await Load(ui, model, entity, oid.ToString(CultureInfo.InvariantCulture), null, forSave: false);
        if (error != null)
            return error;

        session.Broker.Delete(item!);
        try
        {
            await session.CommitAsync();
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
    private static async Task<(BusinessObject? Item, string? Name, UiFormDefinition? Form, IResult? Error)> Load(UiRepository ui,
        ModelAccess model, string entity, string oid, string? formName, bool forSave)
    {
        if (Find(model, ui, entity) is not var (classInfo, view))
            return (null, null, null, Results.NotFound());

        BusinessObject item;
        if (oid == "new")
        {
            if (classInfo.Type.IsAbstract)
                return (null, null, null, Problem(400, $"'{entity}' is abstract; create a derived entity instead."));
            // Only a save adds the object to the session; showing an empty form must not.
            item = forSave ? model.Create(classInfo.Type) : (BusinessObject)Activator.CreateInstance(classInfo.Type)!;
            foreach (var (name, feature) in view.Features)
                if (feature.Style.GetValueOrDefault(UiStyles.InitialValue) is { } initial)
                    model.SetValue(item, model.Property(classInfo.Type, name), InitialJson(initial));
        }
        else
        {
            if (!int.TryParse(oid, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                return (null, null, null, Results.NotFound());
            // References of every form of the entity: which form applies is only known once the object's type is.
            var references = view.Forms.Values.SelectMany(f => AllFeatures(f.Items)).Distinct()
                .Where(f => ModelAccess.IsReference(model.Property(classInfo.Type, f)));
            if (await model.FindAsync(classInfo.Type, id, references) is not { } found)
                return (null, null, null, Results.NotFound());
            item = found;
            view = ui.GetEntity(item.GetType());
        }

        var wanted = formName ?? UiNames.DefaultForm;
        return view.Forms.TryGetValue(wanted, out var form) ? (item, wanted, form, null) : (null, null, null, Results.NotFound());
    }

    private static JsonObject Form(UiRepository ui, ModelAccess model, BusinessObject item, string name, UiFormDefinition form)
    {
        var view = ui.GetEntity(item.GetType());
        var isNew = item.OID == 0;
        return new JsonObject
        {
            ["entity"] = model.ClassOf(item).Type.FullName,
            ["form"] = name,
            ["oid"] = isNew ? null : item.OID,
            ["title"] = UiRepository.Resolve(form.Style.GetValueOrDefault(UiStyles.Title) ?? view.Style.GetValueOrDefault(UiStyles.Title), view.Name),
            ["text"] = isNew ? null : ui.GetDisplayText(item),
            ["style"] = Style(form.Style),
            ["entityStyle"] = Style(view.Style),
            ["items"] = FormItems(ui, model, item, view, form.Items, isNew),
        };
    }

    /// <summary>A form's items in order; a section that refers to another form shows that form's items as its own.</summary>
    private static JsonArray FormItems(UiRepository ui, ModelAccess model, BusinessObject item, UiEntityDefinition view,
        List<UiFormItem> items, bool isNew)
        => new([.. items.Select(i =>
        {
            if (i.Feature != null)
            {
                var p = model.Property(item.GetType(), i.Feature);
                var feature = Describe(ui, p, i, i.Style, isNew);
                feature["kind"] = "feature";
                feature["value"] = FieldValue(ui, model, item, p);
                return (JsonNode)feature;
            }
            var (kind, part) = i.Section != null ? ("section", i.Section) : i.Tile != null ? ("tile", i.Tile) : ("tabs", i.Tabs!);
            return new JsonObject
            {
                ["kind"] = kind,
                ["name"] = part.Name,
                ["ref"] = part.Ref,
                ["title"] = UiRepository.Resolve(part.Style.GetValueOrDefault(UiStyles.Title), ""),
                ["style"] = Style(part.Style),
                ["items"] = FormItems(ui, model, item, view, part.Ref == null ? part.Items : view.Forms[part.Ref].Items, isNew),
            };
        })]);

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
        return await Choose(ui, model, classInfo.Type, view, definition, lookup ?? UiNames.DefaultLookup, list, q, take, request);
    }

    /// <summary>
    /// Choices for a feature of the entity: for a reference, the objects its lookup finds (what the lookup leaves out
    /// comes from the target's default lookup), shown with its list; for a value feature, its lookup's items. With
    /// <paramref name="lookup"/>, the choices for the filter feature of that lookup of the entity.
    /// </summary>
    private static async Task<IResult> Choices(string entity, string feature, string? lookup, string? q, int? take,
        HttpRequest request, UiRepository ui, ISessionFactory sessions)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (Find(model, ui, entity) is not var (classInfo, view)
            || model.PropertiesOf(classInfo.Type).FirstOrDefault(p => p.PropertyName == feature) is not { } p)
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
        return await Choose(ui, model, targetType, ui.GetEntity(targetType), effective,
            lookup == null ? $"{entity}.{feature}" : $"{entity}/{lookup}.{feature}", list, q, take, request);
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
            TextFilter = own.TextFilter ?? fallback.TextFilter,
            FilterFeatures = own.FilterFeatures ?? fallback.FilterFeatures,
            OrderBy = own.OrderBy ?? fallback.OrderBy,
        };
        return (lookup, style.GetValueOrDefault(UiStyles.List)?.ToString());
    }

    private static async Task<IResult> Choose(UiRepository ui, ModelAccess model, Type type, UiEntityDefinition view,
        UiLookupDefinition lookup, string lookupName, string? list, string? q, int? take, HttpRequest request)
    {
        if (take is < 1 or > MaxTake)
            return Problem(400, $"take must be between 1 and {MaxTake}.");
        var listName = list ?? lookup.Style.GetValueOrDefault(UiStyles.List)?.ToString() ?? UiNames.ShortList;
        if (view.Lists.GetValueOrDefault(listName) is not { } shown)
            return Results.NotFound();
        if (Filled(request, q, model, type, lookup, lookupName, out var filled) is { } invalid)
            return Problem(400, invalid);

        var columns = shown.Columns.Select(name => model.Property(type, name)).ToList();
        var text = view.Style.GetValueOrDefault(UiStyles.Text) as string;
        var order = (lookup.OrderBy ?? (shown.OrderBy.Count > 0 ? shown.OrderBy : null))?.Select(UiNames.ParseOrder).ToList()
            ?? (text != null && model.Property(type, text).PropertyType == typeof(string) ? [(text, false)] : []);
        var (items, total) = await model.QueryAsync(type, new ModelAccess.Query(
            Filter(ui, type, lookup), lookup.TextFilter ?? [], q, filled, order,
            columns.Where(ModelAccess.IsReference).Select(c => c.PropertyName), 0, take ?? DefaultPageSize));

        return Results.Ok(new JsonObject
        {
            ["entity"] = view.FullName,
            ["lookup"] = lookupName,
            ["list"] = listName,
            ["searchable"] = lookup.TextFilter is { Count: > 0 },
            ["filters"] = Filters(ui, model, type, lookup),
            ["total"] = total,
            ["style"] = Style(lookup.Style),
            ["columns"] = new JsonArray([.. columns.Select(c => Describe(ui, c, null, shown.ColumnStyles.GetValueOrDefault(c.PropertyName)))]),
            ["items"] = new JsonArray([.. items.Select(item => Row(ui, model, item, columns))]),
        });
    }

    private static Delegate? Filter(UiRepository ui, Type type, UiLookupDefinition lookup)
        => lookup.Filter == null ? null : ui.LookupFilters.Find(type, lookup.Filter);

    /// <summary>The filter features of a lookup, described like columns, for the client to build inputs from.</summary>
    private static JsonArray Filters(UiRepository ui, ModelAccess model, Type type, UiLookupDefinition lookup)
        => new([.. (lookup.FilterFeatures ?? []).Select(f =>
            Describe(ui, model.Property(type, f.Name), new UiFormItem { Feature = f.Name, Gui = f.Gui, Edit = "" }, f.Style))]);  // a filter input is never read-only

    /// <summary>Checks the quick search and reads the filled filter features of a request ("f.Name=value"); returns an error or null.</summary>
    private static string? Filled(HttpRequest request, string? q, ModelAccess model, Type type, UiLookupDefinition lookup, string name,
        out List<(string Field, object Value)> filled)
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
            if (ModelAccess.FilterValue(model.Property(type, feature), text.ToString()) is not { } value)
                return $"'{text}' is no valid value for filter feature '{feature}'.";
            filled.Add((feature, value));
        }
        return null;
    }

    // ── Features ──────────────────────────────────────────────────────────────

    /// <summary>Everything the client needs to show and edit a property: title, control, format, rules.</summary>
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
            ["gui"] = placement?.Gui ?? settings.Gui ?? DefaultGui(p),
            ["required"] = p.IsRequired || style.GetValueOrDefault(UiStyles.Mandatory) is true,
            ["readOnly"] = ReadOnly(ui, p, placement, isNew),
        };
        if (UiRepository.Resolve(style.GetValueOrDefault(UiStyles.Description), "") is { Length: > 0 } description)
            field["description"] = description;
        if (p is IMaxLengthProperty { MaxLength: > 0 } text)
            field["maxLength"] = text.MaxLength;
        if (ModelAccess.ReferenceTarget(p) is { } target)
            field["target"] = target.FullName;
        if (settings.Lookup?.Items is { } items)
            field["items"] = new JsonArray([.. items.Select(i => (JsonNode)i)]);
        return field;
    }

    private static string FieldType(MetaProperty p)
    {
        if (ModelAccess.IsReference(p))
            return "reference";
        var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        return type == typeof(bool) ? "boolean"
            : type == typeof(DateTime) ? "dateTime"
            : type == typeof(Guid) ? "guid"
            : type == typeof(byte) || type == typeof(short) || type == typeof(int) || type == typeof(long) ? "integer"
            : type == typeof(float) || type == typeof(double) || type == typeof(decimal) ? "number"
            : "string";
    }

    private static string DefaultGui(MetaProperty p) => FieldType(p) switch
    {
        "reference" => "lookup",
        "boolean" => "checkbox",
        "dateTime" => "date",
        "integer" or "number" => "number",
        _ => "text",
    };

    private static JsonNode? FieldValue(UiRepository ui, ModelAccess model, BusinessObject item, MetaProperty p)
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

    private static string? Validate(UiRepository ui, BusinessObject item, MetaProperty p, UiFormItem placement)
    {
        var value = ModelAccess.Value(item, p);
        var text = value is LocalizedString localized ? localized.Value : value as string;
        var mandatory = (placement.Style.GetValueOrDefault(UiStyles.Mandatory) ?? ui.GetFeature(p).Style.GetValueOrDefault(UiStyles.Mandatory)) is true;
        if ((p.IsRequired || mandatory) && (value == null || text == ""))
            return ui.GetMessage(UiMessages.Required);
        if (p is IMaxLengthProperty { MaxLength: > 0 } limit && text?.Length > limit.MaxLength)
            return ui.GetMessage(UiMessages.MaxLength, limit.MaxLength);
        return null;
    }

    private static IResult Problem(int status, string message) => Results.Problem(message, statusCode: status);
}
