using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

public class UiMergeTests
{
    private const string ModelYaml = """
        name: Base
        namespace: T
        cidPrefix: 1
        classes:
          - cid: 1
            name: Contact
            properties:
              - { id: 1, name: Name, type: string, required: true }
              - { id: 2, name: Age, type: int }
              - { id: 3, name: Title, type: localizedString }
          - cid: 2
            name: Employee
            base: Contact
            properties:
              - { id: 1, name: Staff, type: string }
        associations:
          - id: 1
            source: { class: Contact, property: Boss, multiplicity: "0..1" }
            target: { class: Contact, property: Team, multiplicity: "*" }
        """;

    private const string BaseUiYaml = """
        packages:
          System:
            entities:
              Object:
                menus:
                  main:
                    items:
                      - group:
                          name: data
                          title: { "": Data }
                          items:
                            - command: { name: contacts, workflowType: View, workflowEntity: T.Contact }
                            - command: { name: employees, workflowType: View, workflowEntity: T.Employee }
          T:
            entities:
              Contact:
                style: { title: { "": Contact, de: Kontakt, fr: Contact }, accent: blue, width: 10 }
                texts:
                  Hint: { "": Fill in the name. }
                features:
                  Name: { gui: text, style: { title: { "": Name, de: Name } } }
                lists:
                  complete: { columns: [Name, Age], orderBy: [Name] }
                  short: { columns: [Name] }
                forms:
                  default:
                    items:
                      - section:
                          name: general
                          style: { title: { "": General } }
                          items:
                            - feature: Name
                            - feature: Age
                            - tile: { name: inner, items: [{ feature: Boss }] }
                      - feature: Title
                  extra:
                    items: [{ feature: Age }]
                lookups:
                  default: { textFilter: [Name], style: { list: short } }
                menus:
                  toolbar:
                    items: [{ command: { name: edit, workflowType: Add, workflowEntity: T.Contact } }]
        """;

    /// <summary>The UI files, in load order, merged over the model.</summary>
    private static MergedModel Merge(params string[] ui) => ModelMerger.Merge([LayerLoader.Parse(ModelYaml)], "Base", ui.Select(LayerLoader.ParseUi));

    private static UiEntityDefinition Ui(string name, params string[] ui) => Merge(ui).Ui.AllEntities().Single(e => e.Name == name);

    private static string Error(params string[] ui) => Assert.Throws<ModelDefinitionException>(() => Merge(ui)).Message;

    /// <summary>The yaml without its common indentation, then indented by <paramref name="by"/>.</summary>
    private static string Indent(string yaml, int by)
    {
        var lines = yaml.Split('\n');
        var common = lines.Where(l => l.Trim() != "").Min(l => l.Length - l.TrimStart().Length);
        return string.Join("\n", lines.Select(l => l.Trim() == "" ? "" : new string(' ', by) + l[common..]));
    }

    /// <summary>A UI file that changes an entity: Contact, or another one by its package.</summary>
    private static string Entity(string entity, string name = "Contact", string package = "T")
        => $"packages:\n  {package}:\n    entities:\n      {name}:\n" + Indent(entity, 8);

    /// <summary>A UI file that changes the global menus (those of System.Object).</summary>
    private static string Menus(string menus) => Entity("menus:\n" + Indent(menus, 2), "Object", "System");

    /// <summary>A text of the merged UI for a culture.</summary>
    private static object? Text(object? texts, string culture = "") => ((Dictionary<string, object?>)texts!)[culture];

    private static string Accent(params string[] ui)
        => Merge(ui).Ui.Accent is Dictionary<string, object?> colors ? string.Join(", ", colors.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}={c.Value}")) : "none";

    [Fact]
    public void TheAccent_IsForEveryThemeOrByTheme_AndAHigherColourForEveryThemeStartsAnew()
    {
        Assert.Equal("none", Accent("packages: {}"));
        Assert.Equal("=teal", Accent("accent: teal"));
        Assert.Equal("=#12B886, dark=#1ba", Accent("""accent: { "": "#12B886", dark: "#1ba" }"""));
        Assert.Equal("=teal, dark=cyan", Accent("""accent: { "": teal, dark: cyan }"""));
        Assert.Equal("=teal", Accent("accent: teal", "packages: {}"));                                       // a layer that sets none
        Assert.Equal("=teal, dark=lime", Accent("""accent: { "": teal, dark: cyan }""", "accent: { dark: lime }"));
        Assert.Equal("=red", Accent("""accent: { "": teal, dark: cyan }""", "accent: red"));                 // for the dark theme, too
    }

    [Theory]
    [InlineData("accent: 7", "The accent must be")]
    [InlineData("accent: { dark: }", "The accent of the theme 'dark' must be")]
    [InlineData("accent: [red]", "The accent must be")]
    [InlineData("accent: \"#12b88\"", "'#12b88' is no hex colour")]
    public void AnAccentThatIsNoColourName_IsRejected(string ui, string message) => Assert.Contains(message, Error(ui));

    [Fact]
    public void TheAccent_IsReadBackFromJson_AndBelongsInUiFiles()
    {
        var ui = UiJson.Read(System.Text.Json.JsonSerializer.Serialize(Merge("""accent: { "": teal, dark: cyan }""").Ui));

        Assert.Equal(("teal", "cyan"), (Text(ui.Accent), Text(ui.Accent, "dark")));
        foreach (var parse in new Func<string, UiDefinition>[] { LayerLoader.ParseWorkflows, LayerLoader.ParseRules, LayerLoader.ParseEvents })
            Assert.Contains("belongs in a UI file", Assert.Throws<ModelDefinitionException>(() => parse("accent: teal")).Message);
    }

    private static List<string> Features(IEnumerable<UiFormItem> items)
        => [.. items.SelectMany(i => i.Feature != null ? [i.Feature] : Features((i.Section ?? i.Tile ?? i.Tabs)!.Items))];

    // ── Defaults ──────────────────────────────────────────────────────────────

    [Fact]
    public void EntityWithoutUi_GetsDefaultListsFormAndLookup()
    {
        var employee = Ui("Employee");

        Assert.Equal(("Employee", "Employee", "Name"), (Text(employee.Style["title"]), Text(employee.Texts["Plural"]), employee.Style["text"]));
        Assert.Equal(["Name", "Age", "Title", "Boss", "Staff"], employee.Lists["complete"].Columns);   // no collections (Team)
        Assert.Equal(["Name"], employee.Lists["short"].Columns);
        Assert.Equal(["Name", "Age", "Title", "Boss", "Staff"], Features(employee.Forms["default"].Items));
        Assert.Equal(["Name"], employee.Lookups["default"].TextFilter!);
    }

    [Fact]
    public void Entities_HaveSeveralNamedListsFormsLookupsAndMenus()
    {
        var ui = Ui("Contact", BaseUiYaml);

        Assert.Equal(["complete", "short"], ui.Lists.Keys);
        Assert.Equal(["default", "extra"], ui.Forms.Keys);
        Assert.Equal("short", ui.Lookups["default"].Style["list"]);
        Assert.Equal("toolbar", Assert.Single(ui.Menus.Keys));
        Assert.Equal("T.Contact", ui.FullName);
    }

    // ── Layering ──────────────────────────────────────────────────────────────

    [Fact]
    public void LaterFile_ReplacesListsAndFormsAndOverlaysStylesTextsAndFeatures()
    {
        var ui = Ui("Contact", BaseUiYaml, Entity("""
                  style: { title: { "": Person } }
                  texts: { Hint: { de: Name eingeben. } }
                  features:
                    Name: { edit: add, style: { title: { "": Full name } } }
                  lists:
                    complete: { columns: [Boss] }
                    wide: { columns: [Name, Age, Boss], groupBy: [Age] }
                  forms:
                    default: { items: [{ feature: Age }] }
            """));

        Assert.Equal(new Dictionary<string, object?> { [""] = "Person", ["de"] = "Kontakt", ["fr"] = "Contact" }, ui.Style["title"]);
        Assert.Equal(("Fill in the name.", "Name eingeben."), (Text(ui.Texts["Hint"]), Text(ui.Texts["Hint"], "de")));
        var name = ui.Features["Name"];
        Assert.Equal(("Full name", "Name", "text", "add"), (Text(name.Style["title"]), Text(name.Style["title"], "de"), name.Gui, name.Edit));
        Assert.Equal(["Boss"], ui.Lists["complete"].Columns);                   // replaced as a whole
        Assert.Empty(ui.Lists["complete"].OrderBy);
        Assert.Equal(["complete", "short", "wide"], ui.Lists.Keys);
        Assert.Equal(["Age"], Features(ui.Forms["default"].Items));
        Assert.Equal(["Age"], Features(ui.Forms["extra"].Items));                // untouched
    }

    [Fact]
    public void UiFiles_AreOverlaidInTheirOrder()
    {
        var first = Entity("      style: { a: 1, b: 1 }");
        var second = Entity("      style: { b: 2 }");

        Assert.Equal((1L, 2L), (Ui("Contact", first, second).Style["a"], Ui("Contact", first, second).Style["b"]));
        Assert.Equal(1L, Ui("Contact", second, first).Style["b"]);
    }

    [Fact]
    public void Lookups_AreReplacedUnlessTheyOverlay()
    {
        var replaced = Ui("Contact", BaseUiYaml, Entity("      lookups: { default: { filterFeatures: [Age] } }")).Lookups["default"];
        var overlaid = Ui("Contact", BaseUiYaml, Entity("      lookups: { default: { overlay: true, filterFeatures: [Age] } }")).Lookups["default"];

        Assert.Equal((null, 0), (replaced.TextFilter, replaced.Style.Count));
        Assert.Equal(["Name"], overlaid.TextFilter!);
        Assert.Equal(("short", "Age"), (overlaid.Style["list"], overlaid.FilterFeatures!.Single().Name));
    }

    [Fact]
    public void FeatureLookups_AreReplacedUnlessTheyOverlay()
    {
        var lookup = Ui("Contact", BaseUiYaml,
                Entity("      features: { Boss: { lookup: { textFilter: [Name], filter: Bosses } } }"),
                Entity("      features: { Boss: { lookup: { overlay: true, filterFeatures: [Age] } } }"))
            .Features["Boss"].Lookup!;

        Assert.Equal(("Bosses", "Name", "Age"), (lookup.Filter, lookup.TextFilter!.Single(), lookup.FilterFeatures!.Single().Name));
    }

    // ── Menus ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Menus_OverlayItemsByName()
    {
        var menus = Ui("Object", BaseUiYaml, Menus("""
                  main:
                    items:
                      - group:
                          name: data
                          title: { de: Daten }
                          items:
                            - command: { name: contacts, icon: person }
                            - group: { name: more, items: [{ reference: { name: r, menu: extras } }] }
                      - command: { name: top, workflowType: View, workflowEntity: T.Contact }
                  extras:
                    items: [{ command: { name: x, workflowType: View, workflowEntity: T.Employee } }]
            """), Menus("""
                  main:
                    items:
                      - group: { name: data, items: [{ group: { name: more, items: [{ reference: { name: r, menu: other } }] } }] }
                  other:
                    items: [{ command: { name: y, workflowType: View, workflowEntity: T.Contact } }]
            """)).Menus;

        var items = menus["main"].Items;
        Assert.Equal(["group", "command"], items.Select(i => i.Group != null ? "group" : "command"));    // groups and commands in any order
        var data = items[0].Group!;
        Assert.Equal(new Dictionary<string, object?> { [""] = "Data", ["de"] = "Daten" }, data.Title);
        Assert.Equal(["contacts", "employees", null], data.Items.Select(i => i.Command?.Name));
        var contacts = data.Items[0].Command!;
        Assert.Equal(("View", "T.Contact", "person"), (contacts.WorkflowType, contacts.WorkflowEntity, contacts.Icon));   // only the icon changed
        Assert.Equal("other", Assert.Single(data.Items[2].Group!.Items).Reference!.Menu);                             // replaced by name
        Assert.Equal(["main", "extras", "other"], menus.Keys);
    }

    [Fact]
    public void Menu_WithMergeFalse_ReplacesTheEarlierOne()
    {
        var main = Ui("Object", BaseUiYaml, Menus("""
                  main:
                    merge: false
                    items: [{ command: { name: only, workflowType: View, workflowEntity: T.Contact } }]
            """)).Menus["main"];

        Assert.Equal("only", Assert.Single(main.Items).Command!.Name);
    }

    [Fact]
    public void DerivedEntity_HasItsBaseEntitysMenus()
        => Assert.Equal("toolbar", Assert.Single(Ui("Employee", BaseUiYaml).Menus.Keys));

    [Fact]
    public void MenuReference_FindsTheMenuOfTheEntityOrSystemObject()
    {
        var contact = Ui("Contact", BaseUiYaml, Entity("""
                  menus:
                    more:
                      items: [{ reference: { name: a, menu: toolbar } }, { reference: { name: b, menu: main } }, { reference: { name: c, menu: main, entity: System.Object } }]
            """));

        Assert.Equal(3, contact.Menus["more"].Items.Count);
    }

    // ── Entities that are no model classes ────────────────────────────────────

    [Fact]
    public void TypesOutsideTheModel_HaveAUiToo()
    {
        var date = Ui("DateTime", BaseUiYaml, Entity("""
                  style: { control-source: DatePicker, dateMode: date }
                  features: { Year: { style: { title: Year } } }
                  lists: { complete: { columns: [Year, Month] } }
                  forms: { default: { items: [{ feature: Year }] } }
            """, "DateTime", "System"));

        Assert.Equal(("System.DateTime", "DatePicker"), (date.FullName, date.Style["control-source"]));
        Assert.Equal(["Year", "Month"], date.Lists["complete"].Columns);        // members are checked by the server, which knows the type
        Assert.Empty(date.Lookups);                                            // no defaults: its members are unknown here
    }

    [Fact]
    public void Entities_CanBeNamedInFullInsteadOfWithinTheirPackage()
    {
        var model = Merge(BaseUiYaml, """
            entities:
              T.Contact: { style: { accent: red } }
              System.DateTime: { style: { control-source: DatePicker } }
            """);

        var contact = model.Ui.AllEntities().Single(e => e.Name == "Contact");
        Assert.Equal(("red", "Fill in the name."), (contact.Style["accent"], Text(contact.Texts["Hint"])));   // overlays the package's declaration
        Assert.Equal("DatePicker", model.Ui.Packages["System"].Entities["DateTime"].Style["control-source"]);
        Assert.Contains("needs its full name", Error("entities: { Contact: {} }"));
    }

    [Fact]
    public void SameEntityNameInTwoPackages_IsTwoEntities_AndPlainReferencesMustBeUnique()
    {
        var layers = new[] { LayerLoader.Parse(ModelYaml), LayerLoader.Parse("name: P\nnamespace: U\ncidPrefix: 2\ndependsOn: [Base]\nclasses: [{ cid: 1, name: Contact }]") };
        MergedModel Ui(string ui) => ModelMerger.Merge(layers, "P", [LayerLoader.ParseUi(ui)]);

        var model = Ui("entities: { T.Contact: { style: { accent: red } }, U.Contact: { style: { accent: green } } }");
        Assert.Equal(("red", "green"), (model.Ui.Packages["T"].Entities["Contact"].Style["accent"], model.Ui.Packages["U"].Entities["Contact"].Style["accent"]));

        const string Command = "entities: { System.Object: { menus: { main: { items: [{ command: { name: c, workflowType: View, workflowEntity: ENTITY } }] } } } }";
        Assert.Contains("unknown workflowEntity 'Contact'; use the full name (T.Contact or U.Contact)",
            Assert.Throws<ModelDefinitionException>(() => Ui(Command.Replace("ENTITY", "Contact"))).Message);
        Assert.Equal("U.Contact", Ui(Command.Replace("ENTITY", "U.Contact")).Ui.Packages["System"].Entities["Object"].Menus["main"].Items[0].Command!.WorkflowEntity);
    }

    // ── Text references ───────────────────────────────────────────────────────

    [Fact]
    public void TextReferences_AreResolved()
    {
        var model = Merge(BaseUiYaml, Entity("""
                  features:
                    Age: { style: { title: { ref: Name } } }
                    Boss: { style: { title: { ref: Contact.Age } } }
                    Title: { style: { title: { ref: T.Employee.Staff }, description: { ref: T.Contact/Hint } } }
                  menus:
                    toolbar:
                      items: [{ command: { name: edit, title: { ref: Hint }, workflowType: Add, workflowEntity: T.Contact } }]
            """), Menus("""
                  main:
                    items: [{ group: { name: data, items: [{ command: { name: contacts, title: { ref: Contact/Hint }, workflowType: View, workflowEntity: T.Contact } }] } }]
            """));
        var ui = model.Ui.AllEntities().Single(e => e.Name == "Contact");
        var root = model.Ui.AllEntities().Single(e => e.Name == "Object");

        Assert.Equal(new Dictionary<string, object?> { [""] = "Name", ["de"] = "Name" }, ui.Features["Age"].Style["title"]);
        Assert.Equal(ui.Features["Age"].Style["title"], ui.Features["Boss"].Style["title"]);   // chain: Boss -> Age -> Name
        Assert.Equal("Staff", Text(ui.Features["Title"].Style["title"]));                      // feature without title: its name
        Assert.Equal("Fill in the name.", Text(ui.Features["Title"].Style["description"]));
        Assert.Equal("Fill in the name.", Text(root.Menus["main"].Items[0].Group!.Items[0].Command!.Title));
        Assert.Equal("Hint", Text(ui.Menus["toolbar"].Items[0].Command!.Title));               // "Hint" alone: a feature of the menu's entity (none: its name)
    }

    // ── Styles ────────────────────────────────────────────────────────────────

    [Fact]
    public void Styles_OverlayByKeyAndKeepAnyValue()
    {
        var ui = Ui("Contact", BaseUiYaml, Entity("""
                  style: { width: ~, height: 2.5, custom: { mode: compact, items: [a, b] } }
                  features: { Name: { style: { mask: "000", digits: 3, on: true, off: "true", title: Plain } } }
            """));

        Assert.Equal("blue", ui.Style["accent"]);
        Assert.False(ui.Style.ContainsKey("width"));                            // ~ removes a key
        Assert.Equal(2.5, ui.Style["height"]);
        var custom = Assert.IsType<Dictionary<string, object?>>(ui.Style["custom"]);
        Assert.Equal("compact", custom["mode"]);
        Assert.Equal(["a", "b"], Assert.IsType<List<object?>>(custom["items"]));
        var name = ui.Features["Name"].Style;                                   // plain scalars are typed, quoted ones stay text
        Assert.Equal(("000", 3L, true, "true"), (name["mask"], name["digits"], name["on"], name["off"]));
        Assert.Equal(("Plain", "Name"), (Text(name["title"]), Text(name["title"], "de")));   // a plain text is the fallback
    }

    [Fact]
    public void Columns_CanCarryTheirStyleInline()
    {
        var list = Ui("Contact", BaseUiYaml, Entity("      lists: { short: { columns: [Name, { name: Age, style: { width: 80, code: \"007\" } }] } }")).Lists["short"];

        Assert.Equal(["Name", "Age"], list.Columns);
        Assert.Equal((80L, "007"), (list.ColumnStyles["Age"]["width"], list.ColumnStyles["Age"]["code"]));   // quoting survives the inline rewrite
    }

    // ── Lookups ───────────────────────────────────────────────────────────────

    [Fact]
    public void FilterFeatures_AreFeaturesOfTheirOwnInOrder()
    {
        var lookup = Ui("Contact", BaseUiYaml, Entity("""
                  lookups:
                    search:
                      filterFeatures:
                        - name: Boss
                          gui: dropdown
                          style: { hidden: true, initial-value: 1 }
                          lookup: { filter: Bosses, textFilter: [Name] }
                        - Age
            """)).Lookups["search"];

        Assert.Equal(["Boss", "Age"], lookup.FilterFeatures!.Select(f => f.Name));       // a plain name is a feature too
        var boss = lookup.FilterFeatures![0];
        Assert.Equal(("dropdown", true, 1L), (boss.Gui, boss.Style["hidden"], boss.Style["initial-value"]));
        Assert.Equal(("Bosses", "Name"), (boss.Lookup!.Filter, boss.Lookup.TextFilter!.Single()));
    }

    [Fact]
    public void ValueFeatures_ChooseFromItems()
        => Assert.Equal(["Mr", "Ms"], Ui("Contact", BaseUiYaml, Entity("      features: { Name: { lookup: { items: [Mr, Ms] } } }")).Features["Name"].Lookup!.Items!);

    [Theory]
    [InlineData("lists: { short: { columns: [{ title: Age }] } }", "a placed feature is a name or")]
    [InlineData("lists: { short: { columns: [{ name: Age, width: 1 }] } }", "a placed feature is a name or")]
    [InlineData("lists: { short: { columnStyles: { Age: { b: 2 } } } }", "set a feature's style where it is placed")]
    public void InvalidInlineStyle_IsRejected(string entity, string error)
        => Assert.Contains(error, Error(BaseUiYaml, Entity($"      {entity}")));

    // ── Forms ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Forms_HaveConditionsChooseAndCustomFeatures()
    {
        var ui = Ui("Contact", BaseUiYaml, Entity("""
                  customFeatures:
                    Label: { expression: 'Name + "!"', style: { title: Label } }
                    Older: { data-type: bool, expression: Age > 30 }
                  features:
                    Age: { edit-condition: Name != null }
                  forms:
                    x:
                      items:
                        - { feature: Label, visibility-condition: Older }
                        - section: { name: s, edit-condition: Older, items: [{ feature: Age }] }
                        - choose:
                            when: [{ test: Older, items: [{ feature: Name }] }]
                            else: [{ feature: Label }]
            """));

        Assert.Equal(("Name + \"!\"", "bool"), (ui.CustomFeatures["Label"].Expression, ui.CustomFeatures["Older"].DataType));
        Assert.Equal("Name != null", ui.Features["Age"].EditCondition);
        var items = ui.Forms["x"].Items;
        Assert.Equal(("Older", "Older", "Older"), (items[0].VisibilityCondition, items[1].Section!.EditCondition, items[2].Choose!.When[0].Test));
        Assert.Equal("Label", Assert.Single(items[2].Choose!.Else!).Feature);
        Assert.DoesNotContain("Label", ui.Lists["complete"].Columns);           // custom features are not in the defaults
    }

    [Fact]
    public void Forms_MixFeaturesSectionsTilesAndTabsInOrder()
    {
        var form = Ui("Contact", BaseUiYaml).Forms["default"];

        Assert.Equal(["section", "feature"], form.Items.Select(i => i.Section != null ? "section" : "feature"));
        var general = form.Items[0].Section!;
        Assert.Equal(("general", "General"), (general.Name, Text(general.Style["title"])));
        Assert.Equal(["Name", "Age", null], general.Items.Select(i => i.Feature));
        Assert.Equal("inner", general.Items[2].Tile!.Name);
        Assert.Equal(["Name", "Age", "Boss", "Title"], Features(form.Items));
    }

    // ── Inheritance ───────────────────────────────────────────────────────────

    [Fact]
    public void DerivedEntity_InheritsDeclaredUiButNotTitlesOrGeneratedDefaults()
    {
        var ui = Ui("Employee", BaseUiYaml, Entity("      texts: { Saved: { \"\": Saved. } }"));

        Assert.Equal("Employee", Text(ui.Style["title"]));                      // titles are not inherited
        Assert.Equal(("Saved.", "blue"), (Text(ui.Texts["Saved"]), ui.Style["accent"]));
        Assert.Equal("Name", Text(ui.Features["Name"].Style["title"]));
        Assert.Equal(["Name", "Age"], ui.Lists["complete"].Columns);             // declared by the base entity: inherited as is
        Assert.Equal(["Name"], ui.Lookups["default"].TextFilter!);
    }

    [Fact]
    public void DerivedEntity_GetsItsOwnDefaultsWhereTheBaseHasGeneratedOnes()
        => Assert.Equal(["Name", "Age", "Title", "Boss", "Staff"],
            Features(Ui("Employee", Entity("      style: { accent: red }")).Forms["default"].Items));

    [Fact]
    public void DerivedEntity_OverlaysWhatItInherits()
    {
        var ui = Ui("Employee", BaseUiYaml, Entity("""
                  features: { Name: { style: { title: { de: Mitarbeiter } } } }
                  lists: { complete: { columns: [Name, Staff] } }
            """, "Employee"));

        Assert.Equal(("Name", "Mitarbeiter"), (Text(ui.Features["Name"].Style["title"]), Text(ui.Features["Name"].Style["title"], "de")));
        Assert.Equal(["Name", "Staff"], ui.Lists["complete"].Columns);
        Assert.Equal(["Name"], ui.Lists["short"].Columns);
    }

    // ── Errors ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("packages: { T: { entities: { Nope: {} } } }", "unknown entity 'T.Nope'")]
    [InlineData("packages: { X: { entities: { Contact: {} } } }", "in package 'X', but it lives in 'T'")]
    [InlineData("packages: { System: { entities: { Object: { forms: { x: { items: [{ tile: { ref: y } }] } } } } } }", "only a section shows another form")]
    public void InvalidPackage_IsRejected(string ui, string error)
        => Assert.Contains(error, Error(BaseUiYaml, ui));

    [Theory]
    [InlineData("main: { items: [{ command: { name: x, workflowType: Run, workflowEntity: T.Contact } }] }", "workflowType must be View or Add")]
    [InlineData("main: { items: [{ command: { name: x, workflowType: View, workflowEntity: Nope } }] }", "unknown workflowEntity 'Nope'")]
    [InlineData("main: { items: [{ command: { name: x, workflowType: View, workflowEntity: Contact } }] }", "unknown workflowEntity 'Contact'; use the full name (T.Contact)")]
    [InlineData("main: { items: [{ command: { name: x, workflowType: View, workflowEntity: T.Contact, style: { list: nope } } }] }", "'Contact' has no list 'nope'")]
    [InlineData("main: { items: [{ command: { name: x, workflowType: Add, workflowEntity: T.Contact, style: { form-name: nope } } }] }", "'Contact' has no form 'nope'")]
    [InlineData("main: { items: [{ reference: { name: r, menu: nope } }] }", "there is no menu 'nope' of 'System.Object' to show")]
    [InlineData("main: { items: [{ reference: { name: r, menu: x, entity: Nope } }] }", "unknown entity 'Nope'")]
    [InlineData("main: { items: [{ reference: { name: r, menu: a } }] }\na: { items: [{ reference: { name: r, menu: main } }] }", "menus show each other in a circle")]
    [InlineData("main: { items: [{ group: { name: g }, command: { name: c } }] }", "exactly one of group, command or reference")]
    [InlineData("main: { items: [{ reference: { menu: extras } }] }", "menu reference has no name")]
    [InlineData("main: { items: [{ command: { name: c, workflowType: View, workflowEntity: T.Contact } }, { group: { name: c } }] }", "'c' is declared twice in the same place")]
    [InlineData("main: { items: [{ command: { name: data, workflowType: View, workflowEntity: T.Contact } }] }", "'data' is a group and cannot become a command")]
    public void InvalidMenu_IsRejected(string menus, string error)
        => Assert.Contains(error, Error(BaseUiYaml, Menus(menus)));

    // ── Workflows ─────────────────────────────────────────────────────────────

    /// <summary>The base UI, then the workflow files in load order, merged over the model.</summary>
    private static MergedModel MergeWorkflows(params string[] workflows)
        => ModelMerger.Merge([LayerLoader.Parse(ModelYaml)], "Base",
            [LayerLoader.ParseUi(BaseUiYaml), .. workflows.Select(LayerLoader.ParseWorkflows)]);

    [Fact]
    public void Forms_PlaceCollections_ButNotByDefault()
    {
        var ui = Ui("Contact", BaseUiYaml, Entity("""
            features:
              Team: { style: { list: short, add-form: extra, delete-command: Age > 60 } }
            forms:
              team: { items: [{ feature: Team, style: { edit-command: false } }] }
            """));

        Assert.Equal(["Team"], Features(ui.Forms["team"].Items));
        Assert.Equal(("short", "Age > 60"), (ui.Features["Team"].Style["list"], ui.Features["Team"].Style["delete-command"]));
        Assert.DoesNotContain("Team", Features(Ui("Employee", BaseUiYaml).Forms["default"].Items));
    }

    [Fact]
    public void Workflows_ReplaceOnesOfTheSameName_AndAreInherited()
    {
        var first = Entity("""
            workflows:
              - { name: a, steps: [{ script: Name.Trim() }] }
              - { name: b, condition: Age > 1, steps: [{ save: {} }] }
            """);
        var second = Entity("workflows: [{ name: a, steps: [{ question: { text: { ref: Contact/Hint } } }, { save: {} }] }]");

        var ui = MergeWorkflows(first, second).Ui.AllEntities().ToDictionary(e => e.Name);

        Assert.Equal(["b", "a"], ui["Contact"].Workflows.Select(w => w.Name));
        var a = ui["Contact"].Workflows[1];
        Assert.Equal(("Custom", 2), (a.Type, a.Steps.Count));
        Assert.Equal("Fill in the name.", Text(a.Steps[0].Question!.Text));    // text references resolved
        Assert.Equal(["b", "a"], ui["Employee"].Workflows.Select(w => w.Name));
    }

    [Fact]
    public void Workflows_LiveInWorkflowFilesOnly()
    {
        var workflow = Entity("workflows: [{ name: a, steps: [{ save: {} }] }]");

        Assert.Contains("workflows belong in workflow files", Assert.Throws<ModelDefinitionException>(() => LayerLoader.ParseUi(workflow)).Message);
        Assert.Contains("a workflow file declares workflows only",
            Assert.Throws<ModelDefinitionException>(() => LayerLoader.ParseWorkflows(Entity("lists: { x: { columns: [Name] } }"))).Message);
    }

    [Theory]
    [InlineData("[{ name: x, type: Edit, steps: [] }]", "type must be Custom")]
    [InlineData("[{ steps: [] }]", "has no name")]
    [InlineData("[{ name: x, steps: [{ script: Name, save: {} }] }]", "step 1: a step is exactly one of")]
    [InlineData("[{ name: x, steps: [{ set: { value: \"1\" } }] }]", "sets either a feature or a variable")]
    [InlineData("[{ name: x, steps: [{ set: { variable: v, object: Boss, value: \"1\" } }] }]", "an object only goes with a feature")]
    [InlineData("[{ name: x, steps: [{ create: { entity: Contact, variable: c } }] }]", "unknown entity 'Contact'; use the full name (T.Contact)")]
    [InlineData("[{ name: x, steps: [{ question: { text: Sure?, variable: session } }] }]", "'session' is no name for a variable")]
    [InlineData("[{ name: x, steps: [{ question: { variable: ok } }] }]", "step 1 (question): needs a text")]
    [InlineData("[{ name: x, steps: [{ selectObject: { entity: T.Contact, variable: c, lookup: nope } }] }]", "'Contact' has no lookup 'nope'")]
    [InlineData("[{ name: x, steps: [{ message: { text: Hi, severity: loud } }] }]", "severity must be info, warning, error")]
    [InlineData("[{ name: x, steps: [{ if: { test: Age > 1, then: [{ service: { type: \"\", variable: s } }] } }] }]", "step 1 (if), then, step 1 (service): needs the full name of a module service")]
    public void InvalidWorkflow_IsRejected(string workflows, string error)
        => Assert.Contains(error, Assert.Throws<ModelDefinitionException>(() => MergeWorkflows(Entity("workflows: " + workflows))).Message);

    [Theory]
    [InlineData("{ name: x, workflowType: Custom }", "a Custom command needs a workflowName")]
    [InlineData("{ name: x, workflowType: Custom, workflowName: nope }", "'T.Contact' has no workflow 'nope'")]
    [InlineData("{ name: x, workflowType: Custom, workflowName: a, contextObject: that }", "contextObject must be 'this'")]
    public void InvalidCustomCommand_IsRejected(string command, string error)
    {
        var menu = LayerLoader.ParseUi(Entity($"menus: {{ toolbar: {{ items: [{{ command: {command} }}] }} }}"));
        var workflows = LayerLoader.ParseWorkflows(Entity("workflows: [{ name: a, steps: [{ save: {} }] }]"));
        Assert.Contains(error, Assert.Throws<ModelDefinitionException>(
            () => ModelMerger.Merge([LayerLoader.Parse(ModelYaml)], "Base", [LayerLoader.ParseUi(BaseUiYaml), menu, workflows])).Message);
    }

    [Theory]
    [InlineData("lists: { x: { columns: [Nope] } }", "'Nope' is no property or reference")]
    [InlineData("lists: { x: { columns: [Team] } }", "'Team' is a collection")]
    [InlineData("features: { Team: { style: { list: nope } } }", "feature 'Team': 'Contact' has no list 'nope'")]
    [InlineData("features: { Team: { style: { add-form: nope } } }", "'Contact' has no form 'nope' (add-form)")]
    [InlineData("features: { Team: { style: { delete-command: 1 } } }", "delete-command is true, false or an expression")]
    [InlineData("features: { Team: { lookup: { items: [a] } } }", "a collection has no lookup")]
    [InlineData("forms: { x: { items: [{ feature: Team, style: { edit-form: nope } }] } }", "feature 'Team': 'Contact' has no form 'nope' (edit-form)")]
    [InlineData("lists: { x: { orderBy: [Boss] } }", "cannot order by 'Boss'")]
    [InlineData("lists: { x: { groupBy: [Title] } }", "cannot order by 'Title'")]
    [InlineData("lists: { x: { style: { mobile-alternative: nope } } }", "list 'x': 'Contact' has no list 'nope' (mobile-alternative)")]
    [InlineData("forms: { x: { style: { mobile-alternative: nope } } }", "form 'x': 'Contact' has no form 'nope' (mobile-alternative)")]
    [InlineData("lists: { x: { style: { list-page-length: 0 } } }", "list-page-length must be a number between 1 and 1000")]
    [InlineData("style: { text: Age }", "text 'Age' must be a string property")]
    [InlineData("features: { Nope: { gui: text } }", "feature 'Nope': no such property")]
    [InlineData("features: { Age: { edit: sometimes } }", "unknown edit 'sometimes'")]
    [InlineData("features: { Age: { lookup: { textFilter: [Name] } } }", "only references have a lookup")]
    [InlineData("features: { Boss: { style: { list: nope } } }", "'Contact' has no list 'nope'")]
    [InlineData("features: { Boss: { lookup: { textFilter: [Age] } } }", "text filter feature 'Age' must be a (not localized) string")]
    [InlineData("features: { Name: { lookup: { items: [a], textFilter: [Name] } } }", "a value feature's lookup has items only")]
    [InlineData("features: { Boss: { lookup: { items: [a] } } }", "a reference chooses objects, not items")]
    [InlineData("lookups: { x: { filterFeatures: [Age, Age] } }", "filter feature 'Age': is there twice")]
    [InlineData("lookups: { x: { filterFeatures: [{ name: Age, lookup: { textFilter: [Name] } }] } }", "a value feature's lookup has items only")]
    [InlineData("lookups: { x: { filterFeatures: [{ name: Boss, lookup: { textFilter: [Age] } }] } }", "text filter feature 'Age' must be")]
    [InlineData("forms: { x: { items: [{ feature: Name, section: { items: [] } }] } }", "exactly one of feature, section, tile, tabs or choose")]
    [InlineData("forms: { x: { items: [{ tabs: { items: [{ feature: Name }] } }] } }", "a tabs cannot contain a feature")]
    [InlineData("forms: { x: { items: [{ tile: { items: [{ tabs: { items: [] } }] } }] } }", "a tile cannot contain a tabs")]
    [InlineData("forms: { x: { items: [{ section: { ref: nope } }] } }", "there is no form 'nope' to show")]
    [InlineData("forms: { x: { items: [{ section: { ref: extra, items: [{ feature: Name }] } }] } }", "has no items of its own")]
    [InlineData("forms: { x: { items: [{ section: { ref: y } }] }, y: { items: [{ section: { ref: x } }] } }", "forms show each other in a circle")]
    [InlineData("lookups: { x: { textFilter: [Age] } }", "text filter feature 'Age' must be a (not localized) string")]
    [InlineData("lookups: { x: { filterFeatures: [Title] } }", "cannot filter by 'Title', a localized string")]
    [InlineData("lookups: { x: { filterFeatures: [Team] } }", "'Team' is a collection")]
    [InlineData("lookups: { x: { style: { list: nope } } }", "has no list 'nope' to show the choices")]
    [InlineData("customFeatures: { Name: { expression: Name } }", "custom feature 'Name' has the name of a property")]
    [InlineData("customFeatures: { X: { expression: Name, data-type: money } }", "unknown data-type 'money'")]
    [InlineData("customFeatures: { X: { expression: \"\" } }", "custom feature 'X' has no expression")]
    [InlineData("customFeatures: { session: { expression: Name } }", "custom feature 'session' has a name that expressions reserve")]
    [InlineData("customFeatures: { X: { expression: Name, style: { auto-update: maybe } } }", "custom feature 'X': auto-update must be true or false")]
    [InlineData("forms: { x: { items: [{ feature: Name, style: { auto-update: 1 } }] } }", "feature 'Name': auto-update must be true or false")]
    [InlineData("forms: { x: { items: [{ choose: { when: [] } }] } }", "a choose needs at least one when")]
    [InlineData("forms: { x: { items: [{ choose: { when: [{ test: \"\", items: [] }] } }] } }", "a when needs a test")]
    [InlineData("forms: { x: { items: [{ tabs: { items: [{ choose: { when: [{ test: Age > 1 }] } }] } }] } }", "a tabs cannot contain a choose")]
    [InlineData("features: { Age: { style: { title: { ref: Nope/X } } } }", "unknown entity 'Nope'")]
    [InlineData("features: { Age: { style: { title: { ref: Contact/Nope } } } }", "'Contact' has no text 'Nope'")]
    [InlineData("features: { Age: { style: { title: { ref: Boss } } }, Boss: { style: { title: { ref: Age } } } }", "Text references form a circle")]
    public void InvalidEntityUi_IsRejected(string entity, string error)
        => Assert.Contains(error, Error(BaseUiYaml, Entity($"      {entity}")));

    // ── Rules ─────────────────────────────────────────────────────────────────

    /// <summary>The base UI, then the rule files in load order, merged over the model.</summary>
    private static Dictionary<string, UiEntityDefinition> MergeRules(params string[] rules)
        => ModelMerger.Merge([LayerLoader.Parse(ModelYaml)], "Base", [LayerLoader.ParseUi(BaseUiYaml), .. rules.Select(LayerLoader.ParseRules)])
            .Ui.AllEntities().ToDictionary(e => e.Name);

    private static string RuleError(params string[] rules)
        => Assert.Throws<ModelDefinitionException>(() => MergeRules(rules)).Message;

    [Fact]
    public void Rules_AreNamedByKind_ReplacedOrSwitchedOffByName_AndInherited()
    {
        var lower = Entity("""
            rules:
              - unique: [Name, Boss]
              - { name: Adult, expression: Age >= 18, severity: warning, text: { ref: Contact/Hint } }
              - group:
                  filter: Age > 60
                  rules: [{ required: Title }, { range: { feature: Age, max: "120" }, filter: Boss != null }]
            """);
        var higher = Entity("""
            rules:
              - { name: Adult, enabled: false }
              - { range: { feature: Age, max: "130" } }
            """);
        var derived = Entity("rules: [{ name: Adult, enabled: true }, { emptyOnDelete: Team }]", "Employee");

        var ui = MergeRules(lower, higher, derived);

        var contact = ui["Contact"].Rules;
        Assert.Equal(["unique:Name,Boss", "Adult", "required:Title", "range:Age"], contact.Select(r => r.Name));
        Assert.Equal((false, "Fill in the name."), (contact[1].Enabled, Text(contact[1].Text)));   // switched off, text resolved
        Assert.Equal(("Age > 60", null, "130"), (contact[2].Filter, contact[3].Filter, contact[3].Range!.Max));   // replaced as a whole
        Assert.All(contact, r => Assert.Equal("T.Contact", r.Scope));
        var employee = ui["Employee"].Rules;
        Assert.Equal(["unique:Name,Boss", "Adult", "required:Title", "range:Age", "emptyOnDelete:Team"], employee.Select(r => r.Name));
        Assert.Equal((true, "T.Contact", "T.Employee"), (employee[1].Enabled, employee[0].Scope, employee[4].Scope));
    }

    [Fact]
    public void Rules_LiveInRuleFilesOnly()
    {
        Assert.Contains("rules belong in rule files", Assert.Throws<ModelDefinitionException>(() => LayerLoader.ParseUi(Entity("rules: [{ required: Age }]"))).Message);
        Assert.Contains("a rule file declares rules only", Assert.Throws<ModelDefinitionException>(() => LayerLoader.ParseRules(Entity("lists: { x: { columns: [Name] } }"))).Message);
    }

    [Theory]
    [InlineData("[{ expression: Age > 1 }]", "a rule with an expression needs a name")]
    [InlineData("[{ name: Nope, enabled: false }]", "switches a rule on or off, but the entity has no rule of this name")]
    [InlineData("[{ name: x, required: Age, unique: [Name] }]", "has several kinds (unique, required)")]
    [InlineData("[{ unique: [Team] }]", "'Team' is no property or reference")]
    [InlineData("[{ unique: [] }]", "unique needs at least one feature")]
    [InlineData("[{ required: Nope }]", "'Nope' is no property or reference")]
    [InlineData("[{ range: { feature: Name } }]", "'Name' is no value property")]
    [InlineData("[{ length: { feature: Age, max: 3 } }]", "'Age' is no text property")]
    [InlineData("[{ regex: { feature: Name, pattern: '(' } }]", "is no regular expression")]
    [InlineData("[{ noCycle: Team }]", "'Team' is no reference")]
    [InlineData("[{ emptyOnDelete: Boss }]", "'Boss' is no collection")]
    [InlineData("[{ emptyOnDelete: Team, when: save }]", "emptyOnDelete is checked when deleting")]
    [InlineData("[{ required: Age, when: always }]", "when must be save, add or delete")]
    [InlineData("[{ required: Age, severity: info }]", "severity must be error or warning")]
    [InlineData("[{ name: x, fail: Age < 0, features: [Nope] }]", "'Nope' is no feature of the entity")]
    public void InvalidRules_AreRejected(string rules, string error)
        => Assert.Contains(error, RuleError(Entity($"rules: {rules}")));

    // ── Events ────────────────────────────────────────────────────────────────

    private static Dictionary<string, UiEntityDefinition> MergeEvents(params string[] events)
        => ModelMerger.Merge([LayerLoader.Parse(ModelYaml)], "Base", [LayerLoader.ParseUi(BaseUiYaml), .. events.Select(LayerLoader.ParseEvents)])
            .Ui.AllEntities().ToDictionary(e => e.Name);

    [Fact]
    public void Events_AreReplacedOrSwitchedOffByName_AndInherited()
    {
        var lower = Entity("""
            events:
              - { name: Trim, on: saving, properties: [Name], steps: [{ script: Name.Trim() }] }
              - cascadeDelete: Team
            """);
        var higher = Entity("events: [{ name: Trim, enabled: false }]");
        var derived = Entity("events: [{ name: Trim, on: created, steps: [{ set: { feature: Staff, value: '\"x\"' } }] }]", "Employee");

        var ui = MergeEvents(lower, higher, derived);

        Assert.Equal([("Trim", false), ("cascadeDelete:Team", null)], ui["Contact"].Events.Select(e => (e.Name!, e.Enabled)));
        Assert.Equal([("Trim", "created"), ("cascadeDelete:Team", null)], ui["Employee"].Events.Select(e => (e.Name!, e.On)));   // replaced
        Assert.Contains("events belong in event files", Assert.Throws<ModelDefinitionException>(() => LayerLoader.ParseUi(Entity("events: [{ name: x }]"))).Message);
    }

    [Theory]
    [InlineData("[{ on: saving, steps: [{ script: Name }] }]", "an event needs a name")]
    [InlineData("[{ name: Nope, enabled: false }]", "switches an event on or off, but the entity has no event of this name")]
    [InlineData("[{ name: x, on: changed, steps: [{ script: Name }] }]", "on must be created, saving or deleting")]
    [InlineData("[{ name: x, on: created, properties: [Name], steps: [{ script: Name }] }]", "properties are for events on saving")]
    [InlineData("[{ name: x, on: saving, properties: [Team], steps: [{ script: Name }] }]", "'Team' is no property or reference")]
    [InlineData("[{ cascadeDelete: Boss }]", "'Boss' is no collection")]
    [InlineData("[{ cascadeDelete: Team, on: saving }]", "cascadeDelete is an event on deleting")]
    [InlineData("[{ name: x, on: saving, steps: [{ save: {} }] }]", "an event asks nothing and saves nothing")]
    [InlineData("[{ name: x, on: saving, steps: [{ if: { test: Age > 1, then: [{ question: { text: x } }] } }] }]", "an event asks nothing")]
    public void InvalidEvents_AreRejected(string events, string error)
        => Assert.Contains(error, Assert.Throws<ModelDefinitionException>(() => MergeEvents(Entity($"events: {events}"))).Message);

    // ── View models ───────────────────────────────────────────────────────────

    /// <summary>The model with a layer on top that has a view model, or what <paramref name="viewModels"/> says.</summary>
    private static MergedModel MergeViewModel(UiDefinition[] ui, string viewModels = "[{ cid: 1, name: Plan, properties: [{ name: Title, type: string }, { name: Days, type: int }], references: [{ name: Owner, class: Contact }] }]")
        => ModelMerger.Merge([LayerLoader.Parse(ModelYaml), LayerLoader.Parse($"{{ name: Top, namespace: V, cidPrefix: 9, dependsOn: [Base], viewModels: {viewModels} }}")], "Top",
            [LayerLoader.ParseUi(BaseUiYaml), .. ui]);

    [Fact]
    public void AViewModel_HasFormsAndTexts_ButNoListsAndLookups()
    {
        var model = MergeViewModel([]);
        var plan = model.Ui.AllEntities().Single(e => e.Name == "Plan");

        Assert.Equal(["Title", "Days", "Owner"], Features(plan.Forms["default"].Items));
        Assert.Equal((0, 0, false), (plan.Lists.Count, plan.Lookups.Count, plan.Texts.ContainsKey(UiNames.Plural)));
        Assert.Equal("T.Contact", model.ViewModels.Single().ReferenceTargets["Owner"]);
        Assert.DoesNotContain(model.Associations, a => a.Source.Class == "V.Plan");
    }

    [Theory]
    [InlineData("[{ cid: 1, name: Plan }, { cid: 1, name: Other }]", "Cid 1 of 'Other' is already used by 'Plan'")]
    [InlineData("[{ cid: 1, name: Plan }, { cid: 2, name: Plan }]", "'V.Plan' is defined twice")]
    [InlineData("[{ name: Plan }]", "'Plan' needs a cid")]
    [InlineData("[{ cid: 1, name: Plan, properties: [{ name: A, type: int }], references: [{ name: A, class: Contact }] }]", "has two members 'A'")]
    [InlineData("[{ cid: 1, name: Plan, references: [{ name: Next, class: Plan }] }]", "View model 'Plan' references unknown class 'Plan'")]
    [InlineData("[{ cid: 1, name: Plan, constructors: [{ values: { Nope: '1' } }] }]", "constructor () sets 'Nope', which is no property or reference")]
    [InlineData("[{ cid: 1, name: Plan, constructors: [{ parameters: [{ name: event, class: Contact }] }] }]", "'event' is no name for a parameter")]
    [InlineData("[{ cid: 1, name: Plan, constructors: [{ parameters: [{ name: a }] }] }]", "parameter 'a' needs either a type or a class")]
    [InlineData("[{ cid: 1, name: Plan, constructors: [{ parameters: [{ name: a, class: Nope }] }] }]", "constructor (a) takes unknown class 'Nope'")]
    [InlineData("[{ cid: 1, name: Plan, constructors: [{ parameters: [{ name: a, type: int }] }, { parameters: [{ name: a, type: bool }] }] }]", "constructor (a) is there twice")]
    [InlineData("[{ cid: 1, name: Plan, constructors: [{ parameters: [{ name: a, class: Contact }] }, { parameters: [{ name: b, class: T.Contact }] }] }]", "another constructor takes the same types")]
    public void AnInvalidViewModel_IsRejected(string viewModels, string error)
        => Assert.Contains(error, Assert.Throws<ModelDefinitionException>(() => MergeViewModel([], viewModels)).Message);

    [Fact]
    public void AnEntity_NeverRefersToAViewModel()
    {
        var layer = LayerLoader.Parse("""
            name: Top
            namespace: V
            cidPrefix: 9
            dependsOn: [Base]
            viewModels: [{ cid: 1, name: Plan }]
            associations:
              - { id: 1, source: { class: Contact, property: Plan, multiplicity: "0..1" }, target: { class: Plan, property: Contacts, multiplicity: "*" } }
            """);
        Assert.Contains("references unknown class 'Plan'", Assert.Throws<ModelDefinitionException>(() => ModelMerger.Merge([LayerLoader.Parse(ModelYaml), layer], "Top")).Message);
    }

    [Theory]
    [InlineData("ui", "lists: { short: { columns: [Title] } }", "a view model has no lists")]
    [InlineData("ui", "lookups: { default: { textFilter: [Title] } }", "a view model has no lookups")]
    [InlineData("ui", "forms: { default: { items: [{ feature: Nope }] } }", "'Nope' is no property or reference")]
    [InlineData("workflows", "workflows: [{ name: x, steps: [{ save: {} }] }]", "a view model has no workflows")]
    [InlineData("rules", "rules: [{ unique: [Title] }]", "a view model is not saved")]
    [InlineData("rules", "rules: [{ required: Title, when: add }]", "leave out when")]
    [InlineData("events", "events: [{ name: x, on: saving, steps: [{ script: Title }] }]", "a view model has no events")]
    public void WhatOnlyEntitiesHave_IsRejectedForAViewModel(string kind, string ui, string error)
    {
        var yaml = Entity(ui, "Plan", "V");
        var file = kind switch { "ui" => LayerLoader.ParseUi(yaml), "workflows" => LayerLoader.ParseWorkflows(yaml), "rules" => LayerLoader.ParseRules(yaml), _ => LayerLoader.ParseEvents(yaml) };
        Assert.Contains(error, Assert.Throws<ModelDefinitionException>(() => MergeViewModel([file])).Message);
    }

    [Theory]
    [InlineData("V.Plan", "{ a: context }", null)]
    [InlineData("V.Plan", "{ b: context }", "'Plan' has no constructor with the parameters b")]
    [InlineData("V.Plan", "{ a: '' }", "the argument 'a' has no value")]
    [InlineData("T.Contact", "{ a: context }", "'Contact' is no view model")]
    public void ACreateStep_GivesTheArgumentsOfAConstructor(string entity, string arguments, string? error)
    {
        var steps = LayerLoader.ParseWorkflows(Entity($"workflows: [{{ name: x, steps: [{{ create: {{ entity: {entity}, arguments: {arguments}, variable: plan }} }}] }}]"));
        void Merge() => MergeViewModel([steps], "[{ cid: 1, name: Plan, constructors: [{ parameters: [{ name: a, class: Contact }] }] }]");
        if (error == null)
            Merge();
        else
            Assert.Contains(error, Assert.Throws<ModelDefinitionException>(Merge).Message);
    }

    [Fact]
    public void Steps_CreateAndEditAViewModel_ButChooseEntitiesOnly()
    {
        UiDefinition Steps(string steps) => LayerLoader.ParseWorkflows(Entity($"workflows: [{{ name: x, steps: [{steps}] }}]"));

        MergeViewModel([Steps("{ create: { entity: V.Plan, variable: plan } }, { editForm: { object: plan } }")]);
        Assert.Contains("'V.Plan' is a view model; there are no objects of it to choose", Assert.Throws<ModelDefinitionException>(
            () => MergeViewModel([Steps("{ selectObject: { entity: V.Plan, variable: plan } }")])).Message);
        Assert.Contains("only a workflow opens its form", Assert.Throws<ModelDefinitionException>(() => MergeViewModel([LayerLoader.ParseUi(
            Entity("menus: { toolbar: { items: [{ command: { name: x, workflowType: Add, workflowEntity: V.Plan } }] } }"))])).Message);
        Assert.Contains("an event asks nothing", Assert.Throws<ModelDefinitionException>(() => MergeEvents(Entity("events: [{ name: x, on: saving, steps: [{ editForm: {} }] }]"))).Message);
    }
}
