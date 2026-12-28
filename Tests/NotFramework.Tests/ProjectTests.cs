using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Project files (.notproject): layers, references and the order their files load in.</summary>
public sealed class ProjectTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-project-");

    public void Dispose() => _dir.Delete(recursive: true);

    private static string Repository()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "NotFramework.slnx")))
            dir = dir.Parent!;
        return dir.FullName;
    }

    private string Write(string file, string text)
    {
        var path = Path.Combine(_dir.FullName, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Sample_ResolvesItsLayersAndTheFrameworksInDependencyOrder()
    {
        var project = NotProjectLoader.Resolve(Path.Combine(Repository(), "Tests", "NotFramework.Sample.Model", "sample.notproject"));

        Assert.Equal("Product", project.Top);
        Assert.Equal([("System", false), ("Security", false), ("Base", true), ("Product", true)], project.Layers.Select(l => (l.Name, l.Own)));
        Assert.Equal(["system.ui.yaml", "security.ui.yaml", "base.ui.yaml", "product.ui.yaml"], project.UiFiles.Select(Path.GetFileName));
        Assert.Equal(["security.rules.yaml", "product.rules.yaml"], project.RuleFiles.Select(Path.GetFileName));
        Assert.Contains(project.Merge().Classes, c => c.FullName == "Sample.Base.Contact");
    }

    [Fact]
    public void LayersNobodyDependsOn_AreLeftOut()
    {
        Write("lib/lib.notproject", "name: Lib\nlayers:\n  - model: [a.yaml]\n  - model: [b.yaml]\n");
        Write("lib/a.yaml", "name: A\n");
        Write("lib/b.yaml", "name: B\n");
        var app = Write("app.notproject", "name: App\nreferences: [{ name: Lib, path: lib }]\nlayers:\n  - model: [app.yaml]\n");
        Write("app.yaml", "name: App\ndependsOn: [B]\n");

        Assert.Equal(["B", "App"], NotProjectLoader.Resolve(app).Layers.Select(l => l.Name));
    }

    [Fact]
    public void LayersOfProjectReferences_AreEditable_ButNotThoseOfGitOrTheFramework()
    {
        void Module(string name, string references = "", string dependsOn = "", string id = "")
        {
            var folder = name.ToLowerInvariant();
            Write($"{folder}/{folder}.notproject", $"{id}name: {name}\nkind: module\nreferences: [{references}]\nlayers: [{{ model: [{folder}.yaml] }}]\n");
            Write($"{folder}/{folder}.yaml", $"name: {name}\ndependsOn: [{dependsOn}]\n");
        }
        Module("Core", id: $"id: {NotProjectDefinition.Framework}\n");
        Module("Parts");
        Module("Contacts", "{ name: Core, path: ../core }, { name: Parts, path: ../parts }", "Core, Parts");
        Module("Inner");
        Module("Billing", "{ name: Inner, path: ../inner }", "Inner");
        var app = Write("app.notproject", "name: App\nreferences: [{ name: Contacts, path: contacts }, { name: Billing, path: billing, git: https://example.com/billing }]\nlayers: [{ model: [app.yaml] }]\n");
        Write("app.yaml", "name: App\ndependsOn: [Contacts, Billing]\n");

        Assert.Equal([("Core", false), ("Parts", true), ("Contacts", true), ("Inner", false), ("Billing", false), ("App", true)],
            NotProjectLoader.Resolve(app).Layers.Select(l => (l.Name, l.Editable)));
    }

    [Fact]
    public void AProjectSeveralReferTo_IsReadOnce_FromTheNearestReference()
    {
        Write("lib/lib.notproject", "name: Lib\nkind: module\nlayers: [{ model: [lib.yaml] }]\n");
        Write("lib/lib.yaml", "name: Lib\n");
        Write("old-lib/lib.notproject", "name: Lib\nkind: module\nlayers: [{ model: [lib.yaml] }]\n");   // another copy, e.g. an older version
        Write("old-lib/lib.yaml", "name: Lib\n");
        Write("contacts/contacts.notproject", "name: Contacts\nkind: module\nreferences: [{ name: Lib, path: ../old-lib }]\nlayers: [{ model: [contacts.yaml] }]\n");
        Write("contacts/contacts.yaml", "name: Contacts\ndependsOn: [Lib]\n");
        var app = Write("app.notproject", "name: App\nreferences: [{ name: Contacts, path: contacts }, { name: Lib, path: lib }]\nlayers: [{ model: [app.yaml] }]\n");
        Write("app.yaml", "name: App\ndependsOn: [Contacts]\n");

        var project = NotProjectLoader.Resolve(app);

        Assert.Equal(["Lib", "Contacts", "App"], project.Layers.Select(l => l.Name));
        Assert.Equal(Path.Combine(_dir.FullName, "lib", "lib.notproject"), project.Layers[0].Project);   // the app's own reference
    }

    [Theory]
    [InlineData("1.2.5", "1.2.3", true)]    // a later fix: fine
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("1.2.2", "1.2.3", false)]   // an older fix
    [InlineData("1.3.0", "1.2.3", false)]   // another feature version may break
    [InlineData("2.2.3", "1.2.3", false)]   // another major version
    [InlineData("1.2", "1.2.0", true)]      // 1.2 is 1.2.0
    public void Versions_StandInForTheSameFeatureVersion_WithAtLeastItsFix(string actual, string required, bool satisfies)
        => Assert.Equal(satisfies, NotVersion.Parse(actual, "a").Satisfies(NotVersion.Parse(required, "r")));

    /// <summary>Lib in a version, Contacts needing Lib in <paramref name="contactsNeeds"/>, the app needing both.</summary>
    private string Modules(string lib, string contactsNeeds, string? appNeedsLib = null)
    {
        Write("lib/lib.notproject", $"name: Lib\nkind: module\nversion: {lib}\nlayers: [{{ model: [lib.yaml] }}]\n");
        Write("lib/lib.yaml", "name: Lib\n");
        Write("contacts/contacts.notproject", "name: Contacts\nkind: module\nversion: 1.0.0\n"
            + $"references: [{{ name: Lib, path: ../lib, version: {contactsNeeds} }}]\nlayers: [{{ model: [contacts.yaml] }}]\n");
        Write("contacts/contacts.yaml", "name: Contacts\ndependsOn: [Lib]\n");
        Write("app.yaml", "name: App\ndependsOn: [Contacts]\n");
        return Write("app.notproject", "name: App\nreferences:\n  - { name: Contacts, path: contacts, version: 1.0.0 }\n"
            + (appNeedsLib == null ? "" : $"  - {{ name: Lib, path: lib, version: {appNeedsLib} }}\n") + "layers: [{ model: [app.yaml] }]\n");
    }

    [Fact]
    public void ARepositoryWithSeveralModules_IsReferredToPerModule_ByItsProjectFile()
    {
        Write("acme/contacts.notproject", "id: 11111111-1111-1111-1111-111111111111\nname: Contacts\nkind: module\nlayers: [{ model: [contacts.yaml] }]\n");
        Write("acme/contacts.yaml", "name: Contacts\n");
        Write("acme/billing.notproject", "id: 22222222-2222-2222-2222-222222222222\nname: Billing\nkind: module\nlayers: [{ model: [billing.yaml] }]\n");
        Write("acme/billing.yaml", "name: Billing\n");
        Write("app.yaml", "name: App\ndependsOn: [Contacts, Billing]\n");
        var app = Write("app.notproject", "name: App\nreferences:\n"
            + "  - { id: 11111111-1111-1111-1111-111111111111, name: Contacts, path: acme/contacts.notproject }\n"
            + "  - { id: 22222222-2222-2222-2222-222222222222, name: Billing, path: acme/billing.notproject }\n"
            + "layers: [{ model: [app.yaml] }]\n");

        Assert.Equal(["Contacts", "Billing", "App"], NotProjectLoader.Resolve(app).Layers.Select(l => l.Name));
        Assert.Contains("holds several projects (", Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.FileIn(Path.Combine(_dir.FullName, "acme"))).Message);
    }

    [Fact]
    public void AReference_KnowsItsProjectByItsId_NotByItsName()
    {
        Write("lib/lib.notproject", "id: 11111111-1111-1111-1111-111111111111\nname: Contacts\nkind: module\nlayers: [{ model: [lib.yaml] }]\n");
        Write("lib/lib.yaml", "name: Lib\n");
        Write("app.yaml", "name: App\n");
        var app = Write("app.notproject", "name: App\nreferences: [{ id: 33333333-3333-3333-3333-333333333333, name: Contacts, path: lib }]\nlayers: [{ model: [app.yaml] }]\n");

        Assert.Contains("refers to 'Contacts' (33333333-3333-3333-3333-333333333333) in 'lib', but the project there is 'Contacts' (11111111-1111-1111-1111-111111111111)",
            Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.Resolve(app)).Message);
    }

    [Fact]
    public void AModulesModules_AreNeededInTheVersionItNeeds_OrALaterFix()
    {
        Assert.Equal(["Lib", "Contacts", "App"], NotProjectLoader.Resolve(Modules(lib: "1.2.7", contactsNeeds: "1.2.3", appNeedsLib: "1.2.5")).Layers.Select(l => l.Name));

        Assert.Contains("'Contacts' needs Lib 1.2.3 or a later fix of it, but the project in",
            Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.Resolve(Modules(lib: "1.2.1", contactsNeeds: "1.2.3"))).Message);
        Assert.Contains("is 1.3.0", Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.Resolve(Modules(lib: "1.3.0", contactsNeeds: "1.2.3"))).Message);
    }

    [Fact]
    public void TwoFeatureVersionsOfAProject_DoNotGoTogether()
        => Assert.Contains("'App' needs Lib 1.3.0 and 'Contacts' needs Lib 1.2.3: two major or feature versions of a project do not go together",
            Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.Resolve(Modules(lib: "1.3.0", contactsNeeds: "1.2.3", appNeedsLib: "1.3.0"))).Message);

    [Theory]
    [InlineData("name: X\nlayers: []\n", "name: X\n", "has no layers")]
    [InlineData("name: X\nkind: library\nlayers: [{ model: [x.yaml] }]\n", "name: X\n", "kind must be application or module, not 'library'")]
    [InlineData("name: X\nversion: one\nlayers: [{ model: [x.yaml] }]\n", "name: X\n", "Project 'X': 'one' is no version (major.feature.fix")]
    [InlineData("name: X\nreferences: [{ name: Y, path: ., version: 1.2.3 }]\nlayers: [{ model: [x.yaml] }]\n", "name: X\n",
        "Project 'X' refers to 'Y' in '.', but the project there is 'X'")]
    [InlineData("name: X\nreferences: [{ name: Gone, path: gone }]\nlayers: [{ model: [x.yaml] }]\n", "name: X\n",
        "holds no .notproject file (it does not exist; for a git reference: git submodule update --init)")]
    [InlineData("name: X\nlayers: [{ model: [x.yaml] }]\n", "name: X\ndependsOn: [Nope]\n", "Layer 'Nope' is in neither this project nor the projects it refers to")]
    [InlineData("name: X\nlayers: [{ model: [x.yaml] }, { model: [x.yaml] }]\n", "name: X\n", "Layer 'X' is in project")]
    [InlineData("name: X\nlayers: [{ ui: [x.ui.yaml] }]\n", "name: X\n", "a layer has no model file")]
    public void InvalidProjects_AreRejected(string project, string model, string error)
    {
        Write("x.yaml", model);
        var path = Write("x.notproject", project);

        Assert.Contains(error, Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.Resolve(path)).Message);
    }
}
