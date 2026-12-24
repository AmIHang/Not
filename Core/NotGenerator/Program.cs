using Not.Generator;
using Not.Schema;

if (args.Length < 3)
{
    Console.Error.WriteLine("usage: NotGenerator <top layer> <output .cs file> <layer .yaml file>...");
    return 1;
}

try
{
    var model = ModelMerger.Merge(args[2..].Select(LayerLoader.Load), args[0]);
    File.WriteAllText(args[1], CSharpGenerator.Generate(model));
    return 0;
}
catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
