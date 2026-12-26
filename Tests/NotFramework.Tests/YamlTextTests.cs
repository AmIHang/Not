using Not.Designer;
using YamlDotNet.RepresentationModel;
using Xunit;

namespace Not.Core.Tests;

/// <summary>The designer changes YAML files in place: only what a change is about, everything else stays, comments too.</summary>
public sealed class YamlTextTests
{
    private const string Model = """
        # The Shop layer.
        name: Shop
        namespace: Acme.Shop
        classes:
          # Orders of a customer.
          - cid: 1
            name: Order
            properties:
              - { id: 1, name: Number, type: string }   # shown everywhere
              # When it was placed.
              - { id: 2, name: Placed, type: dateTime }
          - cid: 2
            name: Line
            properties: []
        """;

    private static YamlMappingNode Class(YamlMappingNode root, int index) => (YamlMappingNode)YamlText.Items(root, "classes")[index];

    private static string Apply(string text, string newLine, Action<YamlText> change)
    {
        var yaml = new YamlText(text.ReplaceLineEndings(newLine));
        change(yaml);
        Assert.Equal(newLine == "\r\n", yaml.Result.Contains("\r\n"));   // in its line breaks
        return yaml.Result.ReplaceLineEndings("\n");
    }

    public static TheoryData<string> NewLines => ["\n", "\r\n"];

    [Theory]
    [MemberData(nameof(NewLines))]
    public void AValue_IsSetAddedAndRemoved_WhereItIs(string newLine)
    {
        var text = Apply(Model, newLine, y =>
        {
            y.Set(r => Class(r, 0), "name", "Purchase");
            y.Set(r => Class(r, 0), "base", "Document", "properties");
            y.Set(r => Class(r, 1), "table", "Lines");
            y.Set(r => r, "namespace", null);
        });

        Assert.Equal("""
            # The Shop layer.
            name: Shop
            classes:
              # Orders of a customer.
              - cid: 1
                name: Purchase
                base: Document
                properties:
                  - { id: 1, name: Number, type: string }   # shown everywhere
                  # When it was placed.
                  - { id: 2, name: Placed, type: dateTime }
              - cid: 2
                name: Line
                properties: []
                table: Lines

            """, text);
    }

    [Theory]
    [MemberData(nameof(NewLines))]
    public void Items_AreInsertedRemovedAndMoved_WithTheirComments(string newLine)
    {
        var text = Apply(Model, newLine, y =>
        {
            y.Move(r => Class(r, 0), "properties", 1, 0);
            y.Insert(r => Class(r, 1), "properties", 0, YamlText.Flow(("id", 1), ("name", "Amount"), ("type", "int")), block: true);
            y.Insert(r => r, "classes", 2, "cid: 3\nname: Customer\nproperties: []");
            y.RemoveAt(r => Class(r, 0), "properties", 1);
        });

        Assert.Equal("""
            # The Shop layer.
            name: Shop
            namespace: Acme.Shop
            classes:
              # Orders of a customer.
              - cid: 1
                name: Order
                properties:
                  # When it was placed.
                  - { id: 2, name: Placed, type: dateTime }
              - cid: 2
                name: Line
                properties:
                  - { id: 1, name: Amount, type: int }
              - cid: 3
                name: Customer
                properties: []

            """, text);
    }

    [Fact]
    public void FlowNodes_AreWrittenAnewFromTheirParts()
    {
        var text = Apply("name: Shop\ndependsOn: [Security]\nclasses:\n  - cid: 1\n    name: A\n    properties:\n      - { id: 1, name: X, type: string, maxLength: 20 }\n", "\n", y =>
        {
            y.Insert(r => r, "dependsOn", 1, "Contacts");
            y.Set(r => (YamlMappingNode)YamlText.Items(Class(r, 0), "properties")[0], "maxLength", null);
            y.Set(r => (YamlMappingNode)YamlText.Items(Class(r, 0), "properties")[0], "required", "true", "maxLength");
            y.RemoveAt(r => Class(r, 0), "properties", 0);
        });

        Assert.Equal("name: Shop\ndependsOn: [Security, Contacts]\nclasses:\n  - cid: 1\n    name: A\n    properties: []\n", text);
    }

    [Theory]
    [InlineData("Name", "Name")]
    [InlineData("true", "\"true\"")]
    [InlineData("a: b", "\"a: b\"")]
    [InlineData("Not.Core.Model.IKnown", "Not.Core.Model.IKnown")]
    public void Scalars_ArePlainWhereTheyReadTheSame(string value, string yaml) => Assert.Equal(yaml, YamlText.Scalar(value));
}
