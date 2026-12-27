using System.IO.Compression;
using Not.Generator;
using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Projects as packages: packing them, finding them by id, overriding them with a folder, and their code.</summary>
public sealed class PackageTests : IDisposable
{
    private const string LibId = "11111111-1111-1111-1111-111111111111";
    private const string AppId = "22222222-2222-2222-2222-222222222222";
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-package-");

    public void Dispose() => _dir.Delete(recursive: true);

    private string Write(string file, string text)
    {
        var path = Path.Combine(_dir.FullName, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>A module Lib 1.2.3 in <paramref name="folder"/>, with a class and its logic.</summary>
    private string Lib(string folder = "lib")
    {
        Write($"{folder}/Lib/lib.yaml", "name: Lib\nnamespace: Lib\ncidPrefix: 30\nclasses: [{ cid: 1, name: Thing }]\n");
        Write($"{folder}/Lib/Logic/Thing.Logic.cs", "namespace Lib; public partial class Thing { }\n");
        Write($"{folder}/Lib/lib.settings.yaml", "Mail:\n  Sender: lib@example.com\n  Retries: 2\n");
        return Write($"{folder}/lib.notproject",
            $"id: {LibId}\nname: Lib\nkind: module\nversion: 1.2.3\nlayers: [{{ model: [Lib/lib.yaml], settings: [Lib/lib.settings.yaml], code: ['Lib/Logic/**/*.cs'] }}]\n");
    }

    private string App(string reference)
    {
        Write("app.yaml", "name: App\ndependsOn: [Lib]\n");
        Write("app.settings.yaml", "Mail:\n  Sender: app@example.com\n");
        return Write("app.notproject", $"id: {AppId}\nname: App\nreferences: [{reference}]\nlayers: [{{ model: [app.yaml], settings: [app.settings.yaml] }}]\n");
    }

    [Fact]
    public void AReferenceWithoutAPath_IsTheRestoredPackageOfItsId()
    {
        var package = Lib("packages/lib/1.2.3/not");
        var app = App($"{{ id: {LibId}, name: Lib, version: 1.2.0 }}");

        var project = NotProjectLoader.Resolve(app, [package]);

        Assert.Equal(["Lib", "App"], project.Layers.Select(l => l.Name));
        Assert.Equal([Path.Combine(_dir.FullName, "packages", "lib", "1.2.3", "not", "Lib", "Logic", "Thing.Logic.cs")], project.ReferencedCodeFiles);
        // The settings in layer order: the module's, then the application's over them.
        var settings = LayerSettings.Merge(project.SettingsFiles);
        Assert.Equal(("app@example.com", "2"), (settings["Mail:Sender"], settings["Mail:Retries"]));
        Assert.Contains("which is no restored package: restore the packages", Assert.Throws<ModelDefinitionException>(() => NotProjectLoader.Resolve(app)).Message);
    }

    [Fact]
    public void TheUserFile_PutsAFolderInPlaceOfAPackage()
    {
        var package = Lib("packages/lib/1.2.3/not");
        Lib("work");   // the module a developer works on
        var app = App($"{{ id: {LibId}, name: Lib, version: 1.2.0 }}");
        Write("app.notproject.user", $"overrides: [{{ id: {LibId}, path: work }}]\n");

        var project = NotProjectLoader.Resolve(app, [package]);

        Assert.Equal(Path.Combine(_dir.FullName, "work", "lib.notproject"), project.Layers[0].Project);
    }

    [Fact]
    public void AProjectsOwnCode_IsLeftToItsModelProject()
    {
        Lib();
        Assert.Empty(NotProjectLoader.Resolve(Path.Combine(_dir.FullName, "lib", "lib.notproject")).ReferencedCodeFiles);
    }

    [Fact]
    public void APackage_HoldsTheLayersAndAProjectFileWithoutPaths_AndDependsOnFeatureVersions()
    {
        Lib();
        var app = App($"{{ id: {LibId}, name: Lib, path: lib, version: 1.2.1 }}");
        File.AppendAllText(app, "version: 0.4.0\n");

        var file = NotPackager.Pack(app, Path.Combine(_dir.FullName, "out"));

        Assert.Equal($"{AppId}.0.4.0.nupkg", Path.GetFileName(file));
        using var zip = ZipFile.OpenRead(file);
        Assert.Contains(zip.Entries, e => e.FullName == "not/app.yaml");
        Assert.Contains(zip.Entries, e => e.FullName == "not/app.settings.yaml");
        Assert.Contains(zip.Entries, e => e.FullName == $"buildTransitive/{AppId}.props");
        var nuspec = Read(zip, $"{AppId}.nuspec");
        Assert.Contains("<packageType name=\"NotModule\" version=\"1.0\" />", nuspec);
        Assert.Contains($"<dependency id=\"{LibId}\" version=\"[1.2.1, 1.3.0)\"", nuspec);
        Assert.Contains("<title>App</title>", nuspec);
        var packaged = NotProjectLoader.Parse(Read(zip, "not/app.notproject"));
        Assert.Equal((LibId, "1.2.1", null), (packaged.References[0].Id.ToString(), packaged.References[0].Version, packaged.References[0].Path));
        Assert.Equal(["app.settings.yaml"], packaged.Layers[0].Settings);
        Assert.Contains("not\\app.notproject", Read(zip, $"buildTransitive/{AppId}.props"));
    }

    [Fact]
    public void APackage_NeedsWhatItBuildsOnInTheVersionItWasBuiltWith_WhenItsReferenceGivesNone()
    {
        Lib();
        var app = App($"{{ id: {LibId}, name: Lib, path: lib }}");
        File.AppendAllText(app, "version: 0.4.0\n");

        var file = NotPackager.Pack(app, Path.Combine(_dir.FullName, "out"));

        using var zip = ZipFile.OpenRead(file);
        Assert.Contains($"<dependency id=\"{LibId}\" version=\"[1.2.3, 1.3.0)\"", Read(zip, $"{AppId}.nuspec"));
        Assert.Equal("1.2.3", NotProjectLoader.Parse(Read(zip, "not/app.notproject")).References[0].Version);
    }

    [Fact]
    public void ARelease_TakesFromPackagesWhatHasAPathWhileDeveloping()
    {
        Lib("work");
        var package = Lib("packages/lib/1.2.3/not");
        var app = App($"{{ id: {LibId}, name: Lib, path: work, version: 1.2.0 }}");

        Assert.Equal(Path.Combine(_dir.FullName, "work", "lib.notproject"), NotProjectLoader.Resolve(app, [package]).Layers[0].Project);
        Assert.Equal(Path.GetFullPath(package), NotProjectLoader.Resolve(app, [package], fromPackages: true).Layers[0].Project);

        var props = Path.Combine(_dir.FullName, "app.packages.props");
        PackageReferences.Update(NotProjectLoader.Parse(File.ReadAllText(app)), props);
        var text = File.ReadAllText(props);
        Assert.Contains("<ItemGroup Condition=\"'$(NotFromPackages)' == 'true'\">", text);
        Assert.True(text.IndexOf($"Include=\"{LibId}\"", StringComparison.Ordinal) > text.IndexOf("NotFromPackages", StringComparison.Ordinal));   // only for a release
    }

    [Fact]
    public void PackageReferences_AreWrittenOnlyWhenTheyChanged()
    {
        var props = Path.Combine(_dir.FullName, "app.packages.props");
        var project = NotProjectLoader.Parse($"name: App\nreferences: [{{ id: {LibId}, name: Lib, version: 1.2.3 }}, {{ name: Here, path: here }}]\nlayers: []\n");

        Assert.True(PackageReferences.Update(project, props));
        Assert.False(PackageReferences.Update(project, props));
        Assert.Contains($"<PackageReference Include=\"{LibId}\" Version=\"[1.2.3, 1.3.0)\" />", File.ReadAllText(props));
        Assert.DoesNotContain("Here", File.ReadAllText(props));
        Assert.False(PackageReferences.Update(NotProjectLoader.Parse("name: Plain\nlayers: []\n"), Path.Combine(_dir.FullName, "none.props")));
        Assert.Contains("needs its id and version", Assert.Throws<ModelDefinitionException>(() =>
            PackageReferences.Update(NotProjectLoader.Parse($"name: App\nreferences: [{{ id: {LibId}, name: Lib }}]\nlayers: []\n"), props)).Message);
    }

    private static string Read(ZipArchive zip, string entry)
    {
        using var reader = new StreamReader(zip.GetEntry(entry)!.Open());
        return reader.ReadToEnd();
    }
}
