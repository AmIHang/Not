using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Schema;

/// <summary>
/// Where the designer draws a layer's classes: per package (namespace) its sheets, each with the classes on it and
/// their places. A class belongs to one package but may be on several sheets, also on sheets of other packages and
/// layers, to show its references. Only the designer reads and writes these files.
/// </summary>
public class SheetsDefinition
{
    public Dictionary<string, SheetsPackage> Packages { get; set; } = [];

    private static readonly IDeserializer Deserializer = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();

    private static readonly ISerializer Serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitEmptyCollections).Build();

    public static SheetsDefinition Parse(string yaml) => Deserializer.Deserialize<SheetsDefinition?>(yaml) ?? new SheetsDefinition();

    /// <summary>The file's text: the comment lines it starts with, then the sheets (places as { x, y }).</summary>
    public static string Write(SheetsDefinition sheets, string? header)
    {
        var text = Serializer.Serialize(sheets).ReplaceLineEndings("\n");
        // One line per place.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(\S[^\n]*):\n +x: (-?\d+)\n +y: (-?\d+)$", "$1$2: { x: $3, y: $4 }",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        return (header ?? "") + text;
    }
}

public class SheetsPackage
{
    public List<SheetDefinition> Sheets { get; set; } = [];
}

public class SheetDefinition
{
    public string Name { get; set; } = "";
    /// <summary>The classes on the sheet, by name: plain for those of the package, else full; the place of each.</summary>
    public Dictionary<string, SheetPlace> Classes { get; set; } = [];
}

public class SheetPlace
{
    public int X { get; set; }
    public int Y { get; set; }
}
