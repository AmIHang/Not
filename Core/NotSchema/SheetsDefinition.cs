using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Schema;

/// <summary>
/// Where the designer draws a layer's classes: per package (namespace) its sheets, each with the classes on it and
/// their places. A class belongs to one package but may be on several sheets, also on sheets of other packages and
/// layers, to show its references. Where an association's line meets a class can be set, too. Only the designer reads
/// and writes these files.
/// </summary>
public class SheetsDefinition
{
    public Dictionary<string, SheetsPackage> Packages { get; set; } = [];

    private static readonly IDeserializer Deserializer = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithEnumNamingConvention(CamelCaseNamingConvention.Instance).Build();

    private static readonly ISerializer Serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithEnumNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitEmptyCollections | DefaultValuesHandling.OmitNull).Build();

    public static SheetsDefinition Parse(string yaml) => Deserializer.Deserialize<SheetsDefinition?>(yaml) ?? new SheetsDefinition();

    /// <summary>The file's text: the comment lines it starts with, then the sheets (places as { x, y }, an association's ends on one line).</summary>
    public static string Write(SheetsDefinition sheets, string? header)
    {
        var text = Serializer.Serialize(sheets).ReplaceLineEndings("\n");
        // One line per place.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(\S[^\n]*):\n +x: (-?\d+)\n +y: (-?\d+)$", "$1$2: { x: $3, y: $4 }",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        // One line per association: its ends as { side, at }.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(source|target):\n +side: (\w+)\n +at: (-?\d+)$", "$1$2: { side: $3, at: $4 }",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(\S[^\n]*):\n +((?:source|target): \{[^\n]*\})(?:\n +(target: \{[^\n]*\}))?$",
            m => $"{m.Groups[1]}{m.Groups[2]}: {{ {m.Groups[3]}{(m.Groups[4].Success ? $", {m.Groups[4]}" : "")} }}",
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
    /// <summary>The associations whose ends were moved, by id: plain for those of the sheet's layer, else after the layer's name (Base.3).</summary>
    public Dictionary<string, SheetAssociation> Associations { get; set; } = [];
}

/// <summary>Where an association's line meets its two classes; an end not given is placed by the designer.</summary>
public class SheetAssociation
{
    public SheetEnd? Source { get; set; }
    public SheetEnd? Target { get; set; }
}

public class SheetEnd
{
    public SheetSide Side { get; set; }
    /// <summary>How far along the side: from the top on the left and right, from the left on the top and bottom.</summary>
    public int At { get; set; }
}

public enum SheetSide { Left, Right, Top, Bottom }

public class SheetPlace
{
    public int X { get; set; }
    public int Y { get; set; }
}
