using Not.Generator;
using Not.Schema;

if (args.Length < 3)
{
    Console.Error.WriteLine("usage: NotGenerator <top layer> <output .cs file> <layer .yaml file>... [--ui <ui .yaml file>...] [--workflows <workflow .yaml file>...] [--rules <rule .yaml file>...] [--events <event .yaml file>...]");
    Console.Error.WriteLine("       UI, workflow, rule and then event files are loaded in the given order; each overlays the ones before it.");
    return 1;
}

try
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
    var model = ModelMerger.Merge(layers.Select(LayerLoader.Load), args[0], ui);
    File.WriteAllText(args[1], CSharpGenerator.Generate(model));
    return 0;
}
catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
