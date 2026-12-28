using Not.Designer;
using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>The designer creates projects that refer to the framework, as a folder or as a git submodule, and opens them.</summary>
public sealed class DesignerTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-designer-");

    public void Dispose()
    {
        // git makes its object files read-only.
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

    [Fact]
    public void NewProject_OnAFrameworkFolder_RefersToItEverywhere()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", "Acme.Shop", ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository())));

        var root = Path.GetDirectoryName(file)!;
        Assert.Equal(Path.Combine(_dir.FullName, "Shop", "shop.notproject"), file);
        var texts = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText);
        Assert.Contains("Shop.Model/Shop.Model.csproj", texts.Keys);
        Assert.Contains("Shop.Web/ClientApp/src/main.tsx", texts.Keys);
        Assert.DoesNotContain(texts, t => t.Key.Contains("__") || t.Value.Contains("__Name") || t.Value.Contains("__Not"));   // every placeholder filled
        var framework = Path.GetRelativePath(root, Repository()).Replace('\\', '/');
        Assert.Contains($@"../{framework}\Core\NotEFCore\NotEFCore.csproj", texts["Shop.Model/Shop.Model.csproj"]);
        Assert.Contains($"file:../../{framework}/Client", texts["Shop.Web/ClientApp/package.json"]);
        Assert.Contains("AddNotSQLite<Acme.Shop.ShopModel>", texts["Shop.Web/Program.cs"]);
        Assert.Contains("app.UpdateNotSchema(", texts["Shop.Web/Program.cs"]);   // update scripts, no EnsureCreated
        Assert.Equal(Path.Combine(root, "Shop.Web", "Shop.Web.csproj"), SchemaDesign.WebProject(file));   // the designer runs it for them
        Assert.Contains("\"name\": \"Shop\"", texts["Shop.Web/ClientApp/public/manifest.webmanifest"]);
        foreach (var icon in new[] { "icon-192.png", "icon-512.png" })   // binary files arrive unchanged
            Assert.Equal(File.ReadAllBytes(Path.Combine(Repository(), "Templates", "Application", "__Name__.Web", "ClientApp", "public", icon)),
                File.ReadAllBytes(Path.Combine(root, "Shop.Web", "ClientApp", "public", icon)));
        Assert.Contains("dotnet build Shop.slnx", texts[".github/workflows/build.yml"]);
        Assert.Contains("-p:NotFromPackages=true", texts[".github/workflows/release.yml"]);
        Assert.Contains("/not-ui@~$version", texts[".github/workflows/release.yml"]);   // the client from its npm package
        Assert.Contains("<PackageReference Include=\"NotFramework.Sqlite\"", texts["Shop.Web/Shop.Web.csproj"]);
        Assert.Contains("<NotPackagesImported>true</NotPackagesImported>", texts["shop.packages.props"]);   // written already, no second build
        Assert.Contains("shop.notproject does not belong to", texts[".github/workflows/release.yml"]);
        var definition = NotProjectLoader.Parse(texts["shop.notproject"]);
        var not = NotProjectLoader.Parse(File.ReadAllText(Path.Combine(Repository(), "not.notproject")));
        Assert.NotNull(definition.Id);
        Assert.Equal((not.Id, "Not", not.Version), (definition.References[0].Id, definition.References[0].Name, definition.References[0].Version));

        var summary = ProjectSummary.Open(root);
        Assert.Equal(["System", "Security"], summary.Modules.Select(m => m.Name));   // the lowest first, without the project's own layer
        Assert.Equal(("Shop", "Shop"), (summary.Name, summary.Top));
        Assert.Equal([("System", false), ("Security", false), ("Shop", true)], summary.Layers.Select(l => (l.Name, l.Own)));
        Assert.Equal("Acme.Shop", summary.Layers[2].Namespace);
        Assert.Equal(["Shop.Model/shop.yaml", "Shop.Model/shop.ui.yaml"], summary.Layers[2].Files);
        Assert.Contains(summary.Layers[1].Classes, c => c.FullName == "Not.Modules.Security.User");
    }

    /// <summary>The start of a PNG file: what tells its size, and something that tells it from others.</summary>
    private static byte[] Png(int size, byte mark)
        => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, (byte)(size >> 8), (byte)size, 0, 0, (byte)(size >> 8), (byte)size, mark];

    [Fact]
    public void SetIcon_ReplacesTheImagesAndEveryPlaceThatNamesThem()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", "Acme.Shop", ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository())));
        var client = Path.Combine(Path.GetDirectoryName(file)!, "Shop.Web", "ClientApp");
        string[] Images() => [.. Directory.GetFiles(Path.Combine(client, "public"), "*.png").Select(f => Path.GetFileName(f)).Order()];
        Assert.Equal("Shop.Web/ClientApp/public/icon-192.png", ProjectSummary.Open(file).Web!.Icon);
        File.WriteAllText(Path.Combine(client, "public", "logo.png"), "the user's own");

        WebApp.SetIcon(file, Png(192, 1), Png(512, 1));

        var images = Images();
        Assert.Equal((3, "logo.png"), (images.Length, images[2]));   // the old icons are gone, other images stay
        Assert.Equal(Png(192, 1), File.ReadAllBytes(WebApp.IconFile(file)!));
        var html = File.ReadAllText(Path.Combine(client, "index.html"));
        Assert.Contains($"<link rel=\"icon\" type=\"image/png\" href=\"/{images[0]}\" />", html);
        Assert.Contains($"<link rel=\"apple-touch-icon\" href=\"/{images[0]}\" />", html);
        Assert.Contains("<link rel=\"manifest\" href=\"/manifest.webmanifest\" />", html);
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(client, "public", "manifest.webmanifest")))!;
        Assert.Equal("Shop", (string)manifest["name"]!);
        Assert.Equal([$"/{images[0]}", $"/{images[1]}", $"/{images[1]}"], manifest["icons"]!.AsArray().Select(i => (string)i!["src"]!));

        WebApp.SetIcon(file, Png(192, 2), Png(512, 2));
        Assert.Empty(Images().Intersect(images[..2]));   // another icon has other names: installed apps notice only those
        WebApp.SetIcon(file, Png(192, 2), Png(512, 2));   // the same again keeps its files
        Assert.Equal(3, Images().Length);
        Assert.Throws<ArgumentException>(() => WebApp.SetIcon(file, Png(512, 3), Png(512, 3)));
        Assert.Throws<ArgumentException>(() => WebApp.SetIcon(file, "<svg/>"u8.ToArray(), Png(512, 3)));
    }

    [Fact]
    public void SetIcon_OfAClientWithoutOne_AddsTheLinks_AndAModuleHasNoClient()
    {
        var client = _dir.CreateSubdirectory("Old").CreateSubdirectory("Old.Web").CreateSubdirectory("ClientApp").FullName;
        File.WriteAllText(Path.Combine(client, "index.html"), "<html>\r\n  <head>\r\n    <link href='/favicon.svg' rel='icon'>\r\n  </head>\r\n</html>");
        var file = Path.Combine(_dir.FullName, "Old", "old.notproject");
        Assert.Equal(new WebAppSummary(null, false), WebApp.Of(file));

        WebApp.SetIcon(file, Png(192, 1), Png(512, 1));

        var icon = Path.GetFileName(WebApp.IconFile(file)!);
        Assert.Equal($"<html>\r\n  <head>\r\n    <link rel=\"icon\" type=\"image/png\" href=\"/{icon}\" />\r\n    <link rel=\"apple-touch-icon\" href=\"/{icon}\" />\r\n  </head>\r\n</html>",
            File.ReadAllText(Path.Combine(client, "index.html")));
        var module = Path.Combine(_dir.CreateSubdirectory("Module").FullName, "module.notproject");
        Assert.Null(WebApp.Of(module));
        Assert.Throws<ArgumentException>(() => WebApp.SetIcon(module, Png(192, 1), Png(512, 1)));
    }

    private static Dictionary<string, string> FilesOf(string root)
        => Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), f => Convert.ToHexString(File.ReadAllBytes(f)));

    [Fact]
    public void AndroidApp_IsAddedToAProject_AndRemovedWithoutATrace()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", "Acme.Shop", ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository())));
        var root = Path.GetDirectoryName(file)!;
        var client = Path.Combine(root, "Shop.Web", "ClientApp");
        var before = FilesOf(root);
        Assert.False(ProjectSummary.Open(file).Web!.Android);

        AndroidApp.Add(file, "com.acme.shop");

        Assert.True(ProjectSummary.Open(file).Web!.Android);
        var added = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is not (".jar" or ".png")).Select(File.ReadAllText).ToList();
        Assert.DoesNotContain(added, t => t.Contains("__AppId__") || t.Contains("__Name__") || t.Contains("__Server__") || t.Contains("__Port__"));
        Assert.Contains("applicationId \"com.acme.shop\"", File.ReadAllText(Path.Combine(client, "android", "app", "build.gradle")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Repository(), "Templates", "Android", "ClientApp", "android", "gradle", "wrapper", "gradle-wrapper.jar")),
            File.ReadAllBytes(Path.Combine(client, "android", "gradle", "wrapper", "gradle-wrapper.jar")));
        var package = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(client, "package.json")))!;
        Assert.NotNull(package["dependencies"]!["@capacitor/android"]);
        Assert.NotNull(package["dependencies"]!["@not/ui"]);
        Assert.Equal("tsc -b && vite build", (string)package["scripts"]!["build"]!);
        var settings = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(root, "Shop.Web", "appsettings.json")))!;
        Assert.Equal("com.acme.shop://signin", (string)settings["Not"]!["Security"]!["AppReturnUrls"]![0]!);
        Assert.NotNull(settings["ConnectionStrings"]!["Shop"]);
        var main = File.ReadAllText(Path.Combine(client, "src", "main.tsx"));
        Assert.True(main.IndexOf("import('./android')", StringComparison.Ordinal) is var at && at > main.LastIndexOf("from '", StringComparison.Ordinal)
            && at < main.IndexOf("createRoot(", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => AndroidApp.Add(file, "com.acme.shop"));   // once only

        AndroidApp.Remove(file);

        Assert.Equal(before, FilesOf(root));
        Assert.Throws<ArgumentException>(() => AndroidApp.Remove(file));
    }

    [Fact]
    public void AndroidApp_KeepsWhatIsTheUsersOwn()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", null, ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository()), AndroidAppId: "app.shop"));
        var root = Path.GetDirectoryName(file)!;
        var android = Path.Combine(root, "Shop.Web", "ClientApp", "android");
        Assert.Equal(File.ReadAllBytes(WebApp.LargeIcon(file)!), File.ReadAllBytes(AndroidApp.Icon(Path.GetDirectoryName(android)!)));
        WebApp.SetIcon(file, Png(192, 1), Png(512, 1));
        Assert.Equal(Png(512, 1), File.ReadAllBytes(AndroidApp.Icon(Path.GetDirectoryName(android)!)));

        // The key the app is signed with is never deleted, and nothing else then.
        var key = Path.Combine(android, "app", "release.jks");
        File.WriteAllText(key, "secret");
        var before = FilesOf(root);
        Assert.Contains("release.jks", Assert.Throws<ArgumentException>(() => AndroidApp.Remove(file)).Message);
        Assert.Equal(before, FilesOf(root));
        File.Delete(key);

        // Settings of the project's own stay; those with comments are not written, as the comments would be lost.
        var settings = Path.Combine(root, "Shop.Web", "appsettings.json");
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("\"https://localhost\"", "\"https://localhost\", \"https://partner.example\""));
        AndroidApp.Remove(file);
        Assert.Contains("https://partner.example", File.ReadAllText(settings));
        Assert.DoesNotContain("TokenLogin", File.ReadAllText(settings));
        File.WriteAllText(settings, "// ours\n" + File.ReadAllText(settings));
        before = FilesOf(root);
        Assert.Throws<ArgumentException>(() => AndroidApp.Add(file, "app.shop"));
        Assert.Equal(before, FilesOf(root));
    }

    [Theory]
    [InlineData("shop")]
    [InlineData("Com.Acme")]
    [InlineData("com.acme_shop")]
    [InlineData("com.1shop")]
    public void AndroidApp_NeedsAnIdAndroidTakes(string appId)
    {
        Assert.Throws<ArgumentException>(() => ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", null, ProjectDatabase.Sqlite,
            new FrameworkSource(Path: Repository()), AndroidAppId: appId)));
        Assert.False(Directory.Exists(Path.Combine(_dir.FullName, "Shop")));
    }

    [Theory]
    [InlineData("Customer", "Customer")]
    [InlineData("Customer Order Customer", "Customer_Order")]
    [InlineData("shop.Order-Line", "shopOrderLine")]
    [InlineData("A B C D", "Model")]
    public void UpdateScript_IsNamedAfterTheTablesItChanges(string tables, string name)
        => Assert.Equal(name, SchemaDesign.ScriptName(tables.Split(' ')));

    [Fact]
    public async Task UpdateScripts_OfAProjectWithoutAWebApp_NeedNone()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Crm", "Acme.Crm", ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository()), ProjectKind.Module));

        var script = await SchemaDesign.UpdateAsync(file);

        Assert.Null(script.File);
        Assert.Empty(script.Changes);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SchemaDesign.UpdateAsync(file, asked: true));   // the user hears why
    }

    /// <summary>A git repository with the framework's layers on branch main and on <paramref name="branches"/>.</summary>
    private string FrameworkRepository(params string[] branches)
    {
        var repo = Path.Combine(_dir.FullName, "framework");
        foreach (var file in new[] { "not.notproject" }
                     .Concat(Directory.GetFiles(Path.Combine(Repository(), "Core", "Modules"), "*.yaml", SearchOption.AllDirectories)
                         .Concat(Directory.GetFiles(Path.Combine(Repository(), "Templates"), "*", SearchOption.AllDirectories))
                         .Select(f => Path.GetRelativePath(Repository(), f))))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo, file))!);
            File.Copy(Path.Combine(Repository(), file), Path.Combine(repo, file));
        }
        void Git(params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-c", "user.name=test", "-c", "user.email=test@localhost" }.Concat(args))
                start.ArgumentList.Add(arg);
            using var git = System.Diagnostics.Process.Start(start)!;
            var error = git.StandardError.ReadToEndAsync();   // both at once: a full pipe would block git
            git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            Assert.True(git.ExitCode == 0, $"git {string.Join(' ', args)}: {error.Result}");
        }
        Git("init", "-b", "main");
        Git("add", ".");
        Git("commit", "-m", "framework");
        foreach (var branch in branches)
            Git("branch", branch);
        return repo;
    }

    [Fact]
    public void NewProject_OnAGitRepository_AddsItAsASubmodule()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Fleet", null, ProjectDatabase.PostgreSql,
            new FrameworkSource(Git: FrameworkRepository(), Branch: "main")));

        var root = Path.GetDirectoryName(file)!;
        Assert.True(File.Exists(Path.Combine(root, "lib", "not", "not.notproject")));
        Assert.Contains("[submodule \"lib/not\"]", File.ReadAllText(Path.Combine(root, ".gitmodules")));
        var reference = Assert.Single(NotProjectLoader.Parse(File.ReadAllText(file)).References);
        Assert.Equal(("lib/not", "main"), (reference.Path, reference.Branch));
        Assert.Contains("AddNotPgSql<Fleet.FleetModel>", File.ReadAllText(Path.Combine(root, "Fleet.Web", "Program.cs")));
        Assert.Equal(["System", "Security", "Fleet"], ProjectSummary.Open(file).Layers.Select(l => l.Name));
    }

    [Fact]
    public void Versions_AreTheReleaseBranches_NewestFirst_AndWithExperimentalOnesMainAndTheOthers()
    {
        var repo = FrameworkRepository("release/1.2", "release/1.10", "release/1.0", "feature/x");

        Assert.Equal([("1.10", "release/1.10"), ("1.2", "release/1.2"), ("1.0", "release/1.0")],
            FrameworkVersions.Of(repo, experimental: false).Select(v => (v.Name, v.Branch)));
        Assert.Equal(["1.10", "1.2", "1.0", "main", "feature/x"], FrameworkVersions.Of(repo, experimental: true).Select(v => v.Name));
        Assert.Contains("failed", Assert.Throws<InvalidOperationException>(() => FrameworkVersions.Of(Path.Combine(_dir.FullName, "nope"), true)).Message);
    }

    [Fact]
    public void Versions_OlderThanTheOldestSupported_AreNotOffered()
    {
        var repo = FrameworkRepository("release/1.1", "release/1.2", "release/2.0");

        Assert.Equal(["2.0", "1.2", "main"], FrameworkVersions.Of(repo, experimental: true, oldest: new Version(1, 2)).Select(v => v.Name));
        Assert.Equal((false, true, true), (FrameworkVersions.IsSupported("release/1.1", new Version(1, 2)),
            FrameworkVersions.IsSupported("release/1.2", new Version(1, 2)), FrameworkVersions.IsSupported("main", new Version(9, 0))));
    }

    [Fact]
    public void NewProject_ComesFromTheTemplatesOfItsFrameworkVersion()
    {
        var framework = FrameworkRepository();
        File.AppendAllText(Path.Combine(framework, "Templates", "Application", "__Name__.Web", "Program.cs"), "// made from this version\n");

        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", null, ProjectDatabase.Sqlite, new FrameworkSource(Path: framework)));

        Assert.EndsWith("// made from this version\n", File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "Shop.Web", "Program.cs")));
        Directory.Delete(Path.Combine(framework, "Templates"), recursive: true);
        Assert.Contains("has no templates for a new application", Assert.Throws<ArgumentException>(() =>
            ProjectScaffolder.Create(new NewProject(_dir.FullName, "Old", null, ProjectDatabase.Sqlite, new FrameworkSource(Path: framework)))).Message);
    }

    [Fact]
    public void NewModule_HasItsLayersAndAModelProjectToCheckThem_ButNoHost()
    {
        var file = ProjectScaffolder.Create(new NewProject(_dir.FullName, "Contacts", "Acme.Contacts", ProjectDatabase.Sqlite,
            new FrameworkSource(Path: Repository()), ProjectKind.Module));

        var root = Path.GetDirectoryName(file)!;
        Assert.Equal(["Contacts.Model/Contacts.Model.csproj", "Contacts.Model/contacts.ui.yaml", "Contacts.Model/contacts.yaml"],
            Directory.GetFiles(Path.Combine(root, "Contacts.Model")).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order());
        Assert.False(Directory.Exists(Path.Combine(root, "Contacts.Web")));
        var summary = ProjectSummary.Open(file);
        Assert.Equal("module", summary.Kind);
        Assert.Equal(["System", "Contacts"], summary.Layers.Select(l => l.Name));   // a module builds on System only
        var system = Assert.Single(summary.Modules);
        Assert.Equal(("System", "Not", ReferenceSource.Folder, null, Path.Combine(Repository(), "not.notproject")),
            (system.Name, system.Project, system.Source, system.Via, system.Path));
    }

    [Theory]
    [InlineData("https://github.com/AmIHang/Not.git", "AmIHang")]
    [InlineData("git@github.com:Acme/modules.git", "Acme")]
    public void PackageHost_OfAGitHubRepository_IsItsOwnersPackages(string repository, string owner)
    {
        var host = PackageHost.Of(repository)!;

        Assert.Equal((owner, $"https://nuget.pkg.github.com/{owner}/index.json", "https://npm.pkg.github.com", "@" + owner.ToLowerInvariant()),
            (host.Owner, host.NuGetFeed, host.NpmRegistry, host.NpmScope));
    }

    [Fact]
    public void PackageHost_OfAnotherHost_IsNotKnownYet()
        => Assert.Null(PackageHost.Of("https://gitea.example.com/acme/not.git"));

    [Theory]
    [InlineData("shop", null, "starts with a capital letter")]
    [InlineData("Shop", "Acme..Shop", "'Acme..Shop' is no namespace")]
    public void NewProject_NeedsAValidName(string name, string? ns, string error)
        => Assert.Contains(error, Assert.Throws<ArgumentException>(() =>
            ProjectScaffolder.Create(new NewProject(_dir.FullName, name, ns, ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository())))).Message);

    [Fact]
    public void NewProject_NeverWritesIntoAFolderThatIsNotEmpty()
    {
        Directory.CreateDirectory(Path.Combine(_dir.FullName, "Shop"));
        File.WriteAllText(Path.Combine(_dir.FullName, "Shop", "mine.txt"), "keep me");

        Assert.Contains("exists and is not empty", Assert.Throws<ArgumentException>(() =>
            ProjectScaffolder.Create(new NewProject(_dir.FullName, "Shop", null, ProjectDatabase.Sqlite, new FrameworkSource(Path: Repository())))).Message);
        Assert.Equal(["mine.txt"], Directory.GetFiles(Path.Combine(_dir.FullName, "Shop")).Select(Path.GetFileName));
    }
}
