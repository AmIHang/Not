using System.Text.Json.Nodes;
using Not.Designer;
using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Editing the UI in the designer: each entity's part of the layer's UI file changes in place, checked first.</summary>
public sealed class UiDesignTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-ui-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string Project => Path.Combine(_dir.FullName, "shop.notproject");
    private string UiFile => Path.Combine(_dir.FullName, "shop.ui.yaml");

    private UiView Create(string? ui = """
        # How the Shop shows its things.
        packages:
          Acme.Shop:
            entities:
              Order:
                style: { title: { "": Order, de: Auftrag } }
                features:
                  Number: { style: { title: No., width: 80 } }   # short
        """)
    {
        File.WriteAllText(Project, $"name: Shop\nlayers:\n  - model: [shop.yaml]\n{(ui == null ? "" : "    ui: [shop.ui.yaml]\n")}");
        File.WriteAllText(Path.Combine(_dir.FullName, "shop.yaml"), """
            name: Shop
            namespace: Acme.Shop
            cidPrefix: 7
            classes:
              - cid: 1
                name: Order
                properties:
                  - { id: 1, name: Number, type: string }
              - cid: 2
                name: Line
                properties:
                  - { id: 1, name: Amount, type: int }
            """);
        if (ui != null)
            File.WriteAllText(UiFile, ui);
        return UiDesign.Load(Project);
    }

    private sealed class Store : IProjectStore
    {
        public void Write(IReadOnlyDictionary<string, string> files)
        {
            foreach (var (path, text) in files)
                File.WriteAllText(path, text);
        }
    }

    private static UiEntityView Entity(UiView view, string name) => view.Entities.Single(e => e.FullName == name);

    [Fact]
    public void AnEntity_ShowsWhatTheFileSets_AndWhatItStartsFrom()
    {
        var view = Create();

        var order = Entity(view, "Acme.Shop.Order");
        Assert.Equal("Shop", order.Layer);
        Assert.Equal("Auftrag", order.Own!["style"]!["title"]!["de"]!.GetValue<string>());
        Assert.Equal(80, order.Own["features"]!["Number"]!["style"]!["width"]!.GetValue<long>());
        Assert.NotNull(order.Below["style"]?["title"]);   // below the file: the defaults the merger gives
        Assert.Contains(order.Members, m => m is { Name: "Number", Kind: "property", Type: "String" });
        Assert.Null(Entity(view, "Acme.Shop.Line").Own);
        Assert.Equal(["", "de"], view.Languages);
        Assert.Equal("shop.ui.yaml", view.File);
    }

    [Fact]
    public void ASave_ChangesTheEntitiesInPlace_AndAddsNewOnesToTheirPackage()
    {
        var view = Create();
        var order = (JsonObject)Entity(view, "Acme.Shop.Order").Own!.DeepClone();
        order["features"]!["Number"]!["style"]!["width"] = 120;
        ((JsonObject)order["style"]!)["accent"] = "blue";

        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new()
        {
            ["Acme.Shop.Order"] = order,
            ["Acme.Shop.Line"] = new JsonObject { ["lists"] = new JsonObject { ["all"] = new JsonObject { ["columns"] = new JsonArray("Amount") } } },
        }), new Store());

        Assert.Equal("""
            # How the Shop shows its things.
            packages:
              Acme.Shop:
                entities:
                  Order:
                    style: { title: { "": Order, de: Auftrag }, accent: blue }
                    features:
                      Number: { style: { title: No., width: 120 } }   # short
                  Line:
                    lists:
                      all: { columns: [Amount] }

            """, File.ReadAllText(UiFile).ReplaceLineEndings("\n"));
        Assert.Equal("blue", Entity(UiDesign.Load(Project), "Acme.Shop.Order").Own!["style"]!["accent"]!.GetValue<string>());
    }

    [Fact]
    public void Removing_WhatTheFileSetsForAnEntity_LeavesTheFileValid()
    {
        var view = Create();

        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new() { ["Acme.Shop.Order"] = null }), new Store());

        Assert.Equal("# How the Shop shows its things.\npackages: {}\n", File.ReadAllText(UiFile).ReplaceLineEndings("\n"));
        Assert.Null(Entity(UiDesign.Load(Project), "Acme.Shop.Order").Own);
    }

    [Fact]
    public void ALayerWithoutAUiFile_GetsOne()
    {
        var view = Create(ui: null);

        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new()
        {
            ["Acme.Shop.Order"] = new JsonObject { ["style"] = new JsonObject { ["title"] = "Order" } },
        }), new Store());

        Assert.Contains("    ui: [shop.ui.yaml]", File.ReadAllText(Project));
        Assert.Contains("    entities:\n      Order: { style: { title: Order } }", File.ReadAllText(UiFile).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ASave_TheModelRefuses_WritesNothing()
    {
        var view = Create();
        var before = File.ReadAllText(UiFile);

        Assert.Throws<ModelDefinitionException>(() => UiDesign.Save(new UiChange(Project, view.Version, "Shop", new()
        {
            ["Acme.Shop.Order"] = new JsonObject { ["features"] = new JsonObject { ["Nothing"] = new JsonObject { ["style"] = new JsonObject { ["width"] = 1 } } } },
        }), new Store()));
        Assert.Equal(before, File.ReadAllText(UiFile));
    }

    /// <summary>The Shop on a Base layer whose UI file sets Order's title, its Number feature and a list.</summary>
    private UiView CreateOnBase()
    {
        Directory.CreateDirectory(Path.Combine(_dir.FullName, "base"));
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.notproject"), "name: Base\nlayers:\n  - model: [base.yaml]\n    ui: [base.ui.yaml]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.yaml"),
            "name: Base\nnamespace: Acme.Base\ncidPrefix: 3\nclasses:\n  - cid: 1\n    name: Order\n    properties:\n      - { id: 1, name: Number, type: string }\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.ui.yaml"), """
            packages:
              Acme.Base:
                entities:
                  Order:
                    style: { title: Order }
                    features:
                      Number: { style: { width: 80 } }
                    lists:
                      all: { columns: [Number] }
            """);
        File.WriteAllText(Project, "name: Shop\nreferences:\n  - { name: Base, path: base }\nlayers:\n  - model: [shop.yaml]\n    ui: [shop.ui.yaml]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "shop.yaml"), "name: Shop\nnamespace: Acme.Shop\ndependsOn: [Base]\nclasses: []\n");
        File.WriteAllText(UiFile, "# The Shop's UI.\npackages: {}\n");
        return UiDesign.Load(Project);
    }

    [Fact]
    public void Overrides_OfALowerLayer_AreMarked_AndTheMarkersFollowTheChanges()
    {
        var view = CreateOnBase();
        var order = Entity(view, "Acme.Base.Order");
        Assert.Equal("Base", order.Origins["lists/all"]);
        Assert.Equal("Base", order.Origins["features/Number"]);

        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new()
        {
            ["Acme.Base.Order"] = JsonNode.Parse("""
                { "features": { "Number": { "style": { "width": 120 } } }, "lists": { "all": { "columns": ["Number"], "orderBy": ["Number desc"] }, "mine": { "columns": ["Number"] } } }
                """)!.AsObject(),
        }), new Store());

        Assert.Equal("""
            # The Shop's UI.
            packages:
              Acme.Base:
                entities:
                  Order:
                    features:
                      # BEGIN Override of Base
                      Number: { style: { width: 120 } }
                      # END Override of Base
                    lists:
                      # BEGIN Override of Base
                      all: { columns: [Number], orderBy: [Number desc] }
                      # END Override of Base
                      mine: { columns: [Number] }

            """, File.ReadAllText(UiFile).ReplaceLineEndings("\n"));

        view = UiDesign.Load(Project);
        var own = (JsonObject)Entity(view, "Acme.Base.Order").Own!.DeepClone();
        ((JsonObject)own["lists"]!).Remove("all");
        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new() { ["Acme.Base.Order"] = own }), new Store());

        var text = File.ReadAllText(UiFile).ReplaceLineEndings("\n");
        Assert.Equal(2, text.Split("Override of Base").Length - 1);   // the markers of the list went with it
        Assert.Contains("    lists:\n          mine: { columns: [Number] }", text.Replace("          lists:", "    lists:"));
    }

    [Theory]
    [InlineData("a: 1\n", """{ "a": 2 }""", "a: 2\n")]
    [InlineData("a:\n  b: 1   # keep\n  c: 2\n", """{ "a": { "b": 1, "d": [1, 2] } }""", "a:\n  b: 1   # keep\n  d: [1, 2]\n")]
    [InlineData("a: { b: 1 }\n", """{ "a": { "b": 1, "c": "x y" } }""", "a: { b: 1, c: x y }\n")]
    [InlineData("a: 1\n", """{ "a": 1, "c": "x: y" }""", "a: 1\nc: \"x: y\"\n")]
    [InlineData("a: 1\n", """{ "a": 1, "c": "a > b" }""", "a: 1\nc: \"a > b\"\n")]
    // Nested too deep for one line, though its block form is a single line: it goes below its key.
    [InlineData("a: 1\n", """{ "a": 1, "lookups": { "default": { "textFilter": ["Name"] } } }""", "a: 1\nlookups:\n  default: { textFilter: [Name] }\n")]
    [InlineData("a: 1\n", """{ "a": 1, "mask": "000" }""", "a: 1\nmask: \"000\"\n")]
    public void AValue_IsAppliedWhereItDiffers(string yaml, string json, string expected)
    {
        var text = new YamlText(yaml);
        foreach (var (key, value) in JsonNode.Parse(json)!.AsObject())
            YamlTree.Apply(text, r => r, key, value?.DeepClone());
        Assert.Equal(expected, text.Result);
    }

    [Fact]
    public void ALongValue_IsWrittenInBlockStyle()
    {
        var text = new YamlText("a: 1\n");
        YamlTree.Apply(text, r => r, "form", JsonNode.Parse("""{ "items": [{ "feature": "Number" }, { "section": { "name": "more", "items": [{ "feature": "Placed" }] } }] }"""));
        Assert.Equal("a: 1\nform:\n  items:\n    - { feature: Number }\n    - section:\n        name: more\n        items: [{ feature: Placed }]\n", text.Result);
    }
}
