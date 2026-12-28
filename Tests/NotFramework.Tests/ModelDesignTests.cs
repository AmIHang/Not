using Not.Designer;
using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Saving what the designer changed: the model files change in place, are checked first, and the sheets get a file.</summary>
public sealed class ModelDesignTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-model-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string Project => Path.Combine(_dir.FullName, "shop.notproject");
    private string ModelFile => Path.Combine(_dir.FullName, "Shop.Model", "shop.yaml");

    private ModelView Create()
    {
        File.WriteAllText(Project, "# The Shop project.\nname: Shop\nlayers:\n  - model: [Shop.Model/shop.yaml]\n");
        Directory.CreateDirectory(Path.GetDirectoryName(ModelFile)!);
        File.WriteAllText(ModelFile, """
            # The Shop layer.
            name: Shop
            namespace: Acme.Shop
            cidPrefix: 7
            classes:
              # A customer's order.
              - cid: 1
                name: Order
                properties:
                  - { id: 1, name: Number, type: string, maxLength: 20 }   # printed on it
                  - { id: 2, name: Placed, type: dateTime }
              - cid: 2
                name: Line
                properties: []
            associations:
              - id: 1
                source: { class: Order, property: Lines, multiplicity: "*" }
                target: { class: Line, property: Order, multiplicity: "1" }
            """.ReplaceLineEndings("\r\n"));
        return ModelDesign.Load(Project);
    }

    /// <summary>A save of the Shop layer: what the view has, changed by <paramref name="change"/>.</summary>
    private ModelChange Change(ModelView model, Action<List<ClassDefinition>, List<InterfaceDefinition>, List<AssociationDefinition>>? change = null, SheetsDefinition? sheets = null)
    {
        var own = model.Own["Shop"];
        List<ClassDefinition> classes = [.. own.Classes];
        List<InterfaceDefinition> interfaces = [.. own.Interfaces];
        List<AssociationDefinition> associations = [.. own.Associations];
        change?.Invoke(classes, interfaces, associations);
        return new ModelChange(Project, model.Version, [new LayerChange("Shop", classes, interfaces, associations, own.Extensions, own.ViewModels, sheets ?? new SheetsDefinition())]);
    }

    private sealed class Store : IProjectStore
    {
        public Dictionary<string, string> Written { get; } = [];
        public void Write(IReadOnlyDictionary<string, string> files)
        {
            foreach (var (path, text) in files)
            {
                Written[path] = text;
                File.WriteAllText(path, text);
            }
        }
    }

    [Fact]
    public void ASave_ChangesOnlyWhatChanged_AndKeepsTheComments()
    {
        var model = Create();
        var sheets = new SheetsDefinition { Packages = { ["Acme.Shop"] = new SheetsPackage { Sheets = [new SheetDefinition { Name = "Orders", Classes = { ["Purchase"] = new SheetPlace { X = 40, Y = 60 } } }] } } };
        var store = new Store();

        var (saved, written) = ModelDesign.Save(Change(model, (classes, interfaces, associations) =>
        {
            var order = classes.Single(c => c.Name == "Order");
            order.Name = "Purchase";
            order.Properties = [order.Properties[1] with { Required = true }, order.Properties[0], new PropertyDefinition { Id = 3, Name = "Total", Type = PropertyType.Decimal, Precision = 10, Scale = 2 }];
            classes.Add(new ClassDefinition { Cid = 3, Name = "Customer", Base = "Line", Interfaces = ["IKnown"] });
            interfaces.Add(new InterfaceDefinition { Cid = 4, Name = "IKnown", Properties = [new PropertyDefinition { Id = 1, Name = "Code", Type = PropertyType.String, MaxLength = 10 }] });
            associations[0].Source.Class = "Purchase";
            associations.Add(new AssociationDefinition
            {
                Id = 2,
                Source = new AssociationEndDefinition { Class = "Purchase", Property = "Customer", Multiplicity = "0..1" },
                Target = new AssociationEndDefinition { Class = "Customer", Property = "Purchases", Multiplicity = "*" },
            });
        }, sheets), store);

        Assert.Equal(["Shop.Model/shop.sheets.yaml", "Shop.Model/shop.yaml", "shop.notproject"], written.Order(StringComparer.Ordinal));
        Assert.Equal("""
            # The Shop layer.
            name: Shop
            namespace: Acme.Shop
            cidPrefix: 7
            interfaces:
              - cid: 4
                name: IKnown
                properties:
                  - { id: 1, name: Code, type: string, maxLength: 10 }
            classes:
              # A customer's order.
              - cid: 1
                name: Purchase
                properties:
                  - { id: 2, name: Placed, type: dateTime, required: true }
                  - { id: 1, name: Number, type: string, maxLength: 20 }   # printed on it
                  - { id: 3, name: Total, type: decimal, precision: 10, scale: 2 }
              - cid: 2
                name: Line
                properties: []
              - cid: 3
                name: Customer
                base: Line
                interfaces: [IKnown]
                properties: []
            associations:
              - id: 1
                source: { class: Purchase, property: Lines, multiplicity: "*" }
                target: { class: Line, property: Order, multiplicity: "1" }
              - id: 2
                source: { class: Purchase, property: Customer, multiplicity: "0..1" }
                target: { class: Customer, property: Purchases, multiplicity: "*" }

            """.ReplaceLineEndings("\r\n"), File.ReadAllText(ModelFile));
        Assert.Equal("# The Shop project.\nname: Shop\nlayers:\n  - model: [Shop.Model/shop.yaml]\n    sheets: [Shop.Model/shop.sheets.yaml]\n", File.ReadAllText(Project));
        Assert.Contains("Purchase: { x: 40, y: 60 }", store.Written[Path.ChangeExtension(ModelFile, ".sheets.yaml")]);
        Assert.Equal(["Customer", "Line", "Purchase"], saved.Classes.Where(c => c.Layer == "Shop").Select(c => c.Name).Order());
        Assert.Equal(["Acme.Shop.IKnown"], saved.Interfaces.Select(i => i.FullName));
        Assert.Equal(40, saved.Sheets["Shop"].Packages["Acme.Shop"].Sheets[0].Classes["Purchase"].X);
    }

    [Fact]
    public void AViewModel_IsAdded_ChangedInPlace_AndRemoved()
    {
        ModelChange With(ModelView model, params ViewModelDefinition[] viewModels)
        {
            var change = Change(model, (classes, _, _) => { if (model.ViewModels.Count > 0) classes[1].Name = "Row"; });
            return change with { Layers = [change.Layers[0] with { ViewModels = viewModels }] };
        }
        ModelDesign.Save(With(Create(), new ViewModelDefinition
        {
            Cid = 3, Name = "Plan", Properties = [new ValuePropertyDefinition { Name = "Count", Type = PropertyType.Int }, new ValuePropertyDefinition { Name = "Title", Type = PropertyType.String }],
            References = [new ViewModelReferenceDefinition { Name = "First", Class = "Line" }],
        }), new Store());

        Assert.Contains("viewModels:\n  - cid: 3\n    name: Plan\n    properties:\n      - { name: Count, type: int }\n      - { name: Title, type: string }\n    references:\n      - { name: First, class: Line }\nassociations:",
            File.ReadAllText(ModelFile).ReplaceLineEndings("\n"));
        var model = ModelDesign.Load(Project);
        var view = Assert.Single(model.ViewModels);
        Assert.Equal(("Acme.Shop.Plan", "Acme.Shop.Line"), (view.FullName, view.ReferenceTargets["First"]));

        // Renamed with a class it refers to; its properties are told apart by their names.
        File.WriteAllText(ModelFile, File.ReadAllText(ModelFile).Replace("- { name: Title, type: string }", "- { name: Title, type: string }   # shown on top"));
        model = ModelDesign.Load(Project);
        var plan = model.Own["Shop"].ViewModels[0];
        var changed = With(model, new ViewModelDefinition
        {
            Cid = 3, Name = "Planning", Properties = [plan.Properties[1] with { MaxLength = 20 }, new ValuePropertyDefinition { Name = "Days", Type = PropertyType.Int, Required = true }],
            References = [new ViewModelReferenceDefinition { Name = "First", Class = "Row", Required = true }],
        });
        changed.Layers[0].Associations[0].Target.Class = "Row";
        ModelDesign.Save(changed, new Store());
        Assert.Contains("    name: Planning\n    properties:\n      - { name: Title, type: string, maxLength: 20 }   # shown on top\n      - { name: Days, type: int, required: true }\n    references:\n      - { name: First, class: Row, required: true }\n",
            File.ReadAllText(ModelFile).ReplaceLineEndings("\n"));

        model = ModelDesign.Load(Project);
        Assert.Contains("have the id 1", Assert.Throws<ArgumentException>(() => ModelDesign.Save(With(model, new ViewModelDefinition { Cid = 1, Name = "Plan" }), new Store())).Message);
        Assert.Contains("have the name Count", Assert.Throws<ArgumentException>(() => ModelDesign.Save(With(model, new ViewModelDefinition { Cid = 3, Name = "Plan", Properties = [plan.Properties[0], plan.Properties[0]] }), new Store())).Message);
        ModelDesign.Save(With(model), new Store());
        Assert.Empty(ModelDesign.Load(Project).ViewModels);
    }

    [Fact]
    public void TheConstructorsOfAViewModel_AreChanged_WithoutTouchingTheOthers()
    {
        var create = Create();
        static ConstructorDefinition Constructor(string name, string? @class, params (string Name, string Value)[] values) => new()
        {
            Parameters = [new ParameterDefinition { Name = name, Class = @class, Type = @class == null ? PropertyType.Int : null }], Values = values.ToDictionary(v => v.Name, v => v.Value),
        };
        ModelChange With(ModelView model, params ConstructorDefinition[] constructors)
        {
            var change = Change(model, (_, _, _) => { });
            return change with { Layers = [change.Layers[0] with { ViewModels = [new ViewModelDefinition
            {
                Cid = 3, Name = "Plan", Properties = [new ValuePropertyDefinition { Name = "Count", Type = PropertyType.Int }],
                References = [new ViewModelReferenceDefinition { Name = "First", Class = "Line" }], Constructors = [.. constructors],
            }] }] };
        }
        string Written() => File.ReadAllText(ModelFile).ReplaceLineEndings("\n");

        ModelDesign.Save(With(create, Constructor("line", "Line", ("First", "line"), ("Count", "1"))), new Store());
        Assert.Contains("    constructors:\n      - { parameters: [{ name: line, class: Line }], values: { First: line, Count: \"1\" } }\nassociations:", Written());

        File.WriteAllText(ModelFile, Written().Replace("Count: \"1\" } }", "Count: \"1\" } }   # the usual one"));
        var line = Constructor("line", "Line", ("First", "line"), ("Count", "1"));
        ModelDesign.Save(With(ModelDesign.Load(Project), line, Constructor("days", null, ("Count", "days ?? 0"))), new Store());
        Assert.Contains("# the usual one\n      - parameters: [{ name: days, type: int }]\n        values: { Count: days ?? 0 }\nassociations:", Written());

        ModelDesign.Save(With(ModelDesign.Load(Project), line), new Store());
        Assert.Contains("# the usual one\nassociations:", Written());
        ModelDesign.Save(With(ModelDesign.Load(Project)), new Store());
        Assert.DoesNotContain("constructors", Written());
    }

    [Fact]
    public void ARenamedViewModel_GetsItsNewName_InTheOtherFiles()
    {
        CreateWithUi();
        Write("Shop.Model/shop.yaml", Read("Shop.Model/shop.yaml") + "\nviewModels:\n  - { cid: 9, name: Plan, properties: [{ name: Days, type: int }] }\n");
        Write("shop.workflows.yaml", Read("shop.workflows.yaml").Replace("- selectObject:", "- create: { entity: Acme.Shop.Plan, variable: plan }\n              - editForm: { object: plan }\n              - selectObject:"));
        Write("shop.rules.yaml", Read("shop.rules.yaml") + "\n  Acme.Shop:\n    entities:\n      Plan:\n        rules: [{ required: Days }]\n");
        var model = ModelDesign.Load(Project);
        var own = model.Own["Shop"];
        own.ViewModels[0].Name = "Planning";

        ModelDesign.Save(new ModelChange(Project, model.Version, [new LayerChange("Shop", own.Classes, own.Interfaces, own.Associations, own.Extensions, own.ViewModels, new SheetsDefinition())]), new Store());

        Assert.Contains("name: Planning", Read("Shop.Model/shop.yaml"));
        Assert.Contains("create: { entity: Acme.Shop.Planning, variable: plan }", Read("shop.workflows.yaml"));
        Assert.Contains("      Planning:\n        rules:", Read("shop.rules.yaml"));
    }

    [Fact]
    public void AnInterface_ChangesItsReferencesAndProperties_InPlace()
    {
        var model = Create();
        ModelDesign.Save(Change(model, (classes, interfaces, _) =>
        {
            interfaces.Add(new InterfaceDefinition { Cid = 4, Name = "IOwned", References = [new InterfaceReferenceDefinition { Id = 1, Name = "Owner", Class = "Line" }] });
            classes[0].Interfaces = ["IOwned"];
        }), new Store());
        model = ModelDesign.Load(Project);

        ModelDesign.Save(Change(model, (classes, interfaces, _) =>
        {
            // The designer renames what names it, too.
            interfaces[0].Name = "IHeld";
            classes[0].Interfaces = ["IHeld"];
            interfaces[0].References[0].Required = true;
            interfaces[0].Properties.Add(new PropertyDefinition { Id = 1, Name = "Since", Type = PropertyType.DateTime });
        }), new Store());

        var text = File.ReadAllText(ModelFile).ReplaceLineEndings("\n");
        Assert.Contains("  - cid: 4\n    name: IHeld\n    properties:\n      - { id: 1, name: Since, type: dateTime }\n    references:\n      - { id: 1, name: Owner, class: Line, required: true }\n", text);
        Assert.Contains("    interfaces: [IHeld]\n", text);
    }

    // ── Extensions of classes of lower layers ─────────────────────────────────

    /// <summary>The Shop project on a layer Base with a Contact; <paramref name="extensions"/>: what Shop's model files say after its classes.</summary>
    private ModelView CreateOnBase(string extensions = "", string? secondFile = null)
    {
        Create();
        File.WriteAllText(Project, $"name: Shop\nlayers:\n  - model: [base.yaml]\n  - model: [Shop.Model/shop.yaml{(secondFile == null ? "" : ", more.yaml")}]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "base.yaml"), """
            name: Base
            namespace: Acme.Base
            cidPrefix: 6
            classes:
              - cid: 1
                name: Contact
                properties:
                  - { id: 1, name: Name, type: string, maxLength: 80 }
            """);
        File.WriteAllText(ModelFile, "name: Shop\nnamespace: Acme.Shop\ncidPrefix: 7\ndependsOn: [Base]\nclasses:\n  - cid: 1\n    name: Order\n    properties: []\n" + extensions.ReplaceLineEndings("\n"));
        if (secondFile != null)
            File.WriteAllText(Path.Combine(_dir.FullName, "more.yaml"), "name: Shop\n" + secondFile);
        return ModelDesign.Load(Project);
    }

    private static PropertyDefinition Text(int id, string name) => new() { Id = id, Name = name, Type = PropertyType.String };

    private ModelView Extend(ModelView model, params ExtensionDefinition[] extensions)
        => ModelDesign.Save(With(Change(model), extensions), new Store()).Model;

    private static ModelChange With(ModelChange change, params ExtensionDefinition[] extensions)
        => change with { Layers = [change.Layers[0] with { Extensions = extensions }] };

    private string Saved => File.ReadAllText(ModelFile);

    [Fact]
    public void AnExtension_OfALowerClass_IsAdded_AndGoesWithItsLastProperty()
    {
        var model = CreateOnBase();
        var baseText = File.ReadAllText(Path.Combine(_dir.FullName, "base.yaml"));

        model = Extend(model, new ExtensionDefinition { Class = "Acme.Base.Contact", Properties = [Text(1, "Phone")] });

        Assert.EndsWith("    properties: []\nextensions:\n  - class: Acme.Base.Contact\n    properties:\n      - { id: 1, name: Phone, type: string }\n", Saved);
        Assert.Equal(baseText, File.ReadAllText(Path.Combine(_dir.FullName, "base.yaml")));
        Assert.Equal([("Base", "Name"), ("Shop", "Phone")], model.Classes.Single(c => c.Name == "Contact").Properties.Select(p => (p.Layer, p.Definition.Name)));
        Assert.Equal("Phone", Assert.Single(Assert.Single(model.Own["Shop"].Extensions).Properties).Name);

        model = Extend(model, new ExtensionDefinition { Class = "Acme.Base.Contact" });

        Assert.EndsWith("extensions: []\n", Saved);
        Assert.Empty(model.Own["Shop"].Extensions);
    }

    [Fact]
    public void AnExtension_ChangesInPlace_AndKeepsItsCommentsAndInterfaces()
    {
        var model = CreateOnBase("""
            interfaces:
              - { cid: 2, name: IRated, properties: [{ id: 1, name: Rating, type: int }] }
            extensions:
              # Customers call.
              - class: Contact
                interfaces: [IRated]
                properties:
                  - { id: 1, name: Phone, type: string }   # with the area code
                  - { id: 2, name: Fax, type: string }

            """);

        Extend(model, new ExtensionDefinition { Class = "Contact", Interfaces = ["IRated"], Properties = [Text(1, "Mobile") with { Required = true }, Text(3, "Email")] });

        Assert.EndsWith("""
            extensions:
              # Customers call.
              - class: Contact
                interfaces: [IRated]
                properties:
                  - { id: 1, name: Mobile, type: string, required: true }   # with the area code
                  - { id: 3, name: Email, type: string }

            """.ReplaceLineEndings("\n"), Saved);
    }

    [Fact]
    public void Extensions_OfAClassInSeveralFiles_StayWhereTheyAre()
    {
        var model = CreateOnBase("extensions:\n  - class: Contact\n    properties:\n      - { id: 1, name: Phone, type: string }\n",
            "extensions:\n  - class: Contact\n    properties:\n      - { id: 2, name: Fax, type: string }\n");
        var extension = Assert.Single(model.Own["Shop"].Extensions);
        Assert.Equal([1, 2], extension.Properties.Select(p => p.Id));

        // Unchanged, nothing is written; then one is changed where it is and a new one goes to the first.
        Assert.Empty(ModelDesign.Save(Change(model), new Store()).Written);
        Extend(model, new ExtensionDefinition { Class = "Contact", Properties = [Text(1, "Phone"), Text(2, "Telefax"), Text(3, "Email")] });

        Assert.EndsWith("      - { id: 1, name: Phone, type: string }\n      - { id: 3, name: Email, type: string }\n", Saved);
        Assert.Equal("name: Shop\nextensions:\n  - class: Contact\n    properties:\n      - { id: 2, name: Telefax, type: string }\n", File.ReadAllText(Path.Combine(_dir.FullName, "more.yaml")));
    }

    [Theory]
    [InlineData("Purchase")]
    [InlineData("Acme.Shop.Purchase")]
    public void AnExtension_FollowsItsRenamedClass(string named)
    {
        var model = CreateOnBase("extensions:\n  - class: Order\n    properties:\n      - { id: 1, name: Note, type: string }   # free text\n");

        ModelDesign.Save(With(Change(model, (classes, _, _) => classes[0].Name = "Purchase"),
            new ExtensionDefinition { Class = named, Properties = [Text(1, "Note")] }), new Store());

        Assert.EndsWith("extensions:\n  - class: Purchase\n    properties:\n      - { id: 1, name: Note, type: string }   # free text\n", Saved);
    }

    // ── Several layers at once ────────────────────────────────────────────────

    /// <summary>Shop extends Base's Contact and refers to it; both layers' UI, and Shop's workflows and rules, name it.</summary>
    private ModelView CreateWithUi()
    {
        CreateOnBase("""
            extensions:
              # Customers call.
              - class: Contact
                properties:
                  - { id: 1, name: Phone, type: string }
            associations:
              - id: 1
                source: { class: Order, property: Customer, multiplicity: "0..1" }
                target: { class: Contact, property: Orders, multiplicity: "*" }

            """);
        File.WriteAllText(Project, """
            name: Shop
            layers:
              - model: [base.yaml]
                ui: [base.ui.yaml]
              - model: [Shop.Model/shop.yaml]
                ui: [shop.ui.yaml]
                workflows: [shop.workflows.yaml]
                rules: [shop.rules.yaml]
            """);
        Write("base.ui.yaml", """
            packages:
              Acme.Base:
                entities:
                  # People and companies.
                  Contact:
                    # What it is called.
                    texts: { Hello: Hello Contact }
                    forms:
                      default:
                        items: [{ section: { name: main, ref: Contact.short } }]
                      Contact.short:
                        items: [{ feature: Name }]
            """);
        Write("shop.ui.yaml", """
            packages:
              System:
                entities:
                  Object:
                    menus:
                      main:
                        items:
                          - command: { name: contacts, title: { ref: Contact/Hello }, workflowType: View, workflowEntity: Acme.Base.Contact }   # all of them
                          - reference: { name: more, entity: Contact, menu: extras }
              Acme.Shop:
                entities:
                  Order:
                    features:
                      Customer: { style: { title: { ref: Acme.Base.Contact.Name } } }
            entities:
              Acme.Base.Contact:
                menus: { extras: { items: [] } }
            """);
        Write("shop.workflows.yaml", """
            packages:
              Acme.Shop:
                entities:
                  Order:
                    workflows:
                      - name: choose
                        steps:
                          - selectObject: { entity: Acme.Base.Contact, variable: chosen }
                          - if:
                              test: chosen == null
                              then:
                                - create: { entity: Acme.Base.Contact, variable: made }
            """);
        Write("shop.rules.yaml", """
            packages:
              Acme.Base:
                entities:
                  Contact:
                    rules: [{ required: Phone }]
            """);
        return ModelDesign.Load(Project);
    }

    private void Write(string file, string text) => File.WriteAllText(Path.Combine(_dir.FullName, file), text.ReplaceLineEndings("\n"));

    private string Read(string file) => File.ReadAllText(Path.Combine(_dir.FullName, file));

    /// <summary>What the designer sends when Base's Contact is renamed: both layers, with the new name where they use it.</summary>
    private ModelChange Renaming(ModelView model, string name, string? ns = null)
    {
        LayerChange Layer(string layer)
        {
            var own = model.Own[layer];
            return new LayerChange(layer, own.Classes, own.Interfaces, own.Associations, own.Extensions, own.ViewModels, new SheetsDefinition());
        }
        LayerChange lower = Layer("Base"), higher = Layer("Shop");
        (lower.Classes[0].Name, lower.Classes[0].Namespace) = (name, ns);
        var full = $"{ns ?? "Acme.Base"}.{name}";
        higher.Extensions[0].Class = higher.Associations[0].Target.Class = full;
        return new ModelChange(Project, model.Version, [lower, higher]);
    }

    [Fact]
    public void ARenamedClass_IsRenamedInEveryLayer_AndWhereTheUiNamesIt()
    {
        var before = CreateWithUi();
        string[] files = ["base.ui.yaml", "shop.ui.yaml", "shop.workflows.yaml", "shop.rules.yaml"];
        var texts = files.ToDictionary(f => f, Read);

        var (model, written) = ModelDesign.Save(Renaming(before, "Person"), new Store());

        Assert.Equal(["Shop.Model/shop.yaml", "base.ui.yaml", "base.yaml", "shop.rules.yaml", "shop.ui.yaml", "shop.workflows.yaml"], written.Order(StringComparer.Ordinal));
        Assert.Equal(["Name", "Phone"], model.Classes.Single(c => c.FullName == "Acme.Base.Person").Properties.Select(p => p.Definition.Name));
        Assert.Contains("  # Customers call.\n  - class: Person\n", Saved);
        // Names of the class only: not the text, nor the form that is called alike.
        Assert.Equal(texts["base.ui.yaml"].Replace("      Contact:\n        # What", "      Person:\n        # What"), Read("base.ui.yaml"));
        Assert.Equal(texts["shop.ui.yaml"].Replace("Acme.Base.Contact", "Acme.Base.Person").Replace("ref: Contact/", "ref: Person/").Replace("entity: Contact", "entity: Person"), Read("shop.ui.yaml"));
        Assert.Equal(texts["shop.workflows.yaml"].Replace("Contact", "Person"), Read("shop.workflows.yaml"));
        Assert.Equal(texts["shop.rules.yaml"].Replace("Contact", "Person"), Read("shop.rules.yaml"));
        Assert.True(ProjectCheck.Check(Project).Ok, ProjectCheck.Check(Project).Message);
    }

    [Fact]
    public void AClassInAnotherNamespace_MovesToThatPackageOfTheUi()
    {
        ModelDesign.Save(Renaming(CreateWithUi(), "Person", "Acme.People"), new Store());

        Assert.Equal("""
            packages:
              Acme.People:
                entities:
                  Person:
                    # What it is called.
                    texts: { Hello: Hello Contact }
                    forms:
                      default:
                        items: [{ section: { name: main, ref: Contact.short } }]
                      Contact.short:
                        items: [{ feature: Name }]

            """.ReplaceLineEndings("\n"), Read("base.ui.yaml").Replace("      # People and companies.\n", ""));
        Assert.Contains("  Acme.People.Person:\n    menus:", Read("shop.ui.yaml"));
        Assert.Contains("- class: Person\n", Saved);
        Assert.True(ProjectCheck.Check(Project).Ok, ProjectCheck.Check(Project).Message);
    }

    [Fact]
    public void ASaveOfSeveralLayers_WritesAllOrNothing()
    {
        var model = CreateWithUi();
        var texts = Directory.GetFiles(_dir.FullName, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
        var change = Renaming(model, "Person");

        // Shop still extends Contact, which is no more.
        change.Layers[1].Extensions[0].Class = "Contact";
        var e = Assert.Throws<ModelDefinitionException>(() => ModelDesign.Save(change, new Store()));
        Assert.Contains("Layer 'Shop' extends unknown class 'Contact'", e.Message);
        Assert.Throws<ArgumentException>(() => ModelDesign.Save(change with { Layers = [change.Layers[0], change.Layers[0]] }, new Store()));
        Assert.Throws<ArgumentException>(() => ModelDesign.Save(change with { Layers = [change.Layers[0] with { Layer = "Nope" }] }, new Store()));

        Assert.All(texts, t => Assert.Equal(t.Value, File.ReadAllText(t.Key)));
    }

    [Fact]
    public void AnExtension_ThatDoesNotFitTheClass_IsRefused()
    {
        var model = CreateOnBase();
        var before = Saved;

        // Name is a text already.
        Assert.Throws<ModelDefinitionException>(() => Extend(model, new ExtensionDefinition { Class = "Contact", Properties = [Text(1, "Name") with { Type = PropertyType.Int }] }));
        Assert.Throws<ModelDefinitionException>(() => Extend(model, new ExtensionDefinition { Class = "Nobody", Properties = [Text(1, "X")] }));
        Assert.Throws<ArgumentException>(() => Extend(model, new ExtensionDefinition { Class = "Contact", Properties = [Text(1, "A"), Text(1, "B")] }));
        Assert.Equal(before, Saved);
    }

    [Fact]
    public void ASave_ThatBreaksTheModel_WritesNothing()
    {
        var model = Create();
        var before = File.ReadAllText(ModelFile);

        Assert.Throws<ModelDefinitionException>(() => ModelDesign.Save(Change(model, (classes, _, _) => classes.Single(c => c.Name == "Line").Base = "Nothing"), new Store()));
        Assert.Equal(before, File.ReadAllText(ModelFile));
    }

    [Fact]
    public void ASave_OfFilesChangedMeanwhile_IsRefused()
    {
        var model = Create();
        File.AppendAllText(ModelFile, "\r\n# changed elsewhere\r\n");

        var e = Assert.Throws<InvalidOperationException>(() => ModelDesign.Save(Change(model), new Store()));
        Assert.Contains("changed since", e.Message);
    }

    [Fact]
    public void Removing_AClassWithItsAssociation_LeavesTheRest()
    {
        var model = Create();

        ModelDesign.Save(Change(model, (classes, _, associations) =>
        {
            classes.RemoveAll(c => c.Name == "Line");
            associations.Clear();
        }), new Store());

        var text = File.ReadAllText(ModelFile).ReplaceLineEndings("\n");
        Assert.DoesNotContain("Line", text);
        Assert.Contains("associations: []", text);
        Assert.Contains("# printed on it", text);
    }

    [Fact]
    public void Sheets_KeepWhereAssociationsEnd()
    {
        var model = Create();
        var sheet = new SheetDefinition
        {
            Name = "Orders",
            Classes = { ["Order"] = new SheetPlace { X = 0, Y = 0 }, ["Line"] = new SheetPlace { X = 300, Y = 0 } },
            Associations =
            {
                ["1"] = new SheetAssociation { Source = new SheetEnd { Side = SheetSide.Bottom, At = 40 }, Target = new SheetEnd { Side = SheetSide.Left, At = 30 } },
                ["Base.3"] = new SheetAssociation { Target = new SheetEnd { Side = SheetSide.Top, At = 120 } },
            },
        };
        var store = new Store();

        var (saved, _) = ModelDesign.Save(Change(model, sheets: new SheetsDefinition { Packages = { ["Acme.Shop"] = new SheetsPackage { Sheets = [sheet] } } }), store);

        var text = store.Written[Path.ChangeExtension(ModelFile, ".sheets.yaml")];
        Assert.Contains(" 1: { source: { side: bottom, at: 40 }, target: { side: left, at: 30 } }\n", text);
        Assert.Contains(" Base.3: { target: { side: top, at: 120 } }\n", text);
        var read = saved.Sheets["Shop"].Packages["Acme.Shop"].Sheets[0].Associations;
        Assert.Equal((SheetSide.Bottom, 40), (read["1"].Source!.Side, read["1"].Source!.At));
        Assert.Equal((SheetSide.Left, 30), (read["1"].Target!.Side, read["1"].Target!.At));
        Assert.Null(read["Base.3"].Source);
        Assert.Equal((SheetSide.Top, 120), (read["Base.3"].Target!.Side, read["Base.3"].Target!.At));
    }

    [Fact]
    public void Sheets_KeepComments()
    {
        var model = Create();
        // Lines that look like a place, quotes and other letters: the text comes back as it was.
        string[] texts = ["Only paid orders.", "Größe: \"klein\" \\ 😀\n\nOrder:\n  x: 1\n  y: 2", "true"];
        var sheet = new SheetDefinition { Name = "Orders", Comments = [.. texts.Select((t, i) => new SheetComment { X = 40 * i, Y = -20, Text = t })] };
        var store = new Store();

        var (saved, _) = ModelDesign.Save(Change(model, sheets: new SheetsDefinition { Packages = { ["Acme.Shop"] = new SheetsPackage { Sheets = [sheet] } } }), store);

        Assert.Contains("- { x: 0, y: -20, text: \"Only paid orders.\" }\n", store.Written[Path.ChangeExtension(ModelFile, ".sheets.yaml")]);
        var read = saved.Sheets["Shop"].Packages["Acme.Shop"].Sheets[0].Comments;
        Assert.Equal(texts, read.Select(c => c.Text));
        Assert.Equal([(0, -20), (40, -20), (80, -20)], read.Select(c => (c.X, c.Y)));
    }

    [Fact]
    public void Sheets_KeepSizes()
    {
        var model = Create();
        var sheet = new SheetDefinition
        {
            Name = "Orders",
            Classes = { ["Order"] = new SheetPlace { X = 0, Y = 0, Width = 300, Height = 200 }, ["Line"] = new SheetPlace { X = 400, Y = -20, Width = 160 } },
            Comments = [new SheetComment { X = 0, Y = 300, Width = 200, Height = 80, Text = "Paid" }],
        };
        var store = new Store();

        var (saved, _) = ModelDesign.Save(Change(model, sheets: new SheetsDefinition { Packages = { ["Acme.Shop"] = new SheetsPackage { Sheets = [sheet] } } }), store);

        var text = store.Written[Path.ChangeExtension(ModelFile, ".sheets.yaml")];
        Assert.Contains(" Order: { x: 0, y: 0, width: 300, height: 200 }\n", text);
        Assert.Contains(" Line: { x: 400, y: -20, width: 160 }\n", text);
        Assert.Contains("- { x: 0, y: 300, width: 200, height: 80, text: \"Paid\" }\n", text);
        var read = saved.Sheets["Shop"].Packages["Acme.Shop"].Sheets[0];
        Assert.Equal((300, 200), (read.Classes["Order"].Width, read.Classes["Order"].Height));
        Assert.Equal((160, null), (read.Classes["Line"].Width, read.Classes["Line"].Height));
        Assert.Equal((200, 80), (read.Comments[0].Width, read.Comments[0].Height));
    }

    /// <summary>Shop on the module Base, a project reference: Base in a folder and project file of its own.</summary>
    private ModelView CreateOnModule()
    {
        Create();
        Directory.CreateDirectory(Path.Combine(_dir.FullName, "base"));
        Write("base/base.notproject", "# The Base module.\nname: Base\nkind: module\nlayers:\n  - model: [base.yaml]\n    rules: [base.rules.yaml]\n");
        Write("base/base.yaml", "name: Base\nnamespace: Acme.Base\ncidPrefix: 3\nclasses:\n  # People.\n  - cid: 1\n    name: Contact\n    properties:\n      - { id: 1, name: Name, type: string }\n");
        Write("base/base.rules.yaml", "packages:\n  Acme.Base:\n    entities:\n      Contact:\n        rules: [{ required: Name }]\n");
        Write("shop.notproject", "name: Shop\nreferences: [{ name: Base, path: base }]\nlayers:\n  - model: [Shop.Model/shop.yaml]\n");
        File.WriteAllText(ModelFile, File.ReadAllText(ModelFile).Replace("cidPrefix: 7", "cidPrefix: 7\r\ndependsOn: [Base]"));
        return ModelDesign.Load(Project);
    }

    private static LayerChange Layer(ModelView model, string layer, SheetsDefinition? sheets = null)
    {
        var own = model.Own[layer];
        return new LayerChange(layer, own.Classes, own.Interfaces, own.Associations, own.Extensions, own.ViewModels, sheets ?? new SheetsDefinition());
    }

    private static SheetsDefinition SheetWith(string package, string type)
        => new() { Packages = { [package] = new SheetsPackage { Sheets = [new SheetDefinition { Name = "All", Classes = { [type] = new SheetPlace() } }] } } };

    [Fact]
    public void AModuleReferredToByPath_IsEditedAlong_InItsOwnFiles()
    {
        var model = CreateOnModule();
        var shop = Read("shop.notproject");
        var change = Layer(model, "Base", SheetWith("Acme.Base", "Person"));
        change.Classes[0].Name = "Person";

        var (saved, written) = ModelDesign.Save(new ModelChange(Project, model.Version, [change]), new Store());

        Assert.Equal(["base/base.notproject", "base/base.rules.yaml", "base/base.sheets.yaml", "base/base.yaml"], written.Order(StringComparer.Ordinal));
        Assert.Contains("  # People.\n  - cid: 1\n    name: Person\n", Read("base/base.yaml"));
        Assert.Contains("      Person:\n", Read("base/base.rules.yaml"));
        Assert.StartsWith("# The Base module.\n", Read("base/base.notproject"));
        Assert.Contains("    sheets: [base.sheets.yaml]", Read("base/base.notproject"));
        Assert.Equal(shop, Read("shop.notproject"));
        Assert.Equal("Acme.Base.Person", Assert.Single(saved.Classes, c => c.Layer == "Base").FullName);
    }

    [Fact]
    public void AModule_DoesNotGetWhatOnlyThisProjectHas()
    {
        var model = CreateOnModule();
        var store = new Store();

        // Shop's Order is no class of Base's model, though it is one of the merged model.
        var sheet = Assert.Throws<InvalidOperationException>(() => ModelDesign.Save(new ModelChange(Project, model.Version, [Layer(model, "Base", SheetWith("Acme.Base", "Acme.Shop.Order"))]), store));
        Assert.Contains("Base must hold without this project, too", sheet.Message);
        Assert.Empty(store.Written);
    }

    [Fact]
    public void AChangeOfAModule_ThatBreaksALayerThisProjectDoesNotUse_IsRefused()
    {
        var model = CreateOnModule();
        Write("base/base.notproject", "name: Base\nkind: module\nlayers:\n  - model: [base.yaml]\n  - model: [more.yaml]\n");
        Write("base/more.yaml", "name: More\nnamespace: Acme.More\ndependsOn: [Base]\nextensions:\n  - class: Contact\n    properties:\n      - { id: 1, name: Phone, type: string }\n");
        model = ModelDesign.Load(Project);
        Assert.DoesNotContain(model.Layers, l => l.Name == "More");
        var change = Layer(model, "Base");
        change.Classes[0].Name = "Person";
        var store = new Store();

        var e = Assert.Throws<InvalidOperationException>(() => ModelDesign.Save(new ModelChange(Project, model.Version, [change]), store));

        Assert.Contains("extends unknown class 'Contact'", e.Message);
        Assert.Empty(store.Written);
    }

    [Fact]
    public void Sheets_NeedClassesOfTheModel()
    {
        var model = Create();
        var sheets = new SheetsDefinition { Packages = { ["Acme.Shop"] = new SheetsPackage { Sheets = [new SheetDefinition { Name = "All", Classes = { ["Nope"] = new SheetPlace() } }] } } };

        var e = Assert.Throws<ArgumentException>(() => ModelDesign.Save(Change(model, sheets: sheets), new Store()));
        Assert.Contains("no class, interface or view model Nope", e.Message);
    }
}
