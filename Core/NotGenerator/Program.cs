using Not.Generator;
using Not.Schema;

if (args is not ["--project", var project, var output] && args.Length < 3)
{
    Console.Error.WriteLine("usage: NotGenerator --project <.notproject file> <output .cs file>");
    Console.Error.WriteLine("       NotGenerator <top layer> <output .cs file> <layer .yaml file>... [--ui <ui .yaml file>...] [--workflows <workflow .yaml file>...] [--rules <rule .yaml file>...] [--events <event .yaml file>...]");
    Console.Error.WriteLine("       UI, workflow, rule and then event files are loaded in the given order; each overlays the ones before it.");
    return 1;
}

try
{
    MergedModel model;
    string target;
    if (args is ["--project", var file, var to])
    {
        model = NotProjectLoader.Resolve(file).Merge();
        target = to;
    }
    else
    {
        var files = args[2..].ToList();
        List<string> After(string option)
        {
            var start = files.IndexOf(option);
            if (start < 0) return [];
            var end = files.FindIndex(start + 1, f => f.StartsWith("--", StringComparison.Ordinal));
            return files[(start + 1)..(end < 0 ? files.Count : end)];
        }
        var firstOption = files.FindIndex(f => f.StartsWith("--", StringComparison.Ordinal));
        var layers = firstOption < 0 ? files : files[..firstOption];
        var ui = After("--ui").Select(LayerLoader.LoadUi).Concat(After("--workflows").Select(LayerLoader.LoadWorkflows))
            .Concat(After("--rules").Select(LayerLoader.LoadRules)).Concat(After("--events").Select(LayerLoader.LoadEvents));
        model = ModelMerger.Merge(layers.Select(LayerLoader.Load), args[0], ui);
        target = args[1];
    }
    // Written only when it changed, so a build that runs the generator every time compiles again only then.
    var source = CSharpGenerator.Generate(model);
    if (!File.Exists(target) || File.ReadAllText(target) != source)
        File.WriteAllText(target, source);
    return 0;
}
catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
