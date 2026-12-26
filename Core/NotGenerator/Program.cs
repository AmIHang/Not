using Not.Generator;
using Not.Schema;

if (args.Length < 3)
{
    Console.Error.WriteLine("usage: NotGenerator --project <.notproject file> <output .cs file> [--modules <file>] [--code <file>] [--packages <.props file>]");
    Console.Error.WriteLine("       NotGenerator --pack <.notproject file> <output folder> [--modules <file>]");
    Console.Error.WriteLine("       NotGenerator <top layer> <output .cs file> <layer .yaml file>... [--ui <ui .yaml file>...] [--workflows <workflow .yaml file>...] [--rules <rule .yaml file>...] [--events <event .yaml file>...]");
    Console.Error.WriteLine("--modules: a file with the project files of the restored packages, one per line (NotModule items).");
    Console.Error.WriteLine("--code: where to write the C# files of the layers of other projects, one per line, for the build to compile.");
    Console.Error.WriteLine("--packages: the .props file with the package references the project file names; written anew when it is not up to date.");
    return 1;
}

List<string> After(string option, bool many = true)
{
    var start = Array.IndexOf(args, option);
    if (start < 0) return [];
    var end = Array.FindIndex(args, start + 1, a => a.StartsWith("--", StringComparison.Ordinal));
    var values = args[(start + 1)..(end < 0 ? args.Length : end)];
    return many ? [.. values] : [.. values.Take(1)];
}
string? Option(string option) => After(option, many: false).FirstOrDefault();
IEnumerable<string> Lines(string? file) => file == null || !File.Exists(file) ? [] : File.ReadAllLines(file).Where(l => l.Trim() != "");

try
{
    var modules = Lines(Option("--modules")).ToList();
    if (args[0] == "--pack")
    {
        Console.WriteLine(NotPackager.Pack(args[1], args[2], modules, Framework.Unpackaged()));
        return 0;
    }

    MergedModel model;
    string target;
    if (args[0] == "--project")
    {
        // The package references first: without them restored, the packages the project needs are not there to read.
        var definition = NotProjectLoader.Parse(File.ReadAllText(args[1]));
        if (Option("--packages") is { } props && PackageReferences.Update(definition, props))
        {
            Console.Error.WriteLine($"The package references of {definition.Name} changed ({Path.GetFileName(props)} is written anew): build again, which restores them.");
            return 2;
        }
        var project = NotProjectLoader.Resolve(args[1], modules);
        if (Option("--code") is { } code)
            Write(code, string.Join('\n', project.ReferencedCodeFiles));
        model = project.Merge();
        target = args[2];
    }
    else
    {
        var files = args[2..].ToList();
        var firstOption = files.FindIndex(f => f.StartsWith("--", StringComparison.Ordinal));
        var layers = firstOption < 0 ? files : files[..firstOption];
        var ui = After("--ui").Select(LayerLoader.LoadUi).Concat(After("--workflows").Select(LayerLoader.LoadWorkflows))
            .Concat(After("--rules").Select(LayerLoader.LoadRules)).Concat(After("--events").Select(LayerLoader.LoadEvents));
        model = ModelMerger.Merge(layers.Select(LayerLoader.Load), args[0], ui);
        target = args[1];
    }
    Write(target, CSharpGenerator.Generate(model));
    return 0;
}
catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

// Written only when it changed, so a build that runs the generator every time compiles again only then.
static void Write(string file, string text)
{
    if (!File.Exists(file) || File.ReadAllText(file) != text)
        File.WriteAllText(file, text);
}

/// <summary>The framework this generator is part of (the folder with not.notproject above it).</summary>
internal static class Framework
{
    /// <summary>Projects that are no packages yet, so packages refer to them without a package dependency: the framework.</summary>
    // shortcut: until the framework itself comes as packages; then every reference becomes a dependency.
    public static IReadOnlySet<Guid> Unpackaged()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Path.Combine(dir.FullName, "not" + NotProjectLoader.Extension) is var file && File.Exists(file))
                return NotProjectLoader.Parse(File.ReadAllText(file)).Id is { } id ? new HashSet<Guid> { id } : new HashSet<Guid>();
        return new HashSet<Guid>();
    }
}
