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
    public void AReferenceToAText_IsNoLanguage()
    {
        var view = Create("""
            packages:
              Acme.Shop:
                entities:
                  Order:
                    style: { title: { ref: Order/Name } }
                    texts: { Name: { "": Order, de: Auftrag } }
            """);

        Assert.Equal(["", "de"], view.Languages);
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
    public void TheAccent_GoesOnTopOfTheFile_ChangesInPlace_AndGoesAgain()
    {
        UiView Save(UiView from, JsonNode? accent) => UiDesign.Save(new UiChange(Project, from.Version, "Shop", [], Accent: new AccentChange(accent)), new Store()).View;
        string Head() => string.Join('\n', File.ReadAllText(UiFile).ReplaceLineEndings("\n").Split('\n').Take(3));
        var before = Create();
        var text = File.ReadAllText(UiFile);

        var view = Save(before, "teal");
        Assert.Equal("# How the Shop shows its things.\naccent: teal\npackages:", Head());
        Assert.Equal(("teal", null, null), (view.Accent!.Own!.GetValue<string>(), view.Accent.Below, view.Accent.Origin));

        view = Save(view, new JsonObject { [""] = "teal", ["dark"] = "cyan" });
        Assert.Equal("# How the Shop shows its things.\naccent: { \"\": teal, dark: cyan }\npackages:", Head());

        // A save of entities alone keeps it.
        view = UiDesign.Save(new UiChange(Project, view.Version, "Shop", []), new Store()).View;
        Assert.Equal("cyan", view.Accent!.Own!["dark"]!.GetValue<string>());

        view = Save(view, null);
        Assert.Null(view.Accent!.Own);
        Assert.Equal(text.ReplaceLineEndings("\n"), File.ReadAllText(UiFile).ReplaceLineEndings("\n"));
    }

    private ProjectSummary Languages(params string[] languages) => ProjectDetails.Save(new ProjectChange(Project, Languages: languages), new DiskStore());

    [Fact]
    public void TheProjectsLanguages_HaveTheInvariantOneFirst_AndKeepTheirOrder()
    {
        Create();
        string Now() => File.ReadAllText(Project).ReplaceLineEndings("\n");
        Assert.Equal(["en", "de"], ProjectSummary.Open(Project).Languages);   // the file names none

        Assert.Equal(["en", "fr", "it"], Languages("en", "fr", "it").Languages);
        Assert.StartsWith("name: Shop\nlanguages: [en, fr, it]\nlayers:\n", Now());
        // The invariant texts, the project's others in its order, then those only the texts have.
        Assert.Equal(["", "fr", "it", "de"], UiDesign.Load(Project).Languages);

        Assert.Equal(["it", "en", "fr"], Languages("it", "en", "fr").Languages);
        Assert.StartsWith("name: Shop\nlanguages: [it, en, fr]\nlayers:\n", Now());
        Change(description: "Sells things");
        Assert.StartsWith("name: Shop\ndescription: Sells things\nlanguages: [it, en, fr]\nlayers:\n", Now());
        Assert.Equal(["it"], Languages("it").Languages);
    }

    [Fact]
    public void LanguagesThatAreWrong_AreRejected_AndNothingIsWritten()
    {
        Create();
        var text = File.ReadAllText(Project);

        Assert.Contains("at least one language", Assert.Throws<ArgumentException>(() => Languages()).Message);
        Assert.Contains("named twice", Assert.Throws<ModelDefinitionException>(() => Languages("en", "de", "en")).Message);
        Assert.Contains("'de-AT' is no language", Assert.Throws<ModelDefinitionException>(() => Languages("en", "de-AT")).Message);
        Assert.Equal(text, File.ReadAllText(Project));
    }

    private ProjectSummary Change(string? name = null, string? version = null, string? description = null, string? accent = null, string theme = "")
        => ProjectDetails.Save(new ProjectChange(Project, name, version, description, accent == null ? null : new Dictionary<string, string> { [theme] = accent }), new DiskStore());

    [Fact]
    public void TheProjectsData_ChangesInPlace_AndOnlyWhatIsGiven()
    {
        Create();
        var text = File.ReadAllText(Project).ReplaceLineEndings("\n");
        string Now() => File.ReadAllText(Project).ReplaceLineEndings("\n");

        var summary = Change(name: "Web Shop", version: "1.2", description: "  Sells things: # all kinds.  \r\n\r\n  - and more\n");

        Assert.Equal(("Web Shop", "1.2.0", "Sells things: # all kinds.\n\n  - and more"), (summary.Name, summary.Version, summary.Description));
        Assert.Contains("version: 1.2.0\ndescription: |-\n  Sells things: # all kinds.\n\n    - and more\n", Now());
        var several = Now();

        // Shorter lines, one line, and none: what is below stays as it was.
        Assert.Equal("Two\nlines", Change(description: "Two\nlines").Description);
        Assert.Contains("description: |-\n  Two\n  lines\n", Now());
        Assert.Equal("One: line", Change(description: "One: line").Description);
        Assert.Contains("description: \"One: line\"\n", Now());
        Change(description: summary.Description);
        Assert.Equal(several, Now());
        summary = Change(description: "");
        Assert.Equal((null, "Web Shop", "1.2.0"), (summary.Description, summary.Name, summary.Version));
        Assert.Equal(text.Split('\n').Where(l => !l.StartsWith("name:") && !l.StartsWith("version:")),
            Now().Split('\n').Where(l => !l.StartsWith("name:") && !l.StartsWith("version:")));
    }

    [Theory]
    [InlineData("", null, null, "The name starts with a letter")]
    [InlineData("a -- b", null, null, "The name starts with a letter")]
    [InlineData(null, "1.x", null, "'1.x' is no version")]
    [InlineData("Fine", null, "#12", "'#12' is no hex colour")]
    public void ProjectDataThatIsWrong_IsRejected_AndNothingIsWritten(string? name, string? version, string? accent, string message)
    {
        Create();
        var (project, ui) = (File.ReadAllText(Project), File.ReadAllText(UiFile));

        var problem = Assert.ThrowsAny<Exception>(() => Change(name, version, accent: accent));

        Assert.Contains(message, problem.Message);
        Assert.Equal((project, ui), (File.ReadAllText(Project), File.ReadAllText(UiFile)));
    }

    [Fact]
    public void TheProjectsAccent_IsItsTopLayers_AndLeavesThoseOfSingleThemes()
    {
        Create();

        Assert.Equal("#12b886", Change(accent: "#12b886").Accent.Own!.GetValue<string>());
        Assert.Contains("\naccent: \"#12b886\"\n", File.ReadAllText(UiFile).ReplaceLineEndings("\n"));

        File.WriteAllText(UiFile, File.ReadAllText(UiFile).Replace("accent: \"#12b886\"", "accent: { dark: cyan }"));
        Change(accent: "#ff0000");
        Assert.Contains("\naccent: { \"\": \"#ff0000\", dark: cyan }\n", File.ReadAllText(UiFile).ReplaceLineEndings("\n"));
        Change(accent: "");
        Assert.Contains("\naccent: { dark: cyan }\n", File.ReadAllText(UiFile).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheProjectsAccent_OfASingleTheme_LeavesThatForEveryTheme()
    {
        Create();
        string Now() => File.ReadAllText(UiFile).ReplaceLineEndings("\n");

        Change(accent: "#12b886");
        Change(accent: "#ff0000", theme: "dark");
        Assert.Contains("\naccent: { \"\": \"#12b886\", dark: \"#ff0000\" }\n", Now());
        Change(accent: "", theme: "dark");
        Assert.Contains("\naccent: \"#12b886\"\n", Now());   // only that for every theme: plain again
        Change(accent: "");
        Assert.DoesNotContain("accent", Now());
        Change(accent: "#ff0000", theme: "dark");
        Assert.Contains("\naccent: { dark: \"#ff0000\" }\n", Now());
    }

    [Fact]
    public void TheProjectsAccent_OfALayerWithoutAUiFile_KeepsTheOtherChanges()
    {
        Create(ui: null);

        var summary = Change(name: "Other", accent: "#12b886");

        Assert.Equal(("Other", "#12b886"), (summary.Name, summary.Accent.Own!.GetValue<string>()));
        Assert.Contains("ui: [", File.ReadAllText(Project));
    }

    [Fact]
    public void TheAccent_OfALayerWithoutAUiFile_MakesOne_AndLeavesItValidWhenItGoes()
    {
        var view = Create(ui: null);

        view = UiDesign.Save(new UiChange(Project, view.Version, "Shop", [], Accent: new AccentChange("teal")), new Store()).View;
        Assert.Equal("teal", view.Accent!.Own!.GetValue<string>());
        Assert.Contains("accent: teal\n", File.ReadAllText(UiFile).ReplaceLineEndings("\n"));

        view = UiDesign.Save(new UiChange(Project, view.Version, "Shop", [], Accent: new AccentChange(null)), new Store()).View;
        Assert.Null(view.Accent!.Own);
        Assert.DoesNotContain("accent", File.ReadAllText(UiFile));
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

    [Fact]
    public void Rules_OfALowerLayer_AreSwitchedOffInTheLayersOwnRuleFile()
    {
        CreateOnBase();
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.notproject"),
            "name: Base\nlayers:\n  - model: [base.yaml]\n    ui: [base.ui.yaml]\n    rules: [base.rules.yaml]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.rules.yaml"),
            "packages:\n  Acme.Base:\n    entities:\n      Order:\n        rules:\n          - unique: [Number]\n");
        var view = UiDesign.Load(Project, kindKey: "rules");
        var order = Entity(view, "Acme.Base.Order");
        Assert.Equal("rules", view.Kind);
        Assert.Equal("Base", order.Origins["rules/unique:Number"]);
        Assert.Contains("unique:Number", order.Below["rules"]!.ToJsonString());

        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new()
        {
            ["Acme.Base.Order"] = JsonNode.Parse("""{ "rules": [{ "name": "unique:Number", "enabled": false }, { "name": "HasNumber", "required": "Number" }] }""")!.AsObject(),
        }, "rules"), new Store());

        Assert.Contains("    rules: [shop.rules.yaml]", File.ReadAllText(Project));
        Assert.Equal("""
            # The rules of the Shop layer: what objects of its entities must keep.
            packages:
              Acme.Base:
                entities:
                  Order:
                    rules:
                      # BEGIN Override of Base
                      - { name: "unique:Number", enabled: false }
                      # END Override of Base
                      - { name: HasNumber, required: Number }

            """, File.ReadAllText(Path.Combine(_dir.FullName, "shop.rules.yaml")).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheUiOfAModuleReferredToByPath_IsEditedInItsOwnFiles()
    {
        CreateOnBase();
        File.WriteAllText(Path.Combine(_dir.FullName, "shop.yaml"),
            "name: Shop\nnamespace: Acme.Shop\ncidPrefix: 7\ndependsOn: [Base]\nclasses:\n  - { cid: 1, name: Line, properties: [{ id: 1, name: Text, type: string }] }\n");
        var project = File.ReadAllText(Project);
        var view = UiDesign.Load(Project, "Base", "rules");
        Assert.Equal(["Base", "Shop"], view.Layers);
        Assert.Contains(view.Entities, e => e.FullName == "Acme.Base.Order");
        Assert.DoesNotContain(view.Entities, e => e.FullName == "Acme.Shop.Line");
        UiChange Change(string entity, string rule) => new(Project, view.Version, "Base", new() { [entity] = JsonNode.Parse($$"""{ "rules": [{ "required": "{{rule}}" }] }""")!.AsObject() }, "rules");

        var e = Assert.Throws<InvalidOperationException>(() => UiDesign.Save(Change("Acme.Shop.Line", "Text"), new Store()));
        Assert.Contains("Base must hold without this project, too", e.Message);

        UiDesign.Save(Change("Acme.Base.Order", "Number"), new Store());
        Assert.Contains("    rules: [base.rules.yaml]", File.ReadAllText(Path.Combine(_dir.FullName, "base", "base.notproject")));
        Assert.Contains("required: Number", File.ReadAllText(Path.Combine(_dir.FullName, "base", "base.rules.yaml")));
        Assert.Equal(project, File.ReadAllText(Project));
    }

    [Fact]
    public void AWorkflowOfALowerLayer_IsOverriddenInTheLayersOwnWorkflowFile()
    {
        CreateOnBase();
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.notproject"),
            "name: Base\nlayers:\n  - model: [base.yaml]\n    ui: [base.ui.yaml]\n    workflows: [base.workflows.yaml]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.workflows.yaml"),
            "packages:\n  Acme.Base:\n    entities:\n      Order:\n        workflows:\n          - { name: stamp, steps: [{ set: { feature: Number, value: '\"1\"' } }, { save: {} }] }\n");
        var view = UiDesign.Load(Project, kindKey: "workflows");
        Assert.Equal("Base", Entity(view, "Acme.Base.Order").Origins["workflows/Custom:stamp"]);

        UiDesign.Save(new UiChange(Project, view.Version, "Shop", new()
        {
            ["Acme.Base.Order"] = JsonNode.Parse("""
                { "workflows": [{ "name": "stamp", "condition": "Number == null", "steps": [
                  { "question": { "text": { "": "Stamp it?" }, "variable": "sure" } },
                  { "if": { "test": "sure", "then": [{ "set": { "feature": "Number", "value": "\"2\"" } }, { "save": {} }] } }] }] }
                """)!.AsObject(),
        }, "workflows"), new Store());

        Assert.Contains("    workflows: [shop.workflows.yaml]", File.ReadAllText(Project));
        var text = File.ReadAllText(Path.Combine(_dir.FullName, "shop.workflows.yaml")).ReplaceLineEndings("\n");
        Assert.Contains("""
                    workflows:
                      # BEGIN Override of Base
                      - name: stamp
                        condition: Number == null
                        steps:
                          - question: { text: { "": Stamp it? }, variable: sure }
                          - if:
                              test: sure
                              then:
                                - { set: { feature: Number, value: "\"2\"" } }
                                - { save: {} }
                      # END Override of Base
            """, text);
    }

    [Fact]
    public void TheLayersWorkflows_Load_WhileItsUiFileHasACommandThatStartsOne()
    {
        Create(ui: null);
        File.WriteAllText(UiFile, "packages:\n  Acme.Shop:\n    entities:\n      Order:\n        menus:\n          toolbar:\n            items:\n" +
            "              - command: { name: greet, title: { \"\": greet }, workflowType: Custom, workflowName: greet, contextObject: this }\n");
        File.AppendAllText(Project, "    ui: [shop.ui.yaml]\n    workflows: [shop.workflows.yaml]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "shop.workflows.yaml"),
            "packages:\n  Acme.Shop:\n    entities:\n      Order:\n        workflows:\n          - { name: greet, steps: [{ save: {} }] }\n");

        var view = UiDesign.Load(Project, kindKey: "workflows");

        Assert.Contains("greet", Entity(view, "Acme.Shop.Order").Own!["workflows"]!.ToJsonString());
    }

    [Fact]
    public void Events_OfALowerLayer_AreSwitchedOffInTheLayersOwnEventFile_AndOneWithoutStepsIsRefused()
    {
        CreateOnBase();
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.notproject"),
            "name: Base\nlayers:\n  - model: [base.yaml]\n    ui: [base.ui.yaml]\n    events: [base.events.yaml]\n");
        File.WriteAllText(Path.Combine(_dir.FullName, "base", "base.events.yaml"),
            "packages:\n  Acme.Base:\n    entities:\n      Order:\n        events:\n          - { name: stamp, on: saving, steps: [{ set: { feature: Number, value: '\"1\"' } }] }\n");
        var view = UiDesign.Load(Project, kindKey: "events");
        Assert.Equal("Base", Entity(view, "Acme.Base.Order").Origins["events/stamp"]);
        UiChange Change(string events) => new(Project, view.Version, "Shop", new() { ["Acme.Base.Order"] = JsonNode.Parse(events)!.AsObject() }, "events");

        var empty = Assert.ThrowsAny<Exception>(() => UiDesign.Save(Change("""{ "events": [{ "name": "fresh", "on": "created", "steps": [] }] }"""), new Store()));
        Assert.Contains("has no steps", empty.Message);

        UiDesign.Save(Change("""
            { "events": [{ "name": "stamp", "enabled": false },
              { "name": "fresh", "on": "created", "steps": [{ "set": { "feature": "Number", "value": "\"0\"" } }] }] }
            """), new Store());

        Assert.Contains("    events: [shop.events.yaml]", File.ReadAllText(Project));
        Assert.Contains("""
                    events:
                      # BEGIN Override of Base
                      - { name: stamp, enabled: false }
                      # END Override of Base
                      - name: fresh
                        on: created
                        steps:
                          - { set: { feature: Number, value: "\"0\"" } }
            """, File.ReadAllText(Path.Combine(_dir.FullName, "shop.events.yaml")).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void KnownObjects_GoToTheLayersOwnFile_AndAreCheckedAgainstTheModel()
    {
        Create();
        File.WriteAllText(Path.Combine(_dir.FullName, "shop.yaml"), """
            name: Shop
            namespace: Acme.Shop
            cidPrefix: 7
            interfaces:
              - { cid: 9, name: IKnown, namespace: Not.Core.Model, external: true }
            classes:
              - cid: 1
                name: Order
                interfaces: [Not.Core.Model.IKnown]
                properties:
                  - { id: 1, name: ShortName, type: string }
                  - { id: 2, name: Number, type: string }
              - cid: 2
                name: Line
            """);
        var view = UiDesign.Load(Project, kindKey: "knowns");
        Assert.True(Entity(view, "Acme.Shop.Order").CanBeKnown);
        Assert.False(Entity(view, "Acme.Shop.Line").CanBeKnown);
        UiChange Change(string entity, string known) => new(Project, view.Version, "Shop", new() { [entity] = JsonNode.Parse($$"""{ "knowns": [{{known}}] }""")!.AsObject() }, "knowns");

        Assert.Contains("IKnown", Assert.Throws<ModelDefinitionException>(() => UiDesign.Save(Change("Acme.Shop.Line", """{ "name": "A", "key": { "X": 1 } }"""), new Store())).Message);
        Assert.Contains("no value", Assert.Throws<ModelDefinitionException>(() => UiDesign.Save(Change("Acme.Shop.Order", """{ "name": "A", "key": { "ShortName": "" } }"""), new Store())).Message);

        // A text that reads as a number stays a text.
        var (saved, _) = UiDesign.Save(Change("Acme.Shop.Order", """{ "name": "First", "key": { "ShortName": "Shop.First" }, "values": { "Number": "007" } }"""), new Store());

        Assert.Contains("    knowns: [shop.knowns.yaml]", File.ReadAllText(Project));
        Assert.Contains("""
                    knowns:
                      - name: First
                        key: { ShortName: Shop.First }
                        values: { Number: "007" }
            """, File.ReadAllText(Path.Combine(_dir.FullName, "shop.knowns.yaml")).ReplaceLineEndings("\n"));

        // Several without a name for code: told apart by their keys, so a change leaves the others as they are.
        var file = Path.Combine(_dir.FullName, "shop.knowns.yaml");
        File.WriteAllText(file, "packages:\n  Acme.Shop:\n    entities:\n      Order:\n        knowns:\n          - { name: \"#\", key: { ShortName: A } }   # keep\n          - { name: \"#\", key: { ShortName: B } }\n");
        view = UiDesign.Load(Project, kindKey: "knowns");
        UiDesign.Save(Change("Acme.Shop.Order", """{ "name": "#", "key": { "ShortName": "A" } }, { "name": "#", "key": { "ShortName": "C" } }"""), new Store());
        Assert.EndsWith("          - { name: \"#\", key: { ShortName: A } }   # keep\n          - { name: \"#\", key: { ShortName: C } }\n", File.ReadAllText(file).ReplaceLineEndings("\n"));

        Assert.Equal("007", Entity(saved, "Acme.Shop.Order").Own!["knowns"]![0]!["values"]!["Number"]!.GetValue<string>());
    }

    [Fact]
    public void AShortListOfEntries_IsWrittenInBlockStyle_SoItsEntriesHaveLinesOfTheirOwn()
    {
        var text = new YamlText("a: 1\nrules: [{ name: X, required: A }]\n");

        YamlTree.Apply(text, r => r, "rules", JsonNode.Parse("""[{ "name": "X", "required": "B" }]"""), UiIdentity.Of);
        YamlTree.Apply(text, r => r, "events", JsonNode.Parse("""[{ "name": "E", "on": "saving" }]"""), UiIdentity.Of);

        Assert.Equal("a: 1\nrules:\n  - { name: X, required: B }\nevents:\n  - { name: E, on: saving }\n", text.Result);
    }

    [Fact]
    public void AList_ChangesEntryByEntry_AndTheOthersKeepTheirComments()
    {
        var text = new YamlText("""
            rules:
              # Each number once.
              - unique: [Number]
              - name: Long
                # At least three.
                length: { feature: Number, min: 3 }
              - { name: Gone, required: Number }
            """);

        YamlTree.Apply(text, r => r, "rules", JsonNode.Parse("""
            [{ "name": "Long", "length": { "feature": "Number", "min": 4 } }, { "unique": ["Number"] }, { "name": "New", "required": "Number" }]
            """), UiIdentity.Of);

        Assert.Equal("""
            rules:
              - name: Long
                # At least three.
                length: { feature: Number, min: 4 }
              # Each number once.
              - unique: [Number]
              - { name: New, required: Number }

            """, text.Result.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("a: 1\n", """{ "a": 2 }""", "a: 2\n")]
    [InlineData("a:\n  b: 1   # keep\n  c: 2\n", """{ "a": { "b": 1, "d": [1, 2] } }""", "a:\n  b: 1   # keep\n  d: [1, 2]\n")]
    [InlineData("a: { b: 1 }\n", """{ "a": { "b": 1, "c": "x y" } }""", "a: { b: 1, c: x y }\n")]
    [InlineData("a: 1\n", """{ "a": 1, "c": "x: y" }""", "a: 1\nc: \"x: y\"\n")]
    [InlineData("a: 1\n", """{ "a": 1, "c": "a > b" }""", "a: 1\nc: a > b\n")]
    [InlineData("a: 1\n", """{ "a": 1, "c": "x # <y>" }""", "a: 1\nc: \"x # <y>\"\n")]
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
