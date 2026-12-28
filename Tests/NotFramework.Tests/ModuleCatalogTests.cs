using System.IO.Compression;
using Not.Designer;
using Not.Generator;
using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Adding modules from package sources in the designer: the sources, searching them, and the edits to a project's files.</summary>
public sealed class ModuleCatalogTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-modules-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string Write(string name, string text)
    {
        var file = Path.Combine(_dir.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private static readonly Guid Contacts = Guid.Parse("4b1c7c2e-0d55-4e3a-9a57-0f9a9d1e6c11");

    /// <summary>The module Contacts 1.2.0, packed into the folder feed.</summary>
    private string Feed()
    {
        Write("contacts/contacts.notproject", $"id: {Contacts}\nname: Contacts\nkind: module\nversion: 1.2.0\nlayers:\n  - model: [contacts.yaml]\n");
        Write("contacts/contacts.yaml", "name: Contacts\nnamespace: Acme.Contacts\nclasses: []\n");
        var feed = Path.Combine(_dir.FullName, "feed");
        NotPackager.Pack(Path.Combine(_dir.FullName, "contacts", "contacts.notproject"), feed);
        return feed;
    }

    [Fact]
    public void AReference_GoesBelowTheOthers_AndTheCommentsStay()
    {
        var file = Write("shop.notproject", """
            # The Shop project.
            id: 7d0f3c2a-5a43-4c1c-9a0e-2b8f7e3f4a10
            name: Shop
            references:
              # The framework, a submodule.
              - { id: 9f5b1f3d-4da9-4861-a6e8-c9c9e23e85b2, name: Not, path: lib/not }   # keep me
            layers:
              - model: [shop.yaml]
            """);

        ProjectEdits.AddReference(file, Contacts, "Contacts", "1.2.0");

        var text = File.ReadAllText(file);
        Assert.Contains("# keep me", text);
        Assert.Contains("  # The framework, a submodule.", text);
        Assert.Contains($"lib/not }}   # keep me{Environment.NewLine}  - {{ id: {Contacts}, name: Contacts, version: 1.2.0 }}{Environment.NewLine}layers:", text);
        Assert.Equal(["Not", "Contacts"], NotProjectLoader.Parse(text).References.Select(r => r.Name));
        Assert.Throws<ArgumentException>(() => ProjectEdits.AddReference(file, Contacts, "Contacts", "1.2.0"));
    }

    [Theory]
    [InlineData("name: Shop\nreferences: []\nlayers:\n  - model: [shop.yaml]\n")]
    [InlineData("name: Shop\nlayers:\n  - model: [shop.yaml]\n")]
    public void AReference_IsTheFirst_WhenThereIsNoneYet(string project)
    {
        var file = Write("shop.notproject", project);

        ProjectEdits.AddReference(file, Contacts, "Contacts", "1.2.0");

        var parsed = NotProjectLoader.Parse(File.ReadAllText(file));
        Assert.Equal(Contacts, parsed.References.Single().Id);
        Assert.Equal("shop.yaml", parsed.Layers.Single().Model.Single());
    }

    [Theory]
    [InlineData("name: Shop\ndependsOn: [Security]   # the framework\nclasses: []\n", "dependsOn: [Security, Contacts]   # the framework")]
    [InlineData("name: Shop\ndependsOn: []\nclasses: []\n", "dependsOn: [Contacts]")]
    [InlineData("name: Shop\ndependsOn:\n  - Security\nclasses: []\n", "  - Security\n  - Contacts\n")]
    [InlineData("name: Shop\nnamespace: Acme.Shop\nclasses: []\n", "namespace: Acme.Shop\ndependsOn: [Contacts]\n")]
    public void ALayer_DependsOnTheModulesTopLayer_InTheStyleItIsWrittenIn(string model, string expected)
    {
        var file = Write("shop.yaml", model);

        ProjectEdits.AddDependsOn(file, "Contacts");
        ProjectEdits.AddDependsOn(file, "Contacts");   // once

        var text = File.ReadAllText(file).ReplaceLineEndings("\n");
        Assert.Contains(expected, text);
        Assert.Single(LayerLoader.Parse(text).DependsOn, "Contacts");
    }

    [Fact]
    public void APackage_GivesItsProjectAndLayers()
    {
        var feed = Feed();

        using var zip = ZipFile.OpenRead(Directory.GetFiles(feed, "*.nupkg").Single());
        var module = ModuleCatalog.Read(zip);

        Assert.Equal((Contacts, "Contacts", "1.2.0"), (module.Project.Id, module.Project.Name, module.Project.Version));
        Assert.Equal(["Contacts"], module.Layers);
    }

    [Fact]
    public async Task Modules_AreFoundInTheProjectsSources_WithTheirVersions()
    {
        var feed = Feed();
        Write("shop/nuget.config", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n  </packageSources>\n</configuration>\n");
        var root = Path.Combine(_dir.FullName, "shop");

        ModuleCatalog.AddSource(root, "acme", feed);
        var (modules, problems) = await ModuleCatalog.SearchAsync(root, "", prerelease: false);
        var package = await ModuleCatalog.FetchAsync(root, Contacts.ToString(), "1.2.0");

        Assert.Equal([("acme", feed, true, true)], ModuleCatalog.Sources(root).Select(s => (s.Name, s.Url, s.Enabled, s.InProject)));
        Assert.Contains("    <add key=\"acme\"", File.ReadAllText(Path.Combine(root, "nuget.config")));
        Assert.Empty(problems);
        var found = Assert.Single(modules);
        Assert.Equal((Contacts.ToString(), "Contacts", "1.2.0", "acme"), (found.Id.ToLowerInvariant(), found.Name, string.Join(",", found.Versions), string.Join(",", found.Sources)));
        Assert.Equal("Contacts", package.Project.Name);
        Assert.Throws<ArgumentException>(() => ModuleCatalog.AddSource(root, "ACME", feed));

        ModuleCatalog.RemoveSource(root, "acme");

        Assert.Empty(ModuleCatalog.Sources(root));
    }

    /// <summary>Shop on Base (a folder) and Contacts, whose layer depends on Base's; Shop's model file as given. Gives the project file.</summary>
    private string Shop(string model, string sheets = "")
    {
        Write("base/base.notproject", "name: Base\nkind: module\nlayers:\n  - model: [base.yaml]\n");
        Write("base/base.yaml", "name: Base\nnamespace: Acme.Base\ncidPrefix: 1\nclasses:\n  - { cid: 1, name: Thing }\n");
        Write("contacts/contacts.notproject", $"id: {Contacts}\nname: Contacts\nkind: module\nreferences:\n  - {{ name: Base, path: ../base }}\nlayers:\n  - model: [contacts.yaml]\n");
        Write("contacts/contacts.yaml", "name: Contacts\nnamespace: Acme.Contacts\ncidPrefix: 2\ndependsOn: [Base]\nclasses:\n  - { cid: 1, name: Contact }\n");
        Write("shop/shop.yaml", model);
        if (sheets != "")
            Write("shop/shop.sheets.yaml", sheets);
        return Write("shop/shop.notproject", $$"""
            name: Shop
            references:
              - { name: Base, path: ../base }   # keep me
              # The contacts.
              - { id: {{Contacts}}, name: Contacts, path: ../contacts }
            layers:
              - model: [shop.yaml]{{(sheets == "" ? "" : "\n    sheets: [shop.sheets.yaml]")}}
            """);
    }

    [Fact]
    public void AModule_IsRemoved_WithItsDependencyAndPlaces_AndWhatItBroughtStaysReachable()
    {
        var file = Shop("# The shop.\nname: Shop\nnamespace: Acme.Shop\ncidPrefix: 3\ndependsOn: [Contacts]\nclasses:\n  - { cid: 1, name: Order, base: Acme.Base.Thing }\n",
            "packages:\n  Acme.Shop:\n    sheets:\n    - name: Classes\n      classes:\n        Order: { x: 1, y: 2 }\n        Acme.Contacts.Contact: { x: 3, y: 4 }\n");
        Assert.Equal([("Base", true), ("Contacts", true)], ProjectSummary.Open(file).Modules.Select(m => (m.Name, m.Removable)));

        ModuleRemoval.Remove(file, Contacts.ToString(), new DiskStore());

        var text = File.ReadAllText(file);
        Assert.Contains("# keep me", text);
        Assert.DoesNotContain("ontacts", text);
        var model = File.ReadAllText(Path.Combine(_dir.FullName, "shop", "shop.yaml"));
        Assert.StartsWith("# The shop.", model);
        Assert.Contains("dependsOn: [Base]", model);   // reached through Contacts before
        Assert.Equal("Base", Assert.Single(ProjectSummary.Open(file).Modules).Name);
        Assert.Equal(["Order"], ModelDesign.Load(file).Sheets["Shop"].Packages["Acme.Shop"].Sheets.Single().Classes.Keys);
    }

    [Fact]
    public void AModule_TheModelStillNeeds_IsNotRemoved_AndTheFilesStay()
    {
        var file = Shop("name: Shop\nnamespace: Acme.Shop\ncidPrefix: 3\ndependsOn: [Base, Contacts]\nclasses:\n  - { cid: 1, name: Customer, base: Acme.Contacts.Contact }\n");
        var model = Path.Combine(_dir.FullName, "shop", "shop.yaml");
        var before = (File.ReadAllText(file), File.ReadAllText(model));

        // Nothing is written, not even for a moment: a store would be asked.
        var e = Assert.Throws<InvalidOperationException>(() => ModuleRemoval.Remove(file, Contacts.ToString(), new NoStore()));

        Assert.Contains("Contacts is still in use", e.Message);
        Assert.Equal(before, (File.ReadAllText(file), File.ReadAllText(model)));
    }

    [Fact]
    public void TheFramework_AndModulesOthersBring_AreNotRemovable()
    {
        Assert.Equal(NotProjectLoader.Parse(File.ReadAllText(Path.Combine(Repository(), "not.notproject"))).Id, NotProjectDefinition.Framework);
        var file = Shop("name: Shop\nnamespace: Acme.Shop\ncidPrefix: 3\ndependsOn: [Contacts]\nclasses: []\n");
        File.WriteAllText(file, File.ReadAllText(file).Replace("  - { name: Base, path: ../base }   # keep me", "  # no Base here"));

        Assert.Equal([("Base", false), ("Contacts", true)], ProjectSummary.Open(file).Modules.Select(m => (m.Name, m.Removable)));
        Assert.Contains("remove that instead", Assert.Throws<ArgumentException>(() => ModuleRemoval.Remove(file, "Base", new DiskStore())).Message);
    }

    private sealed class NoStore : IProjectStore
    {
        public void Write(IReadOnlyDictionary<string, string> files) => Assert.Fail($"Written: {string.Join(", ", files.Keys)}");
    }

    private static string Repository()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "NotFramework.slnx")))
            dir = dir.Parent!;
        return dir.FullName;
    }
}
