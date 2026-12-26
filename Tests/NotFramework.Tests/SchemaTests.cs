using Not.Schema;
using Xunit;
using YamlDotNet.Core;

namespace Not.Core.Tests;

public class SchemaTests
{
    private const string BaseYaml = """
        # base layer
        name: Base
        namespace: Not.Base
        cidPrefix: 1
        classes:
          - cid: 100
            name: Contact
            properties:
              - { id: 1, name: Name, type: string, required: true, maxLength: 80 }
          - cid: 101
            name: Order
            mapping: TPH
            properties:
              - { id: 1, name: Amount, type: decimal, precision: 18, scale: 2 }
          - cid: 102
            name: CustomerOrder
            base: Order
        """;

    private const string ProductYaml = """
        name: Product
        namespace: Not.Product
        cidPrefix: 2
        dependsOn: [Base]
        classes:
          - cid: 200
            name: Vehicle
            namespace: Not.Product.Assets
            properties:
              - { id: 1, name: VehicleNo, type: string }
              - { id: 2, name: Title, type: localizedString }
        extensions:
          - class: Order
            properties:
              - { id: 1, name: TrackNumber, type: int }   # same id as Order.Amount, but other layer
        associations:
          - id: 1
            source: { class: Vehicle, property: Owner, multiplicity: "0..1" }
            target: { class: Contact, property: Vehicles, multiplicity: "*" }
        """;

    private static LayerDefinition Base => LayerLoader.Parse(BaseYaml);
    private static LayerDefinition Product => LayerLoader.Parse(ProductYaml);

    private static string MergeError(params string[] yamls)
    {
        var layers = yamls.Select(LayerLoader.Parse).ToList();
        return Assert.Throws<ModelDefinitionException>(() => ModelMerger.Merge(layers, layers[^1].Name)).Message;
    }

    // ── Loader ────────────────────────────────────────────────────────────────

    [Fact]
    public void Parse_ReadsAllFields()
    {
        var layer = Product;

        Assert.Equal("Product", layer.Name);
        Assert.Equal(["Base"], layer.DependsOn);
        var vehicle = Assert.Single(layer.Classes);
        Assert.Equal(200, vehicle.Cid);
        Assert.Equal("Not.Product.Assets", vehicle.Namespace);
        Assert.Null(vehicle.Mapping);
        Assert.Equal(PropertyType.LocalizedString, vehicle.Properties[1].Type);
        Assert.Equal("Order", Assert.Single(layer.Extensions).Class);
        var association = Assert.Single(layer.Associations);
        Assert.Equal("Contact", association.Target.Class);
        Assert.Equal("*", association.Target.Multiplicity);

        var amount = Base.Classes[1].Properties[0];
        Assert.Equal((18, 2), (amount.Precision, amount.Scale));
        Assert.Equal(80, Base.Classes[0].Properties[0].MaxLength);
        Assert.True(Base.Classes[0].Properties[0].Required);
    }

    [Fact]
    public void Parse_RejectsUnknownKeys()
    {
        Assert.ThrowsAny<YamlException>(() => LayerLoader.Parse("name: X\nclases: []"));
    }

    [Fact]
    public void Parse_RejectsEmptyFile()
    {
        Assert.Throws<ModelDefinitionException>(() => LayerLoader.Parse("# only a comment"));
    }

    // ── Merge ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Merge_TopLayerContainsLowerLayersInDependencyOrder()
    {
        var model = ModelMerger.Merge([Product, Base], "Product");

        Assert.Equal(["Base", "Product"], model.Layers);
        Assert.Equal(["Contact", "Order", "CustomerOrder", "Vehicle"], model.Classes.Select(c => c.Name));
        Assert.Equal("Not.Base", model.GetClass("Contact").Namespace);
        Assert.Equal("Not.Product.Assets", model.GetClass("Vehicle").Namespace);
    }

    [Fact]
    public void Merge_LowerLayerAloneDoesNotSeeHigherLayer()
    {
        var model = ModelMerger.Merge([Product, Base], "Base");

        Assert.Equal(["Base"], model.Layers);
        Assert.Single(model.GetClass("Order").Properties);
        Assert.Empty(model.Associations);
    }

    [Fact]
    public void Merge_ExtensionAddsPropertyToLowerClassWithItsLayer()
    {
        var order = ModelMerger.Merge([Base, Product], "Product").GetClass("Order");

        Assert.Equal("Base", order.Layer);
        Assert.Equal(
            [("Base", 1, "Amount"), ("Product", 1, "TrackNumber")],
            order.Properties.Select(p => (p.Layer, p.Definition.Id, p.Definition.Name)));
    }

    [Fact]
    public void Merge_AssociationToLowerClass()
    {
        var association = Assert.Single(ModelMerger.Merge([Base, Product], "Product").Associations);

        Assert.Equal("Product", association.Layer);
        Assert.Equal(new ModelAssociationEnd("Not.Product.Assets.Vehicle", "Owner", Multiplicity.ZeroOrOne), association.Source);
        Assert.Equal(new ModelAssociationEnd("Not.Base.Contact", "Vehicles", Multiplicity.Many), association.Target);
    }

    [Fact]
    public void Merge_TransitiveDependenciesAreIncludedOnce()
    {
        var customer = LayerLoader.Parse("name: Customer\ndependsOn: [Product, Base]");

        var model = ModelMerger.Merge([customer, Product, Base], "Customer");

        Assert.Equal(["Base", "Product", "Customer"], model.Layers);
    }

    // ── Merge errors ──────────────────────────────────────────────────────────

    [Fact]
    public void Merge_MissingLayer()
        => Assert.Contains("'Base' is not available", MergeError(ProductYaml));

    [Fact]
    public void Merge_LayerCycle()
        => Assert.Contains("depends on itself", MergeError("name: A\ndependsOn: [B]", "name: B\ndependsOn: [A]"));

    [Fact]
    public void Merge_LayerSplitOverFiles_IsCombined()
    {
        var model = LayerLoader.Parse("name: A\nnamespace: N\ncidPrefix: 9\nclasses: [{ cid: 1, name: X }]");
        var more = LayerLoader.Parse("name: A\nclasses: [{ cid: 2, name: Y }]");

        var merged = ModelMerger.Merge([model, more], "A");

        Assert.Equal(("N", "N"), (merged.GetClass("X").Namespace, merged.GetClass("Y").Namespace));
    }

    [Fact]
    public void Merge_LayerFilesWithDifferentNamespaces()
        => Assert.Contains("different namespaces", MergeError("name: A\nnamespace: N1", "name: A\nnamespace: N2"));

    [Fact]
    public void Merge_FullCidCombinesLayerPrefixAndLocalCid()
    {
        var model = ModelMerger.Merge([Base, Product], "Product");

        Assert.Equal((1 << 16) | 100, model.GetClass("Contact").Cid);
        Assert.Equal((2 << 16) | 200, model.GetClass("Vehicle").Cid);
    }

    [Fact]
    public void Merge_SameLocalCidInDifferentLayersIsFine()
        => Assert.Equal((3 << 16) | 100,
            ModelMerger.Merge([Base, LayerLoader.Parse("name: P\ndependsOn: [Base]\ncidPrefix: 3\nclasses: [{ cid: 100, name: Truck }]")], "P")
                .GetClass("Truck").Cid);

    [Fact]
    public void Merge_DuplicateCidInLayer()
        => Assert.Contains("Cid 1 of 'Y' is already used by 'X'",
            MergeError("name: A\ncidPrefix: 9\nclasses: [{ cid: 1, name: X }, { cid: 1, name: Y }]"));

    [Fact]
    public void Merge_DuplicateCidPrefix()
        => Assert.Contains("Layer 'P' uses cidPrefix 1, which is already used by layer 'Base'",
            MergeError(BaseYaml, "name: P\ndependsOn: [Base]\ncidPrefix: 1\nclasses: [{ cid: 5, name: Truck }]"));

    [Fact]
    public void Merge_MissingCidPrefix()
        => Assert.Contains("Layer 'A' declares types and needs a cidPrefix", MergeError("name: A\nclasses: [{ cid: 1, name: X }]"));

    [Fact]
    public void Merge_CidPrefixOutOfRange()
        => Assert.Contains("needs a cidPrefix between 1 and 32767",
            MergeError("name: A\ncidPrefix: 32768\nclasses: [{ cid: 1, name: X }]"));

    [Fact]
    public void Merge_LayerWithoutTypesNeedsNoCidPrefix()
        => ModelMerger.Merge([Base, LayerLoader.Parse("name: P\ndependsOn: [Base]\nextensions: [{ class: Order, properties: [{ id: 1, name: X, type: int }] }]")], "P");

    [Fact]
    public void Merge_DuplicateClassName()
        => Assert.Contains("'Not.Base.Contact' is defined twice",
            MergeError(BaseYaml, "name: P\nnamespace: Not.Base\ndependsOn: [Base]\ncidPrefix: 3\nclasses: [{ cid: 300, name: Contact }]"));

    // ── Namespaces ────────────────────────────────────────────────────────────

    private const string OtherContactYaml = "name: P\nnamespace: Not.Other\ndependsOn: [Base]\ncidPrefix: 3\nclasses: [{ cid: 300, name: Contact }]";

    [Fact]
    public void Merge_SameNameInAnotherNamespace_IsAnotherClass()
    {
        var model = ModelMerger.Merge([Base, LayerLoader.Parse(OtherContactYaml)], "P");

        Assert.Equal(("BaseContact", "OtherContact"), (model.GetClass("Not.Base.Contact").TableName, model.GetClass("Not.Other.Contact").TableName));
        Assert.Contains("which is ambiguous (Not.Base.Contact, Not.Other.Contact); use the full name",
            Assert.Throws<ModelDefinitionException>(() => model.GetClass("Contact")).Message);
    }

    [Fact]
    public void Merge_AmbiguousReference_NeedsTheFullName()
    {
        const string Plain = "name: C\ndependsOn: [P]\nextensions: [{ class: Contact, properties: [{ id: 1, name: X, type: int }] }]";
        Assert.Contains("extends class 'Contact', which is ambiguous", MergeError(BaseYaml, OtherContactYaml, Plain));

        var model = ModelMerger.Merge([Base, LayerLoader.Parse(OtherContactYaml), LayerLoader.Parse(Plain.Replace("class: Contact", "class: Not.Other.Contact"))], "C");
        Assert.Equal("X", Assert.Single(model.GetClass("Not.Other.Contact").Properties).Definition.Name);
    }

    [Fact]
    public void Merge_HigherLayerWithTheSameName_LeavesLowerReferencesAlone()
    {
        // CustomerOrder (Base) says "base: Order"; a higher layer adding another Order must not make that ambiguous.
        var model = ModelMerger.Merge([Base, LayerLoader.Parse("name: P\nnamespace: Not.Other\ndependsOn: [Base]\ncidPrefix: 3\nclasses: [{ cid: 1, name: Order }]")], "P");

        Assert.Equal("Not.Base.Order", model.GetClass("Not.Base.CustomerOrder").Base);
    }

    [Fact]
    public void Merge_TableNamesMustBeDistinct()
    {
        Assert.Contains("'A.Org.Person' and 'B.Org.Person' would both use table 'OrgPerson'",
            MergeError("name: A\nnamespace: A.Org\ncidPrefix: 1\nclasses: [{ cid: 1, name: Person }]",
                "name: B\nnamespace: B.Org\ncidPrefix: 2\ndependsOn: [A]\nclasses: [{ cid: 1, name: Person }]"));
        Assert.Contains("would both use table 'People'",
            MergeError("name: A\nnamespace: A.Org\ncidPrefix: 1\nclasses: [{ cid: 1, name: Person, table: People }, { cid: 2, name: Group, table: People }]"));
    }

    [Fact]
    public void Merge_TableNameCanBeSet()
        => Assert.Equal("People", ModelMerger.Merge([LayerLoader.Parse("name: A\nnamespace: A.Org\ncidPrefix: 1\nclasses: [{ cid: 1, name: Person, table: People }]")], "A")
            .GetClass("Person").TableName);

    [Fact]
    public void Merge_MissingCid()
        => Assert.Contains("'X' needs a cid between 1 and 65535", MergeError("name: A\ncidPrefix: 9\nclasses: [{ name: X }]"));

    [Fact]
    public void Merge_CidOutOfRange()
        => Assert.Contains("'X' needs a cid between 1 and 65535", MergeError("name: A\ncidPrefix: 9\nclasses: [{ cid: 65536, name: X }]"));

    [Fact]
    public void Merge_ExtensionRedeclaresPropertyWithOtherType()
        => Assert.Contains("'Order': property 'Amount' is declared again with a different definition",
            MergeError(BaseYaml, "name: P\ndependsOn: [Base]\nextensions: [{ class: Order, properties: [{ id: 5, name: Amount, type: int }] }]"));

    [Fact]
    public void Merge_RedeclaredNonTextPropertyWithOtherMaxLength()
        => Assert.Contains("declared again with a different definition",
            MergeError(BaseYaml, "name: P\ndependsOn: [Base]\nextensions: [{ class: Order, properties: [{ id: 5, name: Amount, type: decimal, precision: 18, scale: 2, maxLength: 3 }] }]"));

    // ── Redeclared properties and interfaces ──────────────────────────────────

    private const string ExtendingYaml = """
        name: P
        cidPrefix: 3
        dependsOn: [Base]
        interfaces:
          - cid: 300
            name: IGeoLocated
            properties:
              - { id: 1, name: Latitude, type: double }
              - { id: 2, name: Name, type: string, required: true, maxLength: 120 }
        extensions:
          - class: Contact
            interfaces: [IGeoLocated]
          - class: Order
            properties:
              - { id: 1, name: Amount, type: decimal, precision: 18, scale: 2 }   # exact duplicate
        classes:
          - cid: 301
            name: Station
            interfaces: [IGeoLocated]
        """;

    private static MergedModel Extended => ModelMerger.Merge([Base, LayerLoader.Parse(ExtendingYaml)], "P");

    [Fact]
    public void Merge_InterfaceAddsPropertiesToLowerClass()
    {
        var contact = Extended.GetClass("Contact");

        Assert.Equal(["IGeoLocated"], contact.Interfaces);
        Assert.Contains(contact.Properties, p => p is { Layer: "P", Interface: "IGeoLocated", Definition.Name: "Latitude" });
        Assert.Equal(["Latitude", "Name"], Extended.GetClass("Station").Properties.Select(p => p.Definition.Name));
        Assert.Equal("IGeoLocated", Assert.Single(Extended.Interfaces).Definition.Name);
    }

    [Fact]
    public void Merge_RedeclaredTextPropertyKeepsIdentityAndTakesLongerMaxLength()
    {
        var name = Assert.Single(Extended.GetClass("Contact").Properties, p => p.Definition.Name == "Name");

        Assert.Equal(("Base", null, 1), (name.Layer, name.Interface, name.Definition.Id));
        Assert.Equal(120, name.Definition.MaxLength);
        Assert.Equal(80, Base.Classes[0].Properties[0].MaxLength); // input definitions stay untouched
    }

    [Fact]
    public void Merge_ExactDuplicateIsDropped()
        => Assert.Equal(["Amount"], Extended.GetClass("Order").Properties.Select(p => p.Definition.Name));

    [Fact]
    public void Merge_PropertyRedeclaredInDerivedClassIsMergedIntoBase()
    {
        var model = ModelMerger.Merge([LayerLoader.Parse("""
            name: A
            cidPrefix: 9
            classes:
              - { cid: 1, name: Root, properties: [{ id: 1, name: Code, type: string, maxLength: 32 }] }
              - { cid: 2, name: Middle, base: Root }
              - { cid: 3, name: Leaf, base: Middle, properties: [{ id: 1, name: Code, type: string, maxLength: 64 }] }
            """)], "A");

        Assert.Empty(model.GetClass("Leaf").Properties);
        Assert.Equal(64, Assert.Single(model.GetClass("Root").Properties).Definition.MaxLength);
    }

    [Fact]
    public void Merge_InterfaceOnBaseAndDerivedClassIsNotDuplicated()
    {
        var model = ModelMerger.Merge([LayerLoader.Parse("""
            name: A
            cidPrefix: 9
            interfaces: [{ cid: 9, name: INamed, properties: [{ id: 1, name: Name, type: string }] }]
            classes:
              - { cid: 1, name: Root, interfaces: [INamed] }
              - { cid: 2, name: Leaf, base: Root, interfaces: [INamed] }
            """)], "A");

        Assert.Empty(model.GetClass("Leaf").Properties);
        Assert.Single(model.GetClass("Root").Properties);
    }

    [Fact]
    public void Merge_InterfaceReference_GoesToEveryImplementingClass_WithoutACollectionOnTheTarget()
    {
        var model = ModelMerger.Merge([LayerLoader.Parse("""
            name: A
            cidPrefix: 9
            interfaces: [{ cid: 9, name: IOwned, references: [{ id: 1, name: Owner, class: Person, required: true }] }]
            classes:
              - { cid: 1, name: Person }
              - { cid: 2, name: Root, interfaces: [IOwned] }
              - { cid: 3, name: Leaf, base: Root, interfaces: [IOwned] }
              - { cid: 4, name: Other, interfaces: [IOwned] }
            """)], "A");

        Assert.Equal([("Root", "Owner", Multiplicity.One, "Person", ""), ("Other", "Owner", Multiplicity.One, "Person", "")],
            model.Associations.Select(a => (a.Source.Class, a.Source.Property, a.Source.Multiplicity, a.Target.Class, a.Target.Property)));
        Assert.Equal("Person", Assert.Single(model.Interfaces).ReferenceTargets["Owner"]);
    }

    [Fact]
    public void Merge_InterfaceReference_ToAnUnknownClass()
        => Assert.Contains("Interface 'IOwned' references unknown class 'Nobody'",
            MergeError("name: A\ncidPrefix: 9\ninterfaces: [{ cid: 1, name: IOwned, references: [{ id: 1, name: Owner, class: Nobody }] }]"));

    [Fact]
    public void Merge_UnknownInterface()
        => Assert.Contains("uses unknown interface 'INope'", MergeError("name: A\ncidPrefix: 9\nclasses: [{ cid: 1, name: X, interfaces: [INope] }]"));

    [Fact]
    public void Merge_InterfaceCidCollidesWithClass()
        => Assert.Contains("Cid 1 of 'X' is already used by 'IX'",
            MergeError("name: A\ncidPrefix: 9\ninterfaces: [{ cid: 1, name: IX }]\nclasses: [{ cid: 1, name: X }]"));

    [Fact]
    public void Merge_DuplicatePropertyIdInSameLayer()
        => Assert.Contains("property id 1 is used twice in layer 'Base'",
            MergeError("name: Base\ncidPrefix: 1\nclasses: [{ cid: 1, name: X, properties: [{ id: 1, name: A, type: int }, { id: 1, name: B, type: int }] }]"));

    [Fact]
    public void Merge_ExtensionOfUnknownClass()
        => Assert.Contains("extends unknown class 'Nope'", MergeError("name: A\nextensions: [{ class: Nope }]"));

    [Fact]
    public void Merge_AssociationNameCollidesWithProperty()
        => Assert.Contains("'Contact' already has a member 'Name'",
            MergeError(BaseYaml, ProductYaml.Replace("property: Vehicles", "property: Name")));

    [Fact]
    public void Merge_InvalidMultiplicity()
        => Assert.Contains("invalid multiplicity 'n'", MergeError(BaseYaml, ProductYaml.Replace("\"*\"", "n")));

    [Fact]
    public void Merge_ManyToManyNotSupported()
        => Assert.Contains("many-to-many", MergeError(BaseYaml, ProductYaml.Replace("\"0..1\"", "\"*\"")));

    [Fact]
    public void Merge_AssociationWithoutNavigation()
        => Assert.Contains("association 1 needs a navigation property on both sides ('Contact' has none)",
            MergeError(BaseYaml, ProductYaml.Replace("property: Vehicles, ", "")));

    [Fact]
    public void Merge_UnknownBaseClass()
        => Assert.Contains("unknown base class 'Nope'", MergeError("name: A\ncidPrefix: 9\nclasses: [{ cid: 1, name: X, base: Nope }]"));

    [Fact]
    public void Merge_DerivedClassesUseRootMapping()
    {
        var model = ModelMerger.Merge([Base, Product], "Product");

        Assert.Equal("TPH", model.GetClass("CustomerOrder").Mapping);
        Assert.Equal("TPT", model.GetClass("Contact").Mapping);   // default
    }

    [Fact]
    public void Merge_MappingOnDerivedClass()
        => Assert.Contains("'CustomerOrder' sets a mapping, but only the root class 'Order' of its hierarchy may",
            MergeError(BaseYaml.Replace("base: Order", "base: Order\n    mapping: TPH")));

    [Fact]
    public void Merge_UnknownMapping()
        => Assert.Contains("unknown mapping 'TPC'", MergeError("name: A\ncidPrefix: 9\nclasses: [{ cid: 1, name: X, mapping: TPC }]"));

    [Fact]
    public void Merge_InheritanceCycle()
        => Assert.Contains("inherits from itself",
            MergeError("name: A\ncidPrefix: 9\nclasses: [{ cid: 1, name: X, base: Y }, { cid: 2, name: Y, base: X }]"));
}
