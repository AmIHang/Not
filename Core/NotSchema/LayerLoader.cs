using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Schema;

public static class LayerLoader
{
    // Unknown keys throw (YamlDotNet default), so typos in model files fail loudly.
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    public static LayerDefinition Parse(string yaml)
        => Deserializer.Deserialize<LayerDefinition?>(yaml)
           ?? throw new ModelDefinitionException("Model file is empty.");

    public static LayerDefinition Load(string path) => Parse(File.ReadAllText(path));
}

public class ModelDefinitionException(string message) : Exception(message);
