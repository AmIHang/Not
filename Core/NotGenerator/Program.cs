using Not.Generator;
using Not.Schema;

if (args.Length < 3)
{
    Console.Error.WriteLine("usage: NotGenerator <top layer> <output .cs file> <layer .yaml file>... [--ui <ui .yaml file>...]");
    Console.Error.WriteLine("       UI files are loaded in the given order; each overlays the ones before it.");
    return 1;
}

try
{
    var files = args[2..].ToList();
    var split = files.IndexOf("--ui");
    var layers = split < 0 ? files : files[..split];
    var ui = split < 0 ? [] : files[(split + 1)..];
    var model = ModelMerger.Merge(layers.Select(LayerLoader.Load), args[0], ui.Select(LayerLoader.LoadUi));
    File.WriteAllText(args[1], CSharpGenerator.Generate(model));
    return 0;
}
catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
