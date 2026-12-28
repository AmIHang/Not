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
        return new ModelChange(Project, model.Version, "Shop", classes, interfaces, associations, sheets ?? new SheetsDefinition());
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
    public void Sheets_NeedClassesOfTheModel()
    {
        var model = Create();
        var sheets = new SheetsDefinition { Packages = { ["Acme.Shop"] = new SheetsPackage { Sheets = [new SheetDefinition { Name = "All", Classes = { ["Nope"] = new SheetPlace() } }] } } };

        var e = Assert.Throws<ArgumentException>(() => ModelDesign.Save(Change(model, sheets: sheets), new Store()));
        Assert.Contains("no class or interface Nope", e.Message);
    }
}
