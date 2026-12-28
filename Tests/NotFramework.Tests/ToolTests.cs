using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Not.Designer;
using Not.Schema;
using Xunit;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Not.Core.Tests;

/// <summary>
/// The not tool around the designer: several designers at once, the user's recent projects, checking a project, following
/// changes of its files, the server for AI agents and the JSON schemas of the project files.
/// </summary>
public sealed class ToolTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-tool-");

    public void Dispose()
    {
        foreach (var file in _dir.EnumerateFiles("*", SearchOption.AllDirectories))
            file.Attributes = FileAttributes.Normal;
        _dir.Delete(recursive: true);
    }

    private static string Repository()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "NotFramework.slnx")))
            dir = dir.Parent!;
        return dir.FullName;
    }

    private string NewShop() => ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", "Acme.Shop", ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository())));

    // ── The designer ──────────────────────────────────────────────────────────

    [Fact]
    public void DesignerOptions_TellTheProjectThePortAndTheHostsOwn()
    {
        var options = DesignerOptions.Parse([@"C:\projects\Shop", "--port", "5300", "--no-browser", "--urls", "http://localhost:5400", "--Logging:LogLevel:Default=Warning"]);

        Assert.Equal(@"C:\projects\Shop", options.Project);
        Assert.Equal(5300, options.Port);
        Assert.False(options.Browser);
        Assert.Equal(["--urls", "http://localhost:5400", "--Logging:LogLevel:Default=Warning"], options.HostArgs!);
        Assert.True(DesignerOptions.Parse([]).Browser);
        Assert.Throws<ArgumentException>(() => DesignerOptions.Parse(["Shop", "Fleet"]));
    }

    [Fact]
    public void RecentProjects_NewestFirst_OnceEach_AtMostTen()
    {
        var recent = new RecentProjects(Path.Combine(_dir.FullName, "user", "recent.json"));
        Assert.Empty(recent.List());

        for (var i = 0; i < 12; i++)
            recent.Add(new RecentProject($@"C:\projects\P{i}\p{i}.notproject", $"P{i}"));
        recent.Add(new RecentProject(@"C:\projects\P5\p5.notproject", "P5", "1.2.0", "module"));

        // Another designer (a list of its own on the same file) sees the same.
        var list = new RecentProjects(Path.Combine(_dir.FullName, "user", "recent.json")).List();
        Assert.Equal(RecentProjects.Max, list.Count);
        Assert.Equal(["P5", "P11", "P10", "P9"], list.Take(4).Select(p => p.Name));
        Assert.Equal("1.2.0", list[0].Version);
        Assert.Equal(["P11", "P10"], recent.Remove(@"C:\projects\P5\p5.notproject").Take(2).Select(p => p.Name));
    }

    [Fact]
    public async Task ProjectWatch_TellsOfAChangedFile_NotOfOthers()
    {
        var file = NewShop();
        var folders = ProjectWatch.Folders(file);
        Assert.Contains(Path.GetDirectoryName(file)!, folders);
        Assert.Contains(Repository(), folders);   // the framework's folder: it builds on it

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var changes = ProjectWatch.ChangesAsync([Path.GetDirectoryName(file)!], cancel.Token, TimeSpan.FromMilliseconds(50)).GetAsyncEnumerator(cancel.Token);
        var next = changes.MoveNextAsync().AsTask();
        await Task.Delay(300);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(file)!, "notes.txt"), "not a project file");
        var model = Path.Combine(Path.GetDirectoryName(file)!, "Shop.Model", "shop.yaml");
        File.AppendAllText(model, "# changed by an editor\n");

        Assert.True(await next);
        Assert.Equal(model, changes.Current, ignoreCase: true);
        cancel.Cancel();
        await changes.DisposeAsync();
    }

    // ── Checking ──────────────────────────────────────────────────────────────

    [Fact]
    public void Check_OfANewProject_Holds()
    {
        var result = ProjectCheck.Check(Path.GetDirectoryName(NewShop())!);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(["System", "Security", "Shop"], result.Layers);
    }

    [Fact]
    public void Check_NamesTheFileThatDoesNotRead()
    {
        var file = NewShop();
        var model = Path.Combine(Path.GetDirectoryName(file)!, "Shop.Model", "shop.yaml");
        File.WriteAllText(model, File.ReadAllText(model).Replace("classes: []", "classes:\n  - cid: 1\n    nme: Customer"));

        var result = ProjectCheck.Check(file);

        Assert.False(result.Ok);
        Assert.StartsWith("Shop.Model/shop.yaml (line 8", result.Message);
        Assert.Equal(1, ProjectCheck.Run([Path.Combine(_dir.FullName, "nowhere")]));
    }

    // ── The server for AI agents ──────────────────────────────────────────────

    [Fact]
    public void Tools_AddAClassAndProperties_ThroughTheDesignersSave()
    {
        var file = NewShop();

        var added = JsonNode.Parse(NotTools.AddClass(file, "Shop", "Customer", properties: [new NewProperty("Name", "string", Required: true, MaxLength: 100)]))!;
        Assert.True(added["check"]!["ok"]!.GetValue<bool>(), added.ToJsonString());
        NotTools.AddProperties(file, "Shop", "Customer", [new NewProperty("Since", "dateTime"), new NewProperty("Credit", "Decimal", Precision: 12, Scale: 2)]);
        NotTools.AddClass(file, "Shop", "Order");
        NotTools.AddAssociation(file, "Shop", new AssociationEndDefinition { Class = "Order", Property = "Customer", Multiplicity = "0..1" },
            new AssociationEndDefinition { Class = "Customer", Property = "Orders", Multiplicity = "*" });

        var model = File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "Shop.Model", "shop.yaml"));
        Assert.Contains("# The Shop layer", model);   // its comments stay
        Assert.Contains("name: Customer", model);
        Assert.Contains("{ id: 1, name: Name, type: string, required: true, maxLength: 100 }", model);
        Assert.Contains("{ id: 3, name: Credit, type: decimal, precision: 12, scale: 2 }", model);
        Assert.Contains("cid: 2", model);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "Shop.Model", "shop.sheets.yaml")));   // nothing drawn: no sheets
        Assert.True(ProjectCheck.Check(file).Ok);

        var problem = Assert.Throws<ModelContextProtocol.McpException>(() => NotTools.AddProperties(file, "Shop", "Nobody", [new NewProperty("X", "string")]));
        Assert.Contains("unknown class 'Nobody'", problem.Message);
        Assert.Throws<ModelContextProtocol.McpException>(() => NotTools.AddClass(file, "Shop", "Bad", properties: [new NewProperty("X", "text")]));
        Assert.Contains("\"ok\": true", NotTools.Validate(file));
    }

    [Fact]
    public void Tools_AddPropertiesToAClassOfALowerLayer_ExtendsIt()
    {
        var file = NewShop();

        var added = JsonNode.Parse(NotTools.AddProperties(file, "Shop", "User", [new NewProperty("Phone", "string", MaxLength: 30)]))!;
        Assert.True(added["check"]!["ok"]!.GetValue<bool>(), added.ToJsonString());
        NotTools.AddProperties(file, "Shop", "Not.Modules.Security.User", [new NewProperty("Birthday", "dateTime")]);

        var model = File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "Shop.Model", "shop.yaml")).ReplaceLineEndings("\n");
        Assert.Contains("""
              - class: Not.Modules.Security.User
                properties:
                  - { id: 1, name: Phone, type: string, maxLength: 30 }
                  - { id: 2, name: Birthday, type: dateTime }
            """.ReplaceLineEndings("\n"), model);
        Assert.Contains("extensions", NotTools.GetModel(file));

        // An own class by its full name stays an own class.
        NotTools.AddClass(file, "Shop", "Customer");
        NotTools.AddProperties(file, "Shop", "Acme.Shop.Customer", [new NewProperty("Name", "string")]);
        Assert.Equal("Name", Assert.Single(ModelDesign.Load(file).Own["Shop"].Classes.Single(c => c.Name == "Customer").Properties).Name);
        Assert.Single(ModelDesign.Load(file).Own["Shop"].Extensions);
    }

    [Fact]
    public void NewProject_HasWhatEditorsAndAgentsNeed()
    {
        var root = Path.GetDirectoryName(NewShop())!;

        Assert.Contains("# Shop", File.ReadAllText(Path.Combine(root, "AGENTS.md")));
        Assert.Equal("@AGENTS.md\n", File.ReadAllText(Path.Combine(root, "CLAUDE.md")).ReplaceLineEndings("\n"));
        Assert.Equal("not", JsonNode.Parse(File.ReadAllText(Path.Combine(root, ".mcp.json")))!["mcpServers"]!["not"]!["command"]!.GetValue<string>());
        var schemas = JsonNode.Parse(File.ReadAllText(Path.Combine(root, ".vscode", "settings.json")))!["yaml.schemas"]!.AsObject();
        Assert.Equal(NotJsonSchema.Kinds.Count, schemas.Count);
        foreach (var (schema, files) in schemas)
            Assert.True(File.Exists(Path.Combine(root, schema)), $"{schema} is not there");
        Assert.Contains("Shop.Model/shop.yaml", schemas.Select(s => s.Value!.AsArray()[0]!.GetValue<string>()));
    }

    // ── JSON schemas ──────────────────────────────────────────────────────────

    [Fact]
    public void Schemas_InTheRepository_AreUpToDate()
    {
        foreach (var kind in NotJsonSchema.Kinds)
        {
            var file = Path.Combine(Repository(), SchemaFiles.Folder, SchemaFiles.FileName(kind));
            Assert.True(File.Exists(file) && File.ReadAllText(file).ReplaceLineEndings("\n") == NotJsonSchema.Write(kind),
                $"{SchemaFiles.Folder}/{SchemaFiles.FileName(kind)} is not up to date: dotnet run --project Designer/NotDesigner -- schemas");
        }
    }

    [Fact]
    public void Schemas_TakeTheFilesOfTheFrameworkTheSampleAndANewProject()
    {
        var projects = new[] { Path.Combine(Repository(), "not.notproject"), Path.Combine(Repository(), "Tests", "NotFramework.Sample.Model", "sample.notproject"), NewShop() };
        var checkedFiles = 0;
        foreach (var project in projects)
        {
            Valid("notproject", project);
            var folder = Path.GetDirectoryName(project)!;
            foreach (var layer in NotProjectLoader.Parse(File.ReadAllText(project)).Layers)
                foreach (var (kind, files) in new[] { ("model", layer.Model), ("ui", layer.Ui), ("workflows", layer.Workflows), ("rules", layer.Rules), ("events", layer.Events), ("knowns", layer.Knowns), ("sheets", layer.Sheets) })
                    foreach (var file in files)
                    {
                        Valid(kind, Path.Combine(folder, file));
                        checkedFiles++;
                    }
        }
        Assert.True(checkedFiles >= 10, $"only {checkedFiles} files");
    }

    [Fact]
    public void Schemas_RejectWhatTheLoaderRejects()
    {
        Assert.NotEmpty(Problems("model", "name: Shop\nclasses:\n  - cid: 1\n    nme: Customer\n"));
        Assert.NotEmpty(Problems("model", "name: Shop\nclasses:\n  - { cid: 1, name: C, properties: [{ id: 1, name: P, type: text }] }\n"));
        Assert.NotEmpty(Problems("ui", "packages:\n  Shop:\n    entities:\n      Customer:\n        rules: [{ unique: [Name] }]\n"));   // rules go in rule files
        Assert.Empty(Problems("rules", "packages:\n  Shop:\n    entities:\n      Customer:\n        rules: [{ unique: [Name] }]\n"));
        Assert.Empty(Problems("ui", "packages:\n  Shop:\n    entities:\n      Customer:\n        lists:\n          default: { columns: [Name, { name: Phone, style: { width: 120 } }] }\n"));
    }

    private static void Valid(string kind, string file)
    {
        var problems = Problems(kind, File.ReadAllText(file));
        Assert.True(problems.Count == 0, $"{file} ({kind}): {string.Join("; ", problems)}");
    }

    private static List<string> Problems(string kind, string yaml)
    {
        var schema = JsonSchema.FromText(NotJsonSchema.Write(NotJsonSchema.Kind(kind)));
        var json = JsonSerializer.SerializeToElement(Json(yaml));
        var result = schema.Evaluate(json, new EvaluationOptions { OutputFormat = OutputFormat.List });
        return result.IsValid ? [] : [.. (result.Details ?? []).Where(d => d.Errors is { Count: > 0 }).SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))];
    }

    /// <summary>A YAML file as JSON, its plain scalars read as the loader reads them (null, booleans, numbers, text).</summary>
    private static JsonNode? Json(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return stream.Documents.Count == 0 ? null : Node(stream.Documents[0].RootNode);

        static JsonNode? Node(YamlNode node) => node switch
        {
            YamlMappingNode map => new JsonObject(map.Children.Select(c => KeyValuePair.Create(((YamlScalarNode)c.Key).Value!, Node(c.Value)))),
            YamlSequenceNode list => new JsonArray([.. list.Children.Select(Node)]),
            YamlScalarNode { Style: not ScalarStyle.Plain } text => JsonValue.Create(text.Value),
            YamlScalarNode { Value: null or "" or "~" or "null" } => null,
            YamlScalarNode { Value: "true" or "false" } b => JsonValue.Create(b.Value == "true"),
            YamlScalarNode s when long.TryParse(s.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => JsonValue.Create(n),
            YamlScalarNode s when double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => JsonValue.Create(d),
            YamlScalarNode s => JsonValue.Create(s.Value),
            _ => throw new NotSupportedException(node.GetType().Name),
        };
    }
}
