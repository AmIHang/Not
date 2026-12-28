using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Not.Schema;

/// <summary>
/// Where the designer draws a layer's classes: per package (namespace) its sheets, each with the classes on it and
/// their places. A class belongs to one package but may be on several sheets, also on sheets of other packages and
/// layers, to show its references. Where an association's line meets a class can be set, too, and a sheet may have
/// comments. Only the designer reads and writes these files.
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

    /// <summary>The file's text: the comment lines it starts with, then the sheets (places as { x, y, width, height }, an association's ends and a comment on one line).</summary>
    public static string Write(SheetsDefinition sheets, string? header)
    {
        var text = Serializer.Serialize(sheets).ReplaceLineEndings("\n");
        // One line per place.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(\S[^\n]*):\n +x: (-?\d+)\n +y: (-?\d+)(?:\n +width: (\d+))?(?:\n +height: (\d+))?$",
            m => $"{m.Groups[1]}{m.Groups[2]}: {{ x: {m.Groups[3]}, y: {m.Groups[4]}{Size(m.Groups[5], m.Groups[6])} }}",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        // One line per association: its ends as { side, at }.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(source|target):\n +side: (\w+)\n +at: (-?\d+)$", "$1$2: { side: $3, at: $4 }",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)(\S[^\n]*):\n +((?:source|target): \{[^\n]*\})(?:\n +(target: \{[^\n]*\}))?$",
            m => $"{m.Groups[1]}{m.Groups[2]}: {{ {m.Groups[3]}{(m.Groups[4].Success ? $", {m.Groups[4]}" : "")} }}",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        // One line per comment: its text is always in quotes, line breaks escaped.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^( +)- x: (-?\d+)\n +y: (-?\d+)(?:\n +width: (\d+))?(?:\n +height: (\d+))?\n +text: ("".*"")$",
            m => $"{m.Groups[1]}- {{ x: {m.Groups[2]}, y: {m.Groups[3]}{Size(m.Groups[4], m.Groups[5])}, text: {m.Groups[6]} }}",
            System.Text.RegularExpressions.RegexOptions.Multiline);
        return (header ?? "") + text;

        static string Size(System.Text.RegularExpressions.Group width, System.Text.RegularExpressions.Group height)
            => (width.Success ? $", width: {width}" : "") + (height.Success ? $", height: {height}" : "");
    }
}

public class SheetsPackage
{
    public List<SheetDefinition> Sheets { get; set; } = [];
}

public class SheetDefinition
{
    public string Name { get; set; } = "";
    /// <summary>The classes on the sheet, by name: plain for those of the package, else full; the place and size of each.</summary>
    public Dictionary<string, SheetPlace> Classes { get; set; } = [];
    /// <summary>The associations whose ends were moved, by id: plain for those of the sheet's layer, else after the layer's name (Base.3).</summary>
    public Dictionary<string, SheetAssociation> Associations { get; set; } = [];
    /// <summary>The comments on the sheet: text for its readers, without a meaning for the model.</summary>
    public List<SheetComment> Comments { get; set; } = [];
}

/// <summary>A text on a sheet, and its place and size.</summary>
public class SheetComment
{
    public int X { get; set; }
    public int Y { get; set; }
    /// <summary>How wide it is; not given: the designer's default.</summary>
    public int? Width { get; set; }
    /// <summary>How high it is at least; not given: as high as its text.</summary>
    public int? Height { get; set; }
    [YamlMember(ScalarStyle = ScalarStyle.DoubleQuoted)]
    public string Text { get; set; } = "";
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
    /// <summary>How wide the box is; not given: the designer's default.</summary>
    public int? Width { get; set; }
    /// <summary>How high the box is at least; not given: as high as what is in it.</summary>
    public int? Height { get; set; }
}
