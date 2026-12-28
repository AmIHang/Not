using System.Text.Json;

namespace Not.Schema;

/// <summary>
/// Overlays the UI declarations of all layers, applies entity inheritance, fills in defaults, resolves text
/// references and checks the result against the model.
/// </summary>
internal static partial class UiMerger
{
    /// <summary>Computed: a custom feature; not stored, but computed in the database for lists, so it can be ordered and filtered by.</summary>
    private enum MemberKind { Text, LocalizedText, Scalar, Reference, Collection, Computed }

    private static readonly string[] EditModes = ["none", "add"];
    private const string CustomWorkflow = "Custom";
    private static readonly string[] WorkflowTypes = ["View", "Add", CustomWorkflow];
    private static readonly string[] Severities = ["info", "warning", "error"];
    private static readonly string[] Reserved = ["context", "session", "it"];

    /// <summary>Merges the UI files, in their configured order, over the model.</summary>
    public static UiDefinition Merge(IEnumerable<UiDefinition> files, IReadOnlyList<ModelClass> classes,
        IReadOnlyList<ModelAssociation> associations, IReadOnlyList<ModelViewModel> viewModels)
    {
        // Here a view model is a class whose references have no other end; what only entities have is refused below.
        var noEntities = viewModels.ToDictionary(v => v.FullName);
        classes = [.. classes, .. viewModels.Select(AsClass)];
        associations = [.. associations, .. viewModels.SelectMany(v => v.Definition.References.Select(r => new ModelAssociation(v.Layer, 0,
            new ModelAssociationEnd(v.FullName, r.Name, r.Required ? Multiplicity.One : Multiplicity.ZeroOrOne),
            new ModelAssociationEnd(v.ReferenceTargets[r.Name], "", Multiplicity.Many))))];

        var declared = new UiDefinition();
        foreach (var file in files)
            Overlay(declared, file);

        var byName = classes.ToDictionary(c => c.FullName);
        var modelPackages = classes.Select(c => c.Namespace).ToHashSet();
        var declarations = new Dictionary<string, UiEntityDefinition>();
        var external = new List<UiEntityDefinition>();
        foreach (var (package, definition) in declared.Packages)
            foreach (var (name, entity) in definition.Entities)
            {
                if (byName.TryGetValue(ModelMerger.FullName(package, name), out var c))
                {
                    declarations[c.FullName] = entity;
                    continue;
                }
                var sameName = classes.Where(m => m.Name == name).Select(m => m.Namespace).ToList();
                Require(sameName.Count == 0 || modelPackages.Contains(package),
                    $"The UI declares entity '{name}' in package '{package}', but it lives in '{string.Join("', '", sameName)}'.");
                // Not a model class: a type of the platform (System.Object) or of code; the server checks it exists.
                Require(!modelPackages.Contains(package), $"The UI declares unknown entity '{package}.{name}'.");
                (entity.Name, entity.Package) = (name, package);
                external.Add(entity);
            }

        // Base entities first: a derived entity starts from its base entity's finished UI.
        var merged = new Dictionary<string, UiEntityDefinition>();
        var generated = new Dictionary<string, HashSet<string>>();
        var membersOf = new Dictionary<string, Dictionary<string, MemberKind>>();
        foreach (var c in classes.OrderBy(c => Depth(c, byName)))
        {
            var ui = c.Base == null ? new UiEntityDefinition() : Inherit(merged[c.Base], generated[c.Base]);
            (ui.Name, ui.Package) = (c.Name, c.Namespace);
            if (declarations.TryGetValue(c.FullName, out var declaration))
                OverlayEntity(ui, declaration, c.FullName);
            foreach (var rule in ui.Rules.Where(r => r.Scope == null))
                rule.Scope = c.FullName;
            membersOf[c.FullName] = Members(c, byName, associations);
            foreach (var (name, feature) in ui.CustomFeatures)
            {
                Require(!membersOf[c.FullName].ContainsKey(name), $"UI of '{c.FullName}': custom feature '{name}' has the name of a property or reference.");
                Require(!Reserved.Contains(name), $"UI of '{c.FullName}': custom feature '{name}' has a name that expressions reserve.");
                Require(feature.Expression != "", $"UI of '{c.FullName}': custom feature '{name}' has no expression.");
                Require(feature.Style.GetValueOrDefault(UiStyles.AutoUpdate) is null or bool, $"UI of '{c.FullName}': custom feature '{name}': {UiStyles.AutoUpdate} must be true or false.");
                Require(feature.DataType == null || (Enum.TryParse<PropertyType>(feature.DataType, true, out var type) && type != PropertyType.LocalizedString),
                    $"UI of '{c.FullName}': custom feature '{name}' has unknown data-type '{feature.DataType}' (use string, int, decimal, bool, dateTime, ...).");
                membersOf[c.FullName][name] = MemberKind.Computed;
            }
            if (noEntities.ContainsKey(c.FullName))
                CheckViewModel(ui);
            generated[c.FullName] = Complete(ui, membersOf[c.FullName], isEntity: !noEntities.ContainsKey(c.FullName));
            merged[c.FullName] = ui;
        }

        var result = new UiDefinition { Accent = declared.Accent };
        foreach (var entity in classes.Select(c => merged[c.FullName]).Concat(external))
        {
            if (!result.Packages.TryGetValue(entity.Package, out var package))
                result.Packages[entity.Package] = package = new UiPackageDefinition();
            package.Entities[entity.Name] = entity;
        }
        var all = result.AllEntities().ToList();
        new TextResolver(all).ResolveAll();

        (UiEntityDefinition, Dictionary<string, MemberKind>)? Targets(string entity, string feature)
            => byName.TryGetValue(entity, out var c) && TargetOf(c, feature, byName, associations) is { } t ? (merged[t], membersOf[t]) : null;
        foreach (var c in classes)
            Check(merged[c.FullName], membersOf[c.FullName], Targets);
        foreach (var c in classes)
        {
            CheckRules(merged[c.FullName], membersOf[c.FullName]);
            CheckEvents(merged[c.FullName], membersOf[c.FullName]);
        }
        foreach (var entity in external)
            Require(entity.Rules.Count == 0, $"Rules of '{entity.FullName}': only model classes have rules.");
        foreach (var entity in external)
            Require(entity.Events.Count == 0, $"Events of '{entity.FullName}': only model classes have events.");
        foreach (var entity in external)
            Check(entity, null, Targets);
        var menus = new MenuResolver(all, merged, noEntities);
        foreach (var entity in all)
        {
            CheckMenus(entity, menus);
            CheckWorkflows(entity, menus);
        }
        return result;
    }

    private static ModelClass AsClass(ModelViewModel v)
    {
        var c = new ModelClass(v.Layer, v.Cid, new ClassDefinition { Cid = v.Definition.Cid, Name = v.Name }, v.Namespace);
        c.Properties.AddRange(v.Definition.Properties.Select(p => new ModelProperty(v.Layer, null, new PropertyDefinition { Name = p.Name, Type = p.Type })));
        return c;
    }

    /// <summary>A view model has forms and texts, but nothing that needs objects in the database: nobody lists, finds or saves it.</summary>
    private static void CheckViewModel(UiEntityDefinition ui)
    {
        foreach (var (what, some) in new[] { ("lists", ui.Lists.Count > 0), ("lookups", ui.Lookups.Count > 0), ("menus", ui.Menus.Count > 0), ("workflows", ui.Workflows.Count > 0), ("events", ui.Events.Count > 0) })
            Require(!some, $"UI of '{ui.FullName}': a view model has no {what}.");
        foreach (var rule in ui.Rules)
        {
            Require(rule.Unique == null && rule.NoCycle == null && rule.EmptyOnDelete == null, $"Rule '{rule.Name}' of '{ui.FullName}': a view model is not saved, so it has no rules of the kinds unique, noCycle and emptyOnDelete.");
            Require(rule.When is null or "save", $"Rule '{rule.Name}' of '{ui.FullName}': a view model's rules are checked when its dialog is confirmed; leave out when.");
        }
    }

    /// <summary>Overlays the UI file <paramref name="file"/> onto <paramref name="target"/>.</summary>
    private static void Overlay(UiDefinition target, UiDefinition file)
    {
        target.Accent = Accent(target.Accent, file.Accent);
        var entities = file.Packages.SelectMany(p => p.Value.Entities.Select(e => (Package: p.Key, Name: e.Key, Ui: e.Value)))
            .Concat(file.Entities.Select(e =>
            {
                var dot = e.Key.LastIndexOf('.');
                Require(dot > 0, $"Entity '{e.Key}' needs its full name (Namespace.Name) outside a package.");
                return (Package: e.Key[..dot], Name: e.Key[(dot + 1)..], Ui: e.Value);
            }));
        foreach (var (package, name, ui) in entities)
        {
            if (!target.Packages.TryGetValue(package, out var existing))
                target.Packages[package] = existing = new UiPackageDefinition();
            if (!existing.Entities.TryGetValue(name, out var current))
                existing.Entities[name] = current = new UiEntityDefinition();
            OverlayEntity(current, ui, $"{package}.{name}");
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial System.Text.RegularExpressions.Regex HexColor();

    /// <summary>
    /// Overlays the accent colour, as a map from theme to colour (""): a colour for every theme starts anew, so a lower
    /// layer's colour of one theme does not stay next to it.
    /// </summary>
    private static object? Accent(object? current, object? added)
    {
        if (added == null)
            return current;
        var colors = Normalize(added) is Dictionary<string, object?> map ? map : new Dictionary<string, object?> { [""] = added };
        foreach (var (theme, color) in colors)
            Require(color is string { Length: > 0 }, $"The accent{(theme == "" ? "" : $" of the theme '{theme}'")} must be the name of a colour, e.g. teal, or a hex colour in quotes, e.g. \"#12b886\".");
        foreach (var color in colors.Values.OfType<string>().Where(c => c.StartsWith('#')))
            Require(HexColor().IsMatch(color), $"The accent '{color}' is no hex colour, e.g. \"#12b886\".");
        if (current is not Dictionary<string, object?> lower || colors.ContainsKey(""))
            return colors.Count > 0 ? colors : current;
        var result = new Dictionary<string, object?>(lower);
        foreach (var (theme, color) in colors)
            result[theme] = color;
        return result;
    }

    private static int Depth(ModelClass c, Dictionary<string, ModelClass> classes)
        => c.Base == null ? 0 : 1 + Depth(classes[c.Base], classes);

    /// <summary>The class a reference of <paramref name="c"/> (or one of its base classes) points to.</summary>
    private static string? TargetOf(ModelClass c, string reference, Dictionary<string, ModelClass> classes,
        IReadOnlyList<ModelAssociation> associations)
    {
        for (var x = c; x != null; x = x.Base == null ? null : classes[x.Base])
            foreach (var a in associations)
            {
                if (a.Source.Class == x.FullName && a.Source.Property == reference) return a.Target.Class;
                if (a.Target.Class == x.FullName && a.Target.Property == reference) return a.Source.Class;
            }
        return null;
    }

    // ── Overlay ───────────────────────────────────────────────────────────────

    private static void OverlayEntity(UiEntityDefinition target, UiEntityDefinition ui, string? entity = null)
    {
        Style(target.Style, ui.Style);
        foreach (var (name, text) in ui.Texts)
            if (text == null) target.Texts.Remove(name);
            else target.Texts[name] = Text(target.Texts.GetValueOrDefault(name), text);
        foreach (var (name, feature) in ui.Features)
            OverlayFeature(target.Features.TryGetValue(name, out var f) ? f : target.Features[name] = new UiFeatureDefinition(), feature);
        foreach (var (name, list) in ui.Lists)
            target.Lists[name] = Copy(list);
        foreach (var (name, form) in ui.Forms)
            target.Forms[name] = Copy(form);
        foreach (var (name, lookup) in ui.Lookups)
            target.Lookups[name] = OverlayLookup(target.Lookups.GetValueOrDefault(name), lookup);
        foreach (var (name, feature) in ui.CustomFeatures)
        {
            if (!target.CustomFeatures.TryGetValue(name, out var current))
                target.CustomFeatures[name] = current = new UiCustomFeature();
            current.Expression = feature.Expression != "" ? feature.Expression : current.Expression;
            current.DataType = feature.DataType ?? current.DataType;
            current.Gui = feature.Gui ?? current.Gui;
            Style(current.Style, feature.Style);
        }
        foreach (var (name, menu) in ui.Menus)
            OverlayMenu(target.Menus, name, menu);
        foreach (var workflow in ui.Workflows)
        {
            target.Workflows.RemoveAll(w => w.Type == workflow.Type && w.Name == workflow.Name);
            target.Workflows.Add(Copy(workflow));
        }
        foreach (var rule in ui.Rules.SelectMany(Flatten))
            OverlayRule(target.Rules, rule, entity ?? target.FullName);
        foreach (var e in ui.Events)
            OverlayEvent(target.Events, e, entity ?? target.FullName);
        foreach (var known in ui.Knowns)
        {
            Require(known.Name == UiKnown.Unnamed || target.Knowns.All(k => k.Name != known.Name), $"'{entity ?? target.FullName}' has two known objects named '{known.Name}'.");
            target.Knowns.Add(known);
        }
    }

    /// <summary>A rule, or the rules of a group, each with the group's filter as well.</summary>
    private static IEnumerable<UiRule> Flatten(UiRule rule)
    {
        if (rule.Group is not { } group)
            return [rule];
        return group.Rules.SelectMany(Flatten).Select(r =>
        {
            var copy = Copy(r);
            copy.Filter = group.Filter == null ? r.Filter : r.Filter == null ? group.Filter : $"({group.Filter}) && ({r.Filter})";
            return copy;
        });
    }

    /// <summary>
    /// Adds a rule, replacing one of the same name; one that sets no kind only switches the rule of its name on or off
    /// (kept until there is such a rule: a lower file or the base entity may bring it).
    /// </summary>
    private static void OverlayRule(List<UiRule> rules, UiRule rule, string entity)
    {
        var name = rule.Name ?? DefaultName(rule)
            ?? throw new ModelDefinitionException($"Rules of '{entity}': a rule with an expression needs a name.");
        var existing = rules.FindIndex(r => r.Name == name);
        if (!rule.Kinds().Any() && existing >= 0)
        {
            rules[existing].Enabled = rule.Enabled;
            return;
        }
        var copy = Copy(rule);
        copy.Name = name;
        if (existing >= 0) rules[existing] = copy;
        else rules.Add(copy);
    }

    /// <summary>Adds an event, replacing one of the same name; one that does nothing only switches the event of its name on or off.</summary>
    private static void OverlayEvent(List<UiEvent> events, UiEvent e, string entity)
    {
        var name = e.Name ?? (e.CascadeDelete != null ? $"cascadeDelete:{e.CascadeDelete}" : null)
            ?? throw new ModelDefinitionException($"Events of '{entity}': an event needs a name.");
        var existing = events.FindIndex(x => x.Name == name);
        if (!e.Acts && existing >= 0)
        {
            events[existing].Enabled = e.Enabled;
            return;
        }
        var copy = Copy(e);
        copy.Name = name;
        if (existing >= 0) events[existing] = copy;
        else events.Add(copy);
    }

    /// <summary>The name of a rule from its kind and features, e.g. "unique:Provider,Subject"; null for expression rules.</summary>
    private static string? DefaultName(UiRule r)
        => r.Unique != null ? $"unique:{string.Join(",", r.Unique)}"
            : r.Required != null ? $"required:{r.Required}"
            : r.Range != null ? $"range:{r.Range.Feature}"
            : r.Length != null ? $"length:{r.Length.Feature}"
            : r.Regex != null ? $"regex:{r.Regex.Feature}"
            : r.NoCycle != null ? $"noCycle:{r.NoCycle}"
            : r.EmptyOnDelete != null ? $"emptyOnDelete:{r.EmptyOnDelete}"
            : null;

    private static void OverlayFeature(UiFeatureDefinition target, UiFeatureDefinition feature)
    {
        target.Gui = feature.Gui ?? target.Gui;
        target.EditCondition = feature.EditCondition ?? target.EditCondition;
        target.Edit = feature.Edit ?? target.Edit;
        Style(target.Style, feature.Style);
        if (feature.Lookup != null)
            target.Lookup = OverlayLookup(target.Lookup, feature.Lookup);
    }

    /// <summary>A lookup replaces the current one, or overlays it if it says so (lists in it are replaced as a whole).</summary>
    private static UiLookupDefinition OverlayLookup(UiLookupDefinition? current, UiLookupDefinition lookup)
    {
        if (current == null || !lookup.Overlay)
            return Normalized(Copy(lookup));
        var added = Normalized(Copy(lookup));
        Style(current.Style, added.Style);
        current.Filter = added.Filter ?? current.Filter;
        current.FilterExpression = added.FilterExpression ?? current.FilterExpression;
        current.TextFilter = added.TextFilter ?? current.TextFilter;
        current.FilterFeatures = added.FilterFeatures ?? current.FilterFeatures;
        current.Items = added.Items ?? current.Items;
        current.OrderBy = added.OrderBy ?? current.OrderBy;
        return current;

        static UiLookupDefinition Normalized(UiLookupDefinition l)
        {
            l.Overlay = false;
            l.Style = NormalizedStyle(l.Style);
            foreach (var feature in l.FilterFeatures ?? [])
            {
                feature.Style = NormalizedStyle(feature.Style);
                if (feature.Lookup != null)
                    feature.Lookup = Normalized(feature.Lookup);
            }
            return l;
        }

        static Dictionary<string, object?> NormalizedStyle(Dictionary<string, object?> style)
        {
            var result = new Dictionary<string, object?>();
            Style(result, style);
            return result;
        }
    }

    private static void OverlayMenu(Dictionary<string, UiMenuDefinition> menus, string name, UiMenuDefinition menu)
    {
        if (!menus.TryGetValue(name, out var current) || !menu.Merge)
            menus[name] = current = new UiMenuDefinition();
        Style(current.Style, menu.Style);
        OverlayItems(current.Items, menu.Items);
    }

    private static string NameOf(UiMenuItem item) => item.Group?.Name ?? item.Command?.Name ?? item.Reference?.Name ?? "";

    private static string KindOf(UiMenuItem item) => item.Group != null ? "group" : item.Command != null ? "command" : "reference";

    /// <summary>
    /// Matches items by name: a group or command is overlaid (only what is set changes), a reference is replaced,
    /// an item with a new name is added at the end.
    /// </summary>
    private static void OverlayItems(List<UiMenuItem> target, List<UiMenuItem> items)
    {
        var names = new HashSet<string>();
        foreach (var item in items)
        {
            Require(new object?[] { item.Group, item.Command, item.Reference }.Count(x => x != null) == 1,
                "A menu item is exactly one of group, command or reference.");
            var name = NameOf(item);
            Require(name != "", $"A menu {KindOf(item)} has no name.");
            Require(names.Add(name), $"Menu item '{name}' is declared twice in the same place.");

            var index = target.FindIndex(t => NameOf(t) == name);
            if (index < 0)
                target.Add(item.Reference != null ? Copy(item) : new UiMenuItem
                {
                    Group = item.Group == null ? null : new UiMenuGroup { Name = name },
                    Command = item.Command == null ? null : new UiMenuCommand { Name = name },
                });
            else
                Require(KindOf(target[index]) == KindOf(item), $"Menu item '{name}' is a {KindOf(target[index])} and cannot become a {KindOf(item)}.");
            var existing = target[index < 0 ? ^1 : index];

            if (item.Group is { } group)
            {
                existing.Group!.Title = group.Title == null ? existing.Group.Title : Text(existing.Group.Title, group.Title);
                existing.Group.Icon = group.Icon ?? existing.Group.Icon;
                existing.Group.Filter = group.Filter ?? existing.Group.Filter;
                existing.Group.Priority = group.Priority ?? existing.Group.Priority;
                Style(existing.Group.Style, group.Style);
                OverlayItems(existing.Group.Items, group.Items);
            }
            else if (item.Command is { } command)
            {
                var c = existing.Command!;
                c.Title = command.Title == null ? c.Title : Text(c.Title, command.Title);
                c.Icon = command.Icon ?? c.Icon;
                c.Filter = command.Filter ?? c.Filter;
                c.Shortcut = command.Shortcut ?? c.Shortcut;
                c.Priority = command.Priority ?? c.Priority;
                c.WorkflowType = command.WorkflowType ?? c.WorkflowType;
                c.WorkflowEntity = command.WorkflowEntity ?? c.WorkflowEntity;
                c.WorkflowName = command.WorkflowName ?? c.WorkflowName;
                c.ContextObject = command.ContextObject ?? c.ContextObject;
                Style(c.Style, command.Style);
            }
            else if (index >= 0)
                target[index] = Copy(item);
        }
    }

    /// <summary>Overlays style keys; text keys per culture. A key set to null (~) is removed.</summary>
    private static void Style(Dictionary<string, object?> target, Dictionary<string, object?> added)
    {
        foreach (var (key, value) in added)
            if (value == null) target.Remove(key);
            else target[key] = UiStyles.TextKeys.Contains(key) ? Text(target.GetValueOrDefault(key), value) : Normalize(value);
    }

    /// <summary>Overlays a text per culture; a plain text is the fallback (""), a reference replaces the text.</summary>
    private static object Text(object? current, object added)
    {
        var texts = Normalize(added) is IDictionary<string, object?> map ? map : new Dictionary<string, object?> { [""] = added.ToString() };
        if (current is not Dictionary<string, object?> old || old.ContainsKey(TextResolver.RefKey) || texts.ContainsKey(TextResolver.RefKey))
            return new Dictionary<string, object?>(texts);
        var result = new Dictionary<string, object?>(old);
        foreach (var (culture, text) in texts)
            result[culture] = text;
        return result;
    }

    /// <summary>YAML gives object-keyed maps; turn them into JSON-friendly values (scalars are typed when loading).</summary>
    internal static object? Normalize(object? value) => value switch
    {
        IDictionary<object, object?> map => map.ToDictionary(kv => kv.Key.ToString()!, kv => Normalize(kv.Value)),
        IDictionary<string, object?> map => map.ToDictionary(kv => kv.Key, kv => Normalize(kv.Value)),
        string s => s,
        IEnumerable<object?> list => list.Select(Normalize).ToList(),
        _ => value,
    };

    /// <summary>A deep copy, so later overlays never change a declaration of another layer or entity.</summary>
    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value), UiJson.Options)!;

    // ── Inheritance and defaults ──────────────────────────────────────────────

    /// <summary>A derived entity's start: everything of the base entity but its title, description, plural and generated defaults.</summary>
    private static UiEntityDefinition Inherit(UiEntityDefinition b, HashSet<string> generated)
    {
        var ui = Copy(b);
        ui.Style.Remove(UiStyles.Title);
        ui.Style.Remove(UiStyles.Description);
        ui.Texts.Remove(UiNames.Plural);
        ui.Knowns.Clear();   // objects of the base class
        foreach (var key in generated)
            switch (key.Split('/'))
            {
                case ["lists", var name]: ui.Lists.Remove(name); break;
                case ["forms", var name]: ui.Forms.Remove(name); break;
                case ["lookups", var name]: ui.Lookups.Remove(name); break;
            }
        return ui;
    }

    /// <summary>
    /// Defaults: the class name as title (and plural), a string property as text, a "complete" list with every
    /// property and reference, a "short" list with the text, a "default" form with every property and reference
    /// and a "default" lookup searching the text (a view model has no plural, lists and lookups). Returns what was generated.
    /// </summary>
    private static HashSet<string> Complete(UiEntityDefinition ui, Dictionary<string, MemberKind> members, bool isEntity)
    {
        if (!ui.Style.ContainsKey(UiStyles.Title))
            ui.Style[UiStyles.Title] = new Dictionary<string, object?> { [""] = ui.Name };
        if (isEntity && !ui.Texts.ContainsKey(UiNames.Plural))
            ui.Texts[UiNames.Plural] = Copy(ui.Style[UiStyles.Title]);
        if (!ui.Style.ContainsKey(UiStyles.Text)
            && members.FirstOrDefault(m => m.Value is MemberKind.Text or MemberKind.LocalizedText).Key is { } text)
            ui.Style[UiStyles.Text] = text;
        var textFeature = ui.Style.GetValueOrDefault(UiStyles.Text) as string;

        var generated = new HashSet<string>();
        var features = members.Where(m => m.Value is not (MemberKind.Collection or MemberKind.Computed)).Select(m => m.Key).ToList();
        if (isEntity && ui.Lists.TryAdd(UiNames.CompleteList, new UiListDefinition { Columns = features }))
            generated.Add($"lists/{UiNames.CompleteList}");
        if (isEntity && ui.Lists.TryAdd(UiNames.ShortList, new UiListDefinition { Columns = textFeature == null ? [] : [textFeature] }))
            generated.Add($"lists/{UiNames.ShortList}");
        if (ui.Forms.TryAdd(UiNames.DefaultForm, new UiFormDefinition { Items = [.. features.Select(f => new UiFormItem { Feature = f })] }))
            generated.Add($"forms/{UiNames.DefaultForm}");
        var searchable = textFeature != null && members.GetValueOrDefault(textFeature) == MemberKind.Text;
        if (isEntity && ui.Lookups.TryAdd(UiNames.DefaultLookup, new UiLookupDefinition { TextFilter = searchable ? [textFeature!] : [] }))
            generated.Add($"lookups/{UiNames.DefaultLookup}");
        return generated;
    }

    // ── Checks ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Checks an entity. <paramref name="members"/> is null for entities that are no model classes: their members
    /// are only known at runtime, where the server checks them.
    /// </summary>
    private static void Check(UiEntityDefinition ui, Dictionary<string, MemberKind>? members, Targets targetOf)
    {
        var where = $"UI of '{ui.FullName}'";
        var text = ui.Style.GetValueOrDefault(UiStyles.Text);
        Require(members == null || text == null || (text is string t && members.GetValueOrDefault(t) is MemberKind.Text or MemberKind.LocalizedText),
            $"{where}: text '{text}' must be a string property.");

        foreach (var (name, feature) in ui.Features)
        {
            var at = $"{where}, feature '{name}'";
            Require(members == null || members.ContainsKey(name), $"{at}: no such property or reference.");
            Require(feature.Edit == null || EditModes.Contains(feature.Edit), $"{at}: unknown edit '{feature.Edit}' (use {string.Join(" or ", EditModes)}).");
            CheckChoices(ui, name, feature.Lookup, feature.Style, members, targetOf, at);
        }
        foreach (var (name, list) in ui.Lists)
        {
            var at = $"{where}, list '{name}'";
            Features(list.Columns, members, at);
            Order(list.GroupBy, members, at);
            Order(list.OrderBy, members, at);
            Require(list.Style.GetValueOrDefault(UiStyles.PageLength) is null or (long and > 0L and <= 1000L),
                $"{at}: {UiStyles.PageLength} must be a number between 1 and 1000.");
            CheckAlternative(list.Style, ui.Lists.Keys, ui, "list", at);
        }
        foreach (var (name, form) in ui.Forms)
        {
            CheckItems(form.Items, ui, members, targetOf, "section", $"{where}, form '{name}'");
            CheckRefs(ui, name, [], $"{where}, form '{name}'");
            CheckAlternative(form.Style, ui.Forms.Keys, ui, "form", $"{where}, form '{name}'");
        }
        foreach (var (name, lookup) in ui.Lookups)
            CheckLookup(lookup, ui, members, targetOf, $"{where}, lookup '{name}'");
    }

    private static void CheckAlternative(Dictionary<string, object?> style, IEnumerable<string> names, UiEntityDefinition ui, string kind, string where)
        => Require(style.GetValueOrDefault(UiStyles.MobileAlternative) is not { } other || names.Contains(other.ToString()!),
            $"{where}: '{ui.Name}' has no {kind} '{style.GetValueOrDefault(UiStyles.MobileAlternative)}' ({UiStyles.MobileAlternative}).");

    /// <summary>The target entity (and its members) a reference feature of an entity points to, or null.</summary>
    private delegate (UiEntityDefinition Ui, Dictionary<string, MemberKind> Members)? Targets(string entity, string feature);

    /// <summary>
    /// How a feature (or filter feature) of <paramref name="ui"/> offers its values: a reference chooses objects with a
    /// lookup of its target and a list (style <c>list</c>); a value feature may only have a lookup with fixed items.
    /// </summary>
    private static void CheckChoices(UiEntityDefinition ui, string feature, UiLookupDefinition? lookup, Dictionary<string, object?> style,
        Dictionary<string, MemberKind>? members, Targets targetOf, string where)
    {
        var list = style.GetValueOrDefault(UiStyles.List);
        if (members?.GetValueOrDefault(feature) == MemberKind.Collection)
        {
            Require(lookup == null, $"{where}: a collection has no lookup.");
            CheckCollection(ui, feature, style, targetOf, where);
            return;
        }
        if (members == null || (lookup == null && list == null))
            return;
        if (members.GetValueOrDefault(feature) != MemberKind.Reference)
        {
            Require(lookup is { Items: not null, TextFilter: null, FilterFeatures: null, Filter: null } && list == null && lookup.Style.Count == 0,
                $"{where}: only references have a lookup or a list of choices; a value feature\x27s lookup has items only.");
            return;
        }
        var (target, targetMembers) = targetOf(ui.FullName, feature)!.Value;
        Require(list == null || target.Lists.ContainsKey(list.ToString()!), $"{where}: '{target.Name}' has no list '{list}'.");
        Require(lookup?.Items == null, $"{where}: a reference chooses objects, not items.");
        if (lookup != null)
            CheckLookup(lookup, target, targetMembers, targetOf, $"{where}, lookup");
    }

    /// <summary>A collection shows a list of its target entity and may offer to add, open and delete objects of it.</summary>
    private static void CheckCollection(UiEntityDefinition ui, string feature, Dictionary<string, object?> style, Targets targetOf, string where)
    {
        foreach (var key in UiStyles.CollectionCommands)
            Require(style.GetValueOrDefault(key) is null or bool or string, $"{where}: {key} is true, false or an expression.");
        if (targetOf(ui.FullName, feature) is not { } found)
            return;
        var target = found.Ui;
        Require(style.GetValueOrDefault(UiStyles.List) is not { } list || target.Lists.ContainsKey(list.ToString()!),
            $"{where}: '{target.Name}' has no list '{style.GetValueOrDefault(UiStyles.List)}'.");
        foreach (var key in new[] { UiStyles.AddForm, UiStyles.EditForm })
            Require(style.GetValueOrDefault(key) is not { } form || target.Forms.ContainsKey(form.ToString()!),
                $"{where}: '{target.Name}' has no form '{style.GetValueOrDefault(key)}' ({key}).");
    }

    private static void CheckLookup(UiLookupDefinition lookup, UiEntityDefinition ui, Dictionary<string, MemberKind>? members, Targets targetOf, string where)
    {
        var list = lookup.Style.GetValueOrDefault(UiStyles.List);
        Require(list == null || ui.Lists.ContainsKey(list.ToString()!), $"{where}: '{ui.Name}' has no list '{list}' to show the choices.");
        var names = new HashSet<string>();
        foreach (var feature in lookup.FilterFeatures ?? [])
        {
            var at = $"{where}, filter feature '{feature.Name}'";
            Require(names.Add(feature.Name), $"{at}: is there twice.");
            Features([feature.Name], members, where);
            Require(members == null || members[feature.Name] != MemberKind.LocalizedText,
                $"{where}: cannot filter by '{feature.Name}', a localized string.");
            CheckChoices(ui, feature.Name, feature.Lookup, feature.Style, members, targetOf, at);
        }
        if (members == null)
            return;
        foreach (var field in lookup.TextFilter ?? [])
            Require(members.GetValueOrDefault(field, MemberKind.Collection) == MemberKind.Text,
                $"{where}: text filter feature '{field}' must be a (not localized) string property of '{ui.Name}'.");
        Order(lookup.OrderBy, members, where);
    }

    /// <summary>Checks the items of a section ("section"), a tile ("tile") or tabs ("tabs").</summary>
    private static void CheckItems(List<UiFormItem> items, UiEntityDefinition ui, Dictionary<string, MemberKind>? members, Targets targetOf,
        string container, string where)
    {
        foreach (var item in items)
        {
            var kinds = new (string Kind, object? Value)[] { ("feature", item.Feature), ("section", item.Section), ("tile", item.Tile), ("tabs", item.Tabs), ("choose", item.Choose) }
                .Where(k => k.Value != null).Select(k => k.Kind).ToList();
            Require(kinds.Count == 1, $"{where}: a form item is exactly one of feature, section, tile, tabs or choose.");
            var kind = kinds[0];
            var allowed = container switch { "tile" => ["feature", "section", "choose"], "tabs" => ["section"], _ => new[] { "feature", "section", "tile", "tabs", "choose" } };
            Require(allowed.Contains(kind), $"{where}: a {container} cannot contain a {kind}.");
            if (item.Choose is { } choose)
            {
                // The items of every branch stand where the choose stands.
                Require(choose.When.Count > 0, $"{where}: a choose needs at least one when.");
                foreach (var when in choose.When)
                {
                    Require(!string.IsNullOrWhiteSpace(when.Test), $"{where}: a when needs a test.");
                    CheckItems(when.Items, ui, members, targetOf, container, $"{where}, when '{when.Test}'");
                }
                CheckItems(choose.Else ?? [], ui, members, targetOf, container, $"{where}, else");
                continue;
            }
            if (item.Feature != null)
            {
                Features([item.Feature], members, where, collections: true);
                if (members?.GetValueOrDefault(item.Feature) == MemberKind.Collection)
                    CheckCollection(ui, item.Feature, item.Style, targetOf, $"{where}, feature '{item.Feature}'");
                Require(item.Edit == null || EditModes.Contains(item.Edit), $"{where}, feature '{item.Feature}': unknown edit '{item.Edit}'.");
                Require(item.Style.GetValueOrDefault(UiStyles.AutoUpdate) is null or bool, $"{where}, feature '{item.Feature}': {UiStyles.AutoUpdate} must be true or false.");
                continue;
            }
            var part = (item.Section ?? item.Tile ?? item.Tabs)!;
            var at = $"{where}, {kind}{(part.Name == null ? "" : $" '{part.Name}'")}";
            if (part.Ref != null)
            {
                Require(kind == "section", $"{at}: only a section shows another form.");
                Require(ui.Forms.ContainsKey(part.Ref), $"{at}: there is no form '{part.Ref}' to show.");
                Require(part.Items.Count == 0, $"{at}: a section that shows another form has no items of its own.");
            }
            CheckItems(part.Items, ui, members, targetOf, kind, at);
        }
    }

    /// <summary>A form must not show itself through its sections' references, directly or indirectly.</summary>
    private static void CheckRefs(UiEntityDefinition ui, string form, List<string> path, string where)
    {
        Require(!path.Contains(form), $"{where}: the forms show each other in a circle ({string.Join(" -> ", path.Append(form))}).");
        foreach (var target in Refs(ui.Forms[form].Items))
            CheckRefs(ui, target, [.. path, form], where);
    }

    private static IEnumerable<string> Refs(IEnumerable<UiFormItem> items)
        => items.SelectMany(i => i.Choose is { } choose
            ? Refs(choose.When.SelectMany(w => w.Items).Concat(choose.Else ?? []))
            : (i.Section ?? i.Tile ?? i.Tabs) is { } p ? (p.Ref == null ? [] : new[] { p.Ref }).Concat(Refs(p.Items)) : []);

    private static void CheckMenus(UiEntityDefinition owner, MenuResolver menus)
    {
        foreach (var (name, menu) in owner.Menus)
        {
            var where = $"UI of '{owner.FullName}', menu '{name}'";
            CheckMenuItems(menu.Items, owner, menus, where);
            CheckReferences(menus, owner, name, [], where);
        }
    }

    /// <summary>Checks the rules of a model entity against its members; expressions are checked by the server, which knows the types.</summary>
    private static void CheckRules(UiEntityDefinition ui, Dictionary<string, MemberKind> members)
    {
        foreach (var rule in ui.Rules)
        {
            var at = $"Rule '{rule.Name}' of '{ui.FullName}'";
            var kinds = rule.Kinds().ToList();
            Require(kinds.Count > 0, $"{at} switches a rule on or off, but the entity has no rule of this name.");
            Require(kinds.Count == 1, $"{at} has several kinds ({string.Join(", ", kinds)}); give each its own rule.");
            Require(rule.When is null or "save" or "add" or "delete", $"{at}: when must be save, add or delete.");
            Require(rule.Severity is null or "error" or "warning", $"{at}: severity must be error or warning.");
            Require(rule.EmptyOnDelete == null || rule.When is null or "delete", $"{at}: emptyOnDelete is checked when deleting.");
            void Feature(string feature, string what, params MemberKind[] kinds)
                => Require(members.TryGetValue(feature, out var kind) && kinds.Contains(kind), $"{at}: '{feature}' is no {what} of the entity.");
            foreach (var feature in rule.Unique ?? [])
                Feature(feature, "property or reference", MemberKind.Text, MemberKind.Scalar, MemberKind.Reference);
            Require(rule.Unique is null or { Count: > 0 }, $"{at}: unique needs at least one feature.");
            if (rule.Required != null) Feature(rule.Required, "property or reference", MemberKind.Text, MemberKind.LocalizedText, MemberKind.Scalar, MemberKind.Reference);
            if (rule.Range != null) Feature(rule.Range.Feature, "value property", MemberKind.Scalar);
            if (rule.Length != null) Feature(rule.Length.Feature, "text property", MemberKind.Text);
            if (rule.Regex != null)
            {
                Feature(rule.Regex.Feature, "text property", MemberKind.Text);
                try { _ = new System.Text.RegularExpressions.Regex(rule.Regex.Pattern); }
                catch (ArgumentException e) { throw new ModelDefinitionException($"{at}: pattern '{rule.Regex.Pattern}' is no regular expression: {e.Message}"); }
            }
            if (rule.NoCycle != null) Feature(rule.NoCycle, "reference", MemberKind.Reference);
            if (rule.EmptyOnDelete != null) Feature(rule.EmptyOnDelete, "collection", MemberKind.Collection);
            foreach (var feature in rule.Features ?? [])
                Require(members.ContainsKey(feature), $"{at}: '{feature}' is no feature of the entity.");
        }
    }

    /// <summary>Checks the events of a model entity; their steps are compiled by the server, which knows the types.</summary>
    private static void CheckEvents(UiEntityDefinition ui, Dictionary<string, MemberKind> members)
    {
        foreach (var e in ui.Events)
        {
            var at = $"Event '{e.Name}' of '{ui.FullName}'";
            Require(e.Acts, e.On == null && e.Condition == null && e.Properties == null
                ? $"{at} switches an event on or off, but the entity has no event of this name."
                : $"{at} has no steps: give it at least one.");
            var on = e.On ?? (e.CascadeDelete != null ? "deleting" : null);
            Require(on is "created" or "saving" or "deleting", $"{at}: on must be created, saving or deleting.");
            Require(e.Properties == null || on == "saving", $"{at}: properties are for events on saving.");
            foreach (var p in e.Properties ?? [])
                Require(members.TryGetValue(p, out var kind) && kind is not (MemberKind.Collection or MemberKind.Computed), $"{at}: '{p}' is no property or reference of the entity.");
            if (e.CascadeDelete != null)
            {
                Require(on == "deleting" && e.Steps.Count == 0, $"{at}: cascadeDelete is an event on deleting, without steps.");
                Require(members.GetValueOrDefault(e.CascadeDelete) == MemberKind.Collection, $"{at}: '{e.CascadeDelete}' is no collection of the entity.");
            }
            CheckEventSteps(e.Steps, at);
        }
    }

    private static void CheckEventSteps(List<UiWorkflowStep> steps, string at)
    {
        foreach (var step in steps)
        {
            Require(step.Message == null && step.Question == null && step.SelectObject == null && step.EditForm == null && step.ShowForm == null && step.Save == null,
                $"{at}: an event asks nothing and saves nothing (the commit it runs in saves); use script, set, create, delete, if or service.");
            if (step.If is { } branch)
            {
                CheckEventSteps(branch.Then, at);
                CheckEventSteps(branch.Else ?? [], at);
            }
        }
    }

    private static void CheckWorkflows(UiEntityDefinition owner, MenuResolver menus)
    {
        foreach (var e in owner.Events)
            CheckSteps(e.Steps, menus, $"Event '{e.Name}' of '{owner.FullName}'");
        foreach (var workflow in owner.Workflows)
        {
            var where = $"Workflow '{workflow.Name}' of '{owner.FullName}'";
            Require(workflow.Type == CustomWorkflow, $"{where}: type must be {CustomWorkflow}.");
            Require(workflow.Name != "", $"A workflow of '{owner.FullName}' has no name.");
            CheckSteps(workflow.Steps, menus, where);
        }
    }

    private static void CheckSteps(List<UiWorkflowStep> steps, MenuResolver menus, string where)
    {
        void Variable(string? name, string at)
            => Require(name is { Length: > 0 } && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_')
                       && !Reserved.Contains(name), $"{at}: '{name}' is no name for a variable (letters, digits, _; not {string.Join(", ", Reserved)}).");
        UiEntityDefinition Model(string entity, string at, bool viewModels = false)
        {
            var ui = menus.Models.GetValueOrDefault(entity);
            var plain = ui == null ? menus.Models.Values.Where(e => e.Name == entity).Select(e => e.FullName).ToList() : [];
            Require(ui != null, $"{at}: unknown entity '{entity}'" + (plain.Count > 0 ? $"; use the full name ({string.Join(" or ", plain)})." : "."));
            Require(viewModels || !menus.ViewModels.ContainsKey(ui!.FullName), $"{at}: '{entity}' is a view model; there are no objects of it to choose.");
            return ui!;
        }

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var kinds = new (string Kind, object? Value)[]
            {
                ("script", step.Script), ("set", step.Set), ("create", step.Create), ("save", step.Save), ("delete", step.Delete),
                ("if", step.If), ("message", step.Message), ("question", step.Question), ("selectObject", step.SelectObject),
                ("editForm", step.EditForm), ("showForm", step.ShowForm), ("service", step.Service),
            }.Where(k => k.Value != null).Select(k => k.Kind).ToList();
            var at = $"{where}, step {i + 1}";
            Require(kinds.Count == 1, $"{at}: a step is exactly one of script, set, create, save, delete, if, message, question, selectObject, editForm, showForm or service.");
            at = $"{at} ({kinds[0]})";
            switch (step)
            {
                case { Script: "" }:
                    Require(false, $"{at}: needs an expression.");
                    break;
                case { Service: { } service }:
                    Require(service.Type != "", $"{at}: needs the full name of a module service.");
                    Variable(service.Variable, at);
                    break;
                case { Set: { } set }:
                    Require((set.Feature == null) != (set.Variable == null), $"{at}: sets either a feature or a variable.");
                    Require(set.Object == null || set.Feature != null, $"{at}: an object only goes with a feature.");
                    Require(set.Value != "", $"{at}: needs a value.");
                    if (set.Variable != null) Variable(set.Variable, at);
                    break;
                case { Create: { } create }:
                    var created = Model(create.Entity, at, viewModels: true);
                    Variable(create.Variable, at);
                    if (create.Arguments is { Count: > 0 } arguments)
                    {
                        Require(menus.ViewModels.TryGetValue(created.FullName, out var viewModel), $"{at}: '{created.Name}' is no view model; only those have constructors to give arguments to.");
                        Require(viewModel!.Definition.Constructors.Any(c => c.Parameters.Select(p => p.Name).ToHashSet().SetEquals(arguments.Keys)),
                            $"{at}: '{created.Name}' has no constructor with the parameters {string.Join(", ", arguments.Keys)}.");
                        foreach (var (name, value) in arguments)
                            Require(!string.IsNullOrWhiteSpace(value), $"{at}: the argument '{name}' has no value.");
                    }
                    break;
                case { If: { } branch }:
                    Require(branch.Test != "", $"{at}: needs a test.");
                    CheckSteps(branch.Then, menus, $"{at}, then");
                    CheckSteps(branch.Else ?? [], menus, $"{at}, else");
                    break;
                case { Message: { } message }:
                    Require(message.Text != null, $"{at}: needs a text.");
                    Require(message.Severity == null || Severities.Contains(message.Severity), $"{at}: severity must be {string.Join(", ", Severities)}.");
                    break;
                case { Question: { } question }:
                    Require(question.Text != null, $"{at}: needs a text.");
                    if (question.Variable != null) Variable(question.Variable, at);
                    break;
                case { SelectObject: { } select }:
                    var ui = Model(select.Entity, at);
                    Variable(select.Variable, at);
                    Require(select.Lookup == null || ui.Lookups.ContainsKey(select.Lookup), $"{at}: '{ui.Name}' has no lookup '{select.Lookup}'.");
                    Require(select.List == null || ui.Lists.ContainsKey(select.List), $"{at}: '{ui.Name}' has no list '{select.List}'.");
                    break;
            }
        }
    }

    private static void CheckMenuItems(List<UiMenuItem> items, UiEntityDefinition owner, MenuResolver menus, string where)
    {
        foreach (var item in items)
        {
            if (item.Group is { } group)
            {
                Require(group.Name != "", $"{where}: a group has no name.");
                CheckMenuItems(group.Items, owner, menus, $"{where}, group '{group.Name}'");
            }
            if (item.Command is { } command)
            {
                var at = $"{where}, command '{command.Name}'";
                Require(command.Name != "", $"{where}: a command has no name.");
                Require(WorkflowTypes.Contains(command.WorkflowType), $"{at}: workflowType must be {string.Join(" or ", WorkflowTypes)}.");
                if (command.WorkflowType == CustomWorkflow)
                {
                    Require(!string.IsNullOrEmpty(command.WorkflowName), $"{at}: a Custom command needs a workflowName.");
                    Require(command.ContextObject is null or "this", $"{at}: contextObject must be 'this' (the object the menu is shown for) or left out.");
                    var on = command.WorkflowEntity == null ? owner : menus.Entity(command.WorkflowEntity);
                    Require(on != null, $"{at}: unknown workflowEntity '{command.WorkflowEntity}'.");
                    Require(menus.FindWorkflow(on!, CustomWorkflow, command.WorkflowName!) != null,
                        $"{at}: '{on!.FullName}' has no workflow '{command.WorkflowName}' (nor have its base entities or System.Object).");
                    continue;
                }
                // The full name only: a plain name could turn ambiguous once another layer adds a class of that name.
                var ui = command.WorkflowEntity == null ? null : menus.Models.GetValueOrDefault(command.WorkflowEntity);
                var plain = ui == null ? menus.Models.Values.Where(e => e.Name == command.WorkflowEntity).Select(e => e.FullName).ToList() : [];
                Require(ui != null, $"{at}: unknown workflowEntity '{command.WorkflowEntity}'" +
                    (plain.Count > 0 ? $"; use the full name ({string.Join(" or ", plain)})." : "."));
                Require(!menus.ViewModels.ContainsKey(ui!.FullName), $"{at}: '{ui.FullName}' is a view model; only a workflow opens its form (editForm).");
                foreach (var (key, names) in new (string, IEnumerable<string>)[] { (UiStyles.List, ui!.Lists.Keys), (UiStyles.Lookup, ui.Lookups.Keys), (UiStyles.FormName, ui.Forms.Keys) })
                    if (command.Style.GetValueOrDefault(key) is { } name)
                        Require(names.Contains(name.ToString()), $"{at}: '{ui.Name}' has no {key.Replace("-name", "")} '{name}'.");
            }
            if (item.Reference is { } reference)
            {
                var target = reference.Entity == null ? owner : menus.Entity(reference.Entity);
                Require(target != null, $"{where}: unknown entity '{reference.Entity}'.");
                Require(menus.Find(target!, reference.Menu) != null, $"{where}: there is no menu '{reference.Menu}' of '{target!.FullName}' to show.");
            }
        }
    }

    private static void CheckReferences(MenuResolver menus, UiEntityDefinition owner, string name, List<string> path, string where)
    {
        var (menuOwner, menu) = menus.Find(owner, name)!.Value;
        var key = $"{menuOwner.FullName}/{name}";
        Require(!path.Contains(key), $"{where}: the menus show each other in a circle ({string.Join(" -> ", path.Append(key))}).");
        foreach (var reference in References(menu.Items))
            CheckReferences(menus, reference.Entity == null ? owner : menus.Entity(reference.Entity)!, reference.Menu, [.. path, key], where);
    }

    private static IEnumerable<UiMenuReference> References(IEnumerable<UiMenuItem> items)
        => items.SelectMany(i => i.Reference != null ? [i.Reference] : References(i.Group?.Items ?? []));

    /// <summary>Finds menus as the server does: of the entity, else of its base entities, else of System.Object.</summary>
    private sealed class MenuResolver(List<UiEntityDefinition> all, Dictionary<string, UiEntityDefinition> models, Dictionary<string, ModelViewModel> viewModels)
    {
        /// <summary>The full names of those of <see cref="Models"/> that are no entities.</summary>
        public Dictionary<string, ModelViewModel> ViewModels { get; } = viewModels;

        public Dictionary<string, UiEntityDefinition> Models { get; } = models;

        /// <summary>A model entity by its full name, or by its plain name while that is unique.</summary>
        public UiEntityDefinition? Model(string name)
        {
            if (Models.TryGetValue(name, out var exact))
                return exact;
            var matches = Models.Values.Where(e => e.Name == name).ToList();
            Require(matches.Count <= 1, $"Entity '{name}' is ambiguous ({string.Join(", ", matches.Select(e => e.FullName))}); use the full name.");
            return matches.SingleOrDefault();
        }

        /// <summary>A model entity (see <see cref="Model"/>), or any entity by its full name.</summary>
        public UiEntityDefinition? Entity(string name) => Model(name) ?? all.FirstOrDefault(e => e.FullName == name);

        /// <summary>A workflow as the server finds it: of the entity (which holds its base entities' ones), else of System.Object.</summary>
        public UiWorkflow? FindWorkflow(UiEntityDefinition owner, string type, string name)
            => owner.Workflows.FirstOrDefault(w => w.Type == type && w.Name == name)
               ?? Entity($"{UiNames.RootPackage}.{UiNames.RootEntity}")?.Workflows.FirstOrDefault(w => w.Type == type && w.Name == name);

        public (UiEntityDefinition Owner, UiMenuDefinition Menu)? Find(UiEntityDefinition owner, string name)
        {
            // A model entity holds its base entities' menus already (inherited when merging).
            if (owner.Menus.TryGetValue(name, out var menu))
                return (owner, menu);
            var root = Entity($"{UiNames.RootPackage}.{UiNames.RootEntity}");
            return root != null && root.Menus.TryGetValue(name, out menu) ? (root, menu) : null;
        }
    }

    private static void Features(IEnumerable<string> features, Dictionary<string, MemberKind>? members, string where, bool collections = false)
    {
        foreach (var feature in features)
        {
            if (members == null)
                return;
            Require(members.TryGetValue(feature, out var kind), $"{where}: '{feature}' is no property or reference of the entity.");
            Require(collections || kind != MemberKind.Collection, $"{where}: '{feature}' is a collection and cannot be shown here.");
        }
    }

    private static void Order(List<string>? orderBy, Dictionary<string, MemberKind>? members, string where)
    {
        foreach (var entry in orderBy ?? [])
        {
            if (members == null)
                return;
            var (field, _) = UiNames.ParseOrder(entry);
            Require(members.GetValueOrDefault(field, MemberKind.Collection) is MemberKind.Text or MemberKind.Scalar or MemberKind.Computed,
                $"{where}: cannot order by '{entry}'; use a property or custom feature, optionally followed by ' desc'.");
        }
    }

    /// <summary>Properties and navigations of a class including inherited ones, base class first.</summary>
    private static Dictionary<string, MemberKind> Members(ModelClass c, Dictionary<string, ModelClass> classes,
        IReadOnlyList<ModelAssociation> associations)
    {
        var chain = new List<ModelClass>();
        for (var x = c; x != null; x = x.Base == null ? null : classes[x.Base])
            chain.Insert(0, x);

        var members = new Dictionary<string, MemberKind>();
        foreach (var level in chain)
        {
            foreach (var p in level.Properties)
                members[p.Definition.Name] = p.Definition.Type switch
                {
                    PropertyType.String => MemberKind.Text,
                    PropertyType.LocalizedString => MemberKind.LocalizedText,
                    _ => MemberKind.Scalar,
                };
            foreach (var end in associations.SelectMany(a => new[] { a.Source, a.Target }).Where(e => e.Class == level.FullName && e.Property != ""))
                members[end.Property] = end.Multiplicity == Multiplicity.Many ? MemberKind.Collection : MemberKind.Reference;
        }
        return members;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }

    // ── Text references ───────────────────────────────────────────────────────

    /// <summary>Replaces every <c>{ ref: ... }</c> text with the texts it points to, following chains of references.</summary>
    private sealed class TextResolver(List<UiEntityDefinition> entities)
    {
        public const string RefKey = "ref";

        public void ResolveAll()
        {
            foreach (var e in entities)
            {
                foreach (var menu in e.Menus.Values)
                    ResolveItems(menu.Items, e.FullName);
                foreach (var workflow in e.Workflows)
                    ResolveSteps(workflow.Steps, e.FullName);
                foreach (var rule in e.Rules)
                    rule.Text = Resolve(rule.Text, e.FullName);
                ResolveStyle(e.Style, e.FullName);
                foreach (var name in e.Texts.Keys.ToList())
                    e.Texts[name] = Resolve(e.Texts[name], e.FullName);
                foreach (var feature in e.CustomFeatures.Values)
                    ResolveStyle(feature.Style, e.FullName);
                foreach (var feature in e.Features.Values)
                    ResolveStyle(feature.Style, e.FullName);
                foreach (var list in e.Lists.Values)
                {
                    ResolveStyle(list.Style, e.FullName);
                    foreach (var style in list.ColumnStyles.Values)
                        ResolveStyle(style, e.FullName);
                }
                foreach (var form in e.Forms.Values)
                {
                    ResolveStyle(form.Style, e.FullName);
                    ResolveFormItems(form.Items, e.FullName);
                }
                foreach (var lookup in e.Lookups.Values.Concat(e.Features.Values.Select(f => f.Lookup)).OfType<UiLookupDefinition>())
                {
                    ResolveStyle(lookup.Style, e.FullName);
                    foreach (var filter in lookup.FilterFeatures ?? [])
                        ResolveStyle(filter.Style, e.FullName);
                }
            }
        }

        private void ResolveStyle(Dictionary<string, object?> style, string? owner)
        {
            foreach (var key in UiStyles.TextKeys.Where(style.ContainsKey))
                style[key] = Resolve(style[key], owner);
        }

        private void ResolveFormItems(List<UiFormItem> items, string owner)
        {
            foreach (var item in items)
            {
                ResolveStyle(item.Style, owner);
                if ((item.Section ?? item.Tile ?? item.Tabs) is { } part)
                {
                    ResolveStyle(part.Style, owner);
                    ResolveFormItems(part.Items, owner);
                }
            }
        }

        private void ResolveItems(List<UiMenuItem> items, string? owner)
        {
            foreach (var item in items)
            {
                if (item.Group is { } group)
                {
                    group.Title = group.Title == null ? null : Resolve(Text(null, group.Title), owner);
                    ResolveItems(group.Items, owner);
                }
                if (item.Command is { } command)
                    command.Title = command.Title == null ? null : Resolve(Text(null, command.Title), owner);
            }
        }

        private void ResolveSteps(List<UiWorkflowStep> steps, string owner)
        {
            foreach (var step in steps)
            {
                if (step.Message is { } message) message.Text = Resolve(message.Text, owner);
                if (step.Question is { } question) question.Text = Resolve(question.Text, owner);
                if (step.SelectObject is { } select) select.Title = Resolve(select.Title, owner);
                if (step.If is { } branch)
                {
                    ResolveSteps(branch.Then, owner);
                    ResolveSteps(branch.Else ?? [], owner);
                }
            }
        }

        private object? Resolve(object? texts, string? owner) => Resolve(texts, owner, []);

        private object? Resolve(object? texts, string? owner, List<string> path)
        {
            if (texts is not Dictionary<string, object?> map || !map.TryGetValue(RefKey, out var value))
                return texts;
            var target = value?.ToString() ?? "";
            Require(map.Count == 1, $"Text reference '{target}' cannot be combined with texts.");
            Require(!path.Contains(target), $"Text references form a circle ({string.Join(" -> ", path.Append(target))}).");

            // "Entity/Text", "Entity.Feature" or "Feature"; the entity may carry its namespace.
            var slash = target.IndexOf('/');
            var dot = target.LastIndexOf('.');
            string? entity;
            string rest;
            if (slash > 0) (entity, rest) = (target[..slash], target[(slash + 1)..]);
            else if (dot > 0) (entity, rest) = (target[..dot], target[(dot + 1)..]);
            else (entity, rest) = (owner, target);
            Require(entity != null, $"Text reference '{target}' needs an entity here (Entity.Feature or Entity/Text).");
            var package = entity!.Contains('.') ? entity[..entity.LastIndexOf('.')] : null;
            entity = entity[(entity.LastIndexOf('.') + 1)..];
            var candidates = entities.Where(e => e.Name == entity && (package == null || e.Package == package)).ToList();
            Require(candidates.Count <= 1, $"Text reference '{target}': '{entity}' is ambiguous; use the entity's full name.");
            var ui = candidates.SingleOrDefault();
            Require(ui != null,
                $"Text reference '{target}': unknown entity '{(package == null ? "" : package + ".")}{entity}'.");

            object? found;
            if (slash > 0)
                Require(ui!.Texts.TryGetValue(rest, out found), $"Text reference '{target}': '{entity}' has no text '{rest}'.");
            else
                // Any feature of the entity may be referenced; one without a title shows its name.
                found = (ui!.Features.GetValueOrDefault(rest)?.Style ?? ui.CustomFeatures.GetValueOrDefault(rest)?.Style)?.GetValueOrDefault(UiStyles.Title)
                        ?? new Dictionary<string, object?> { [""] = rest };
            return Resolve(found, ui.FullName, [.. path, target]);
        }
    }
}
