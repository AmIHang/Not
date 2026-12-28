using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Generator;
using Not.Schema;
using Not.Sqlite.Persistence;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Generates C# from a two-layer model, compiles it and round-trips data through SQLite.</summary>
public class GeneratorTests
{
    [Fact]
    public void ViewModel_IsAClassWithoutATable()
    {
        const string yaml = """
            name: Plans
            namespace: Demo.Plans
            cidPrefix: 3
            dependsOn: [Base]
            viewModels:
              - cid: 1
                name: OrderPlan
                properties:
                  - { name: Count, type: int, required: true }
                  - { name: Title, type: string, maxLength: 20 }
                references:
                  - { name: Customer, class: Contact, required: true }
            """;
        var model = ModelMerger.Merge([LayerLoader.Parse(BaseYaml), LayerLoader.Parse(yaml)], "Plans");
        var code = CSharpGenerator.Generate(model);

        Assert.Contains("public partial class OrderPlan : global::Not.Core.Model.IViewModel", code);
        Assert.Contains("public global::Demo.Base.Contact? Customer { get; set; }", code);
        Assert.Contains("StringPropertyInfo<OrderPlan> TitleInfo = new(\"Title\") { MaxLength = 20 };", code);
        Assert.Contains("GetViewModels() => [typeof(global::Demo.Plans.OrderPlan)]", code);
        Assert.DoesNotContain("OrderPlan.ClassInfo", code);
        Assert.DoesNotContain(model.Classes, c => c.Name == "OrderPlan");
    }

    [Fact]
    public void ViewModel_StartsWithTheValuesOfItsConstructors()
    {
        const string yaml = """
            name: Plans
            namespace: Demo.Plans
            cidPrefix: 3
            dependsOn: [Base]
            viewModels:
              - cid: 1
                name: OrderPlan
                properties:
                  - { name: Count, type: int, required: true }
                  - { name: Title, type: string }
                  - { name: Day, type: dateTime }
                references:
                  - { name: Customer, class: Contact }
                constructors:
                  - parameters: [{ name: customer, class: Contact }, { name: Count, type: int }]
                    values: { Customer: customer, Title: customer.Name + "!", Count: Count + 1, Day: DateTime.Today }
            """;
        var assembly = Compile(CSharpGenerator.Generate(ModelMerger.Merge([LayerLoader.Parse(BaseYaml), LayerLoader.Parse(yaml)], "Plans")));

        dynamic customer = Activator.CreateInstance(assembly.GetType("Demo.Base.Contact")!)!;
        customer.Name = "Ada";
        dynamic plan = Activator.CreateInstance(assembly.GetType("Demo.Plans.OrderPlan")!, (object)customer, 2)!;
        Assert.Equal(("Ada!", 3, DateTime.Today), ((string)plan.Title, (int)plan.Count, (DateTime)plan.Day));
        Assert.Same((object)customer, (object)plan.Customer);
        // The one without parameters is there too.
        dynamic empty = Activator.CreateInstance(assembly.GetType("Demo.Plans.OrderPlan")!)!;
        Assert.Null((object?)empty.Title);
    }

    private const string KnownsYaml = """
        name: Knowns
        namespace: Demo.Knowns
        cidPrefix: 4
        interfaces:
          - { cid: 9, name: IKnown, namespace: Not.Core.Model, external: true }
        classes:
          - cid: 1
            name: Group
            interfaces: [Not.Core.Model.IKnown]
            properties:
              - { id: 1, name: ShortName, type: string }
              - { id: 2, name: Title, type: localizedString }
              - { id: 3, name: Rate, type: decimal }
              - { id: 4, name: Since, type: dateTime }
              - { id: 5, name: Rank, type: short }
              - { id: 6, name: Key, type: guid }
              - { id: 7, name: Letter, type: char }
          - { cid: 2, name: SpecialGroup, base: Group }
          - { cid: 3, name: Member, interfaces: [Not.Core.Model.IKnown], properties: [{ id: 1, name: Rank, type: long }] }
          - { cid: 4, name: Plain }
        associations:
          - id: 1
            source: { class: Member, property: Group, multiplicity: "1" }
            target: { class: Group, property: Members, multiplicity: "*" }
        """;

    private static MergedModel MergeKnowns(string entity, string knowns)
        => ModelMerger.Merge([LayerLoader.Parse(KnownsYaml)], "Knowns",
            [LayerLoader.ParseKnowns($"packages:\n  Demo.Knowns:\n    entities:\n      {entity}:\n        knowns: [{knowns}]\n", "Knowns")]);

    [Fact]
    public void KnownObjects_BecomeFieldsOfTheLayersClass_ThatCompile()
    {
        var model = ModelMerger.Merge([LayerLoader.Parse(KnownsYaml)], "Knowns", [LayerLoader.ParseKnowns("""
            packages:
              Demo.Knowns:
                entities:
                  Group:
                    knowns:
                      - name: All
                        key: { ShortName: 'A "quoted" one' }
                        values: { Title: { "": All, de: Alle }, Rate: 1.5, Since: 2024-02-01, Rank: -3, Key: 9f5b1f3d-4da9-4861-a6e8-c9c9e23e85b2, Letter: x }
                  SpecialGroup:
                    knowns: [{ name: Special, key: { ShortName: S } }]
                  Member:
                    knowns: [{ name: First, key: { Group: S, Rank: 1 } }, { name: "#", key: { Group: S, Rank: 2 } }, { name: "#", key: { Rank: 3 }, values: { Group: S } }]
            """, "Knowns")]);

        var assembly = Compile(CSharpGenerator.Generate(model));

        var layer = assembly.GetType("Demo.Knowns.KnownsLayer")!;
        Assert.Equal("A \"quoted\" one", ((Known)layer.GetField("All")!.GetValue(null)!).ShortName);
        Assert.Equal("Demo.Knowns.Member", ((Known)layer.GetField("First")!.GetValue(null)!).ClassName);
        // Two without a name: registered, but no fields.
        Assert.Equal(["All", "Special", "First"], layer.GetFields().Select(f => f.Name));
        var services = new ServiceCollection();
        typeof(NotLayerExtensions).GetMethod(nameof(NotLayerExtensions.AddNotLayers))!.MakeGenericMethod(assembly.GetType("Demo.Knowns.KnownsLayers")!).Invoke(null, [services]);
        Assert.Equal(5, services.Select(d => d.ImplementationInstance).OfType<KnownObjects>().Single().All.Count);
        // The reference is to the class that declares the object, not to the base class the reference names.
        Assert.Equal("Demo.Knowns.SpecialGroup", model.Knowns.Single(k => k.Name == "First").Key[0].Reference);
    }

    [Theory]
    [InlineData("Plain", "{ name: A, key: { X: 1 } }", "only model classes with the interface")]
    [InlineData("Group", "{ name: A }", "has no key")]
    [InlineData("Group", "{ name: 'a b', key: { ShortName: A } }", "needs a name code can use")]
    [InlineData("Group", "{ name: A, key: { ShortName: '' } }", "has no value")]
    [InlineData("Group", "{ name: A, key: { ShortName: 7 } }", "put it in quotes")]
    [InlineData("Group", "{ name: A, key: { ShortName: A }, values: { ShortName: B } }", "not in both")]
    [InlineData("Group", "{ name: A, key: { ShortName: A }, values: { Rate: much } }", "is no Decimal")]
    [InlineData("Group", "{ name: A, key: { ShortName: A }, values: { Members: B } }", "no such property or reference")]
    [InlineData("Group", "{ name: A, key: { Title: A } }", "localized text cannot be in its key")]
    [InlineData("Member", "{ name: A, key: { Group: 1 } }", "by its ShortName")]
    [InlineData("Member", "{ name: '#', key: { Group: S, Rank: x } }", "Known object '#' (Group: S, Rank: x) of")]
    [InlineData("Group", "{ name: , key: { ShortName: A } }", "in quotes if code never asks for it")]
    [InlineData("Group", "{ name: A, key: { ShortName: A } }, { name: A, key: { ShortName: B } }", "used twice")]
    public void InvalidKnownObjects_AreRejected(string entity, string knowns, string error)
        => Assert.Contains(error, Assert.Throws<ModelDefinitionException>(() => MergeKnowns(entity, knowns)).Message);

    internal const string BaseYaml = """
        name: Base
        namespace: Demo.Base
        cidPrefix: 1
        classes:
          - cid: 1
            name: Contact
            properties:
              - { id: 1, name: Name, type: string, required: true, maxLength: 80 }
          - cid: 2
            name: Order
            mapping: TPH
            properties:
              - { id: 1, name: Amount, type: decimal, precision: 18, scale: 2 }
              - { id: 2, name: Title, type: localizedString, maxLength: 50 }
              - { id: 3, name: Due, type: dateTime }
          - cid: 3
            name: CustomerOrder
            base: Order
          - cid: 4
            name: Asset          # TPT root (default mapping)
            properties:
              - { id: 1, name: Label, type: string, required: true }
        associations:
          - id: 1
            source: { class: Order, property: Customer, multiplicity: "0..1" }
            target: { class: Contact, property: Orders, multiplicity: "*" }
        """;

    internal const string ProductYaml = """
        name: Product
        namespace: Demo.Product
        cidPrefix: 2
        dependsOn: [Base]
        interfaces:
          - cid: 1
            name: IGeoLocated
            properties:
              - { id: 1, name: Latitude, type: double }
        classes:
          - cid: 2
            name: Station
            interfaces: [IGeoLocated]
            properties:
              - { id: 1, name: Code, type: string, required: true }
          - cid: 3
            name: StationManager
          - cid: 4
            name: Locomotive     # TPT derivation of a lower-layer class
            base: Asset
            properties:
              - { id: 1, name: Power, type: int }
          - cid: 5
            name: ElectricLocomotive
            base: Locomotive
            properties:
              - { id: 1, name: Voltage, type: int }
        extensions:
          - class: Contact
            interfaces: [IGeoLocated]
            properties:
              - { id: 1, name: Phone, type: string }
              - { id: 2, name: Name, type: string, required: true, maxLength: 120 }   # widens Base's 80
        associations:
          - id: 1   # 1:1
            source: { class: StationManager, property: Station, multiplicity: "1" }
            target: { class: Station, property: Manager, multiplicity: "0..1" }
          - id: 2   # from a lower-layer class to a higher-layer class
            source: { class: Contact, property: HomeStation, multiplicity: "0..1" }
            target: { class: Station, property: Residents, multiplicity: "*" }
          - id: 3   # collection on the source side
            source: { class: Station, property: Visitors, multiplicity: "*" }
            target: { class: Contact, property: VisitedStation, multiplicity: "0..1" }
        """;

    internal static readonly Lazy<Assembly> Compiled = new(() =>
    {
        var model = ModelMerger.Merge([LayerLoader.Parse(BaseYaml), LayerLoader.Parse(ProductYaml)], "Product");
        return Compile(CSharpGenerator.Generate(model));
    });

    internal static Assembly Compile(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
            .GroupBy(Path.GetFileName)
            .Select(g => MetadataReference.CreateFromFile(g.Last()));
        var compilation = CSharpCompilation.Create("GeneratedModel" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var problems = result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems) + "\n\n" + source);
        return Assembly.Load(stream.ToArray());
    }

    private static Type T(string name) => Compiled.Value.GetType(name, throwOnError: true)!;

    private static DatabaseContext NewContext(SqliteMemoryDatabase db)
        => (DatabaseContext)Activator.CreateInstance(T("Demo.Product.ProductModel"),
            db.Configure(new DbContextOptionsBuilder()).Options)!;

    private static List<dynamic> All(DatabaseContext ctx, string type)
        => ((IEnumerable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
            .MakeGenericMethod(T(type)).Invoke(ctx, null)!).Cast<dynamic>().ToList();

    [Fact]
    public void GeneratedCode_CompilesWithoutWarnings() => Assert.NotNull(Compiled.Value);

    [Fact]
    public void SameClassNameInTwoNamespaces_IsTwoEntitiesWithTablesOfTheirOwn()
    {
        var model = ModelMerger.Merge([
            LayerLoader.Parse("name: A\nnamespace: Two.Org\ncidPrefix: 1\nclasses: [{ cid: 1, name: Person, properties: [{ id: 1, name: Name, type: string }] }]"),
            LayerLoader.Parse("""
                name: B
                namespace: Two.Crm
                cidPrefix: 2
                dependsOn: [A]
                classes:
                  - { cid: 1, name: Person, table: CrmContact, properties: [{ id: 1, name: Email, type: string }] }
                associations:
                  - id: 1
                    source: { class: Two.Crm.Person, property: Employee, multiplicity: "0..1" }
                    target: { class: Two.Org.Person, property: CrmPeople, multiplicity: "*" }
                """)], "B");
        var assembly = Compile(CSharpGenerator.Generate(model));
        using var db = new SqliteMemoryDatabase();
        using var ctx = (DatabaseContext)Activator.CreateInstance(assembly.GetType("Two.Crm.BModel", true)!,
            db.Configure(new DbContextOptionsBuilder()).Options)!;

        var tables = ctx.Model.GetEntityTypes().Select(e => e.GetTableName()).Order().ToList();
        Assert.Equal(["CrmContact", "OrgPerson"], tables);
        ctx.Database.EnsureCreated();
        dynamic employee = Activator.CreateInstance(assembly.GetType("Two.Org.Person", true)!)!;
        dynamic contact = Activator.CreateInstance(assembly.GetType("Two.Crm.Person", true)!)!;
        employee.Name = "Ada";
        contact.Email = "ada@example.org";
        contact.Employee = employee;
        ctx.Add((object)contact);
        ctx.SaveChanges();
        Assert.Single((IEnumerable<object>)employee.CrmPeople);
    }

    [Fact]
    public void AssociationOfAClassWithItself_RoundTripsAsParentAndChildren()
    {
        var assembly = Compile(CSharpGenerator.Generate(ModelMerger.Merge([LayerLoader.Parse("""
            name: Tree
            namespace: Demo.Tree
            cidPrefix: 1
            classes: [{ cid: 1, name: Category, properties: [{ id: 1, name: Name, type: string }] }]
            associations:
              - id: 1
                source: { class: Category, property: Children, multiplicity: "*" }
                target: { class: Category, property: Parent, multiplicity: "0..1" }
            """)], "Tree")));
        using var db = new SqliteMemoryDatabase();
        DatabaseContext Open() => (DatabaseContext)Activator.CreateInstance(assembly.GetType("Demo.Tree.TreeModel", true)!,
            db.Configure(new DbContextOptionsBuilder()).Options)!;
        var type = assembly.GetType("Demo.Tree.Category", true)!;
        using (var ctx = Open())
        {
            ctx.Database.EnsureCreated();
            dynamic parent = Activator.CreateInstance(type)!, child = Activator.CreateInstance(type)!;
            parent.Name = "Parent";
            child.Name = "Child";
            parent.Children.Add(child);
            Assert.Same(parent, child.Parent);
            ctx.Add((object)parent);
            ctx.SaveChanges();
        }
        using (var ctx = Open())
        {
            var all = ((IEnumerable<object>)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!
                .MakeGenericMethod(type).Invoke(ctx, null)!).Cast<dynamic>().ToList();
            var parent = all.Single(c => c.Name == "Parent");
            var child = all.Single(c => c.Name == "Child");
            Assert.Same(parent, child.Parent);
            Assert.Same(child, Assert.Single((IEnumerable<object>)parent.Children));
            Assert.Null(parent.Parent);
            Assert.Empty((IEnumerable<object>)child.Children);
        }
    }

    // ── Migrations ────────────────────────────────────────────────────────────

    internal static readonly Lazy<Assembly> BaseOnly = new(() =>
        Compile(CSharpGenerator.Generate(ModelMerger.Merge([LayerLoader.Parse(BaseYaml)], "Base"))));

    private static IRelationalModel DesignModel(DbContext ctx)
        => ctx.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    [Fact]
    public void Migration_FromBaseToProductLayer_OnlyAddsAndWidens()
    {
        // PostgreSQL rather than SQLite: SQLite text columns have no length, so the widening would not show. No server needed.
        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options;
        using var before = (DbContext)Activator.CreateInstance(BaseOnly.Value.GetType("Demo.Base.BaseModel", true)!, options)!;
        using var after = (DbContext)Activator.CreateInstance(T("Demo.Product.ProductModel"), options)!;

        var operations = after.GetService<IMigrationsModelDiffer>().GetDifferences(DesignModel(before), DesignModel(after));

        Assert.DoesNotContain(operations, o => o is DropTableOperation or DropColumnOperation);
        Assert.Contains(operations, o => o is CreateTableOperation { Name: "ProductStation" });
        Assert.Contains(operations, o => o is AddColumnOperation { Table: "BaseContact", Name: "Phone" });
        Assert.Contains(operations, o => o is AddColumnOperation { Table: "BaseContact", Name: "Latitude" });
        Assert.Contains(operations, o => o is AlterColumnOperation { Table: "BaseContact", Name: "Name", MaxLength: 120, OldColumn.MaxLength: 80 });
    }

    // ── PostgreSQL ────────────────────────────────────────────────────────────

    [Fact]
    public void PgSql_RegistersContextAndCreatesSchemaScript()
    {
        var services = new ServiceCollection();
        typeof(Not.PgSql.ServiceCollectionExtensions).GetMethod(nameof(Not.PgSql.ServiceCollectionExtensions.AddNotPgSql))!
            .MakeGenericMethod(T("Demo.Product.ProductModel"))
            .Invoke(null, [services, "Host=localhost;Database=not"]);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var ctx = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        var script = ctx.Database.GenerateCreateScript();   // needs no server

        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", ctx.Database.ProviderName);
        Assert.Contains("CREATE TABLE \"BaseContact\"", script);
        Assert.Contains("\"Name\" character varying(120) NOT NULL", script);
        Assert.Contains("\"Title_de\" character varying(50)", script);
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ISessionFactory>());
    }

    [Fact]
    public void GeneratedMetadata_HasFullCidsAndInheritance()
    {
        var contactInfo = (Not.Core.Model.Metadata.ClassInfo)T("Demo.Base.Contact").GetField("ClassInfo")!.GetValue(null)!;

        Assert.Equal((1 << 16) | 1, contactInfo.CID);
        Assert.Equal(["Name", "Phone", "Latitude", "Orders", "HomeStation", "VisitedStation"],
            contactInfo.Properties.Select(p => p.PropertyName));
        Assert.Equal(T("Demo.Base.Order"), T("Demo.Base.CustomerOrder").BaseType);
        Assert.Equal("TPH", ((Not.Core.Model.Metadata.ClassInfo)T("Demo.Base.CustomerOrder").GetField("ClassInfo")!.GetValue(null)!).TableMappingStrategy);
        Assert.Contains(T("Demo.Product.IGeoLocated"), T("Demo.Base.Contact").GetInterfaces());
    }

    [Fact]
    public void MaxLength_IsAppliedToColumnsIncludingTranslations()
    {
        using var db = new SqliteMemoryDatabase();
        using var ctx = NewContext(db);
        var contact = ctx.Model.FindEntityType(T("Demo.Base.Contact"))!;
        var order = ctx.Model.FindEntityType(T("Demo.Base.Order"))!;

        Assert.Equal(120, contact.FindProperty("Name")!.GetMaxLength());   // widened by the Product layer
        Assert.Null(contact.FindProperty("Phone")!.GetMaxLength());
        Assert.Equal(50, order.FindProperty("Title")!.GetMaxLength());
        Assert.Equal(50, order.FindProperty("Title__de")!.GetMaxLength());
    }

    [Fact]
    public void GeneratedModel_RoundTripsThroughSqlite()
    {
        using var db = new SqliteMemoryDatabase();
        using (var ctx = NewContext(db))
        {
            ctx.Database.EnsureCreated();

            dynamic station = Activator.CreateInstance(T("Demo.Product.Station"))!;
            station.Code = "S1";
            station.Latitude = 47.5;

            dynamic contact = Activator.CreateInstance(T("Demo.Base.Contact"))!;
            contact.Name = "Ada";
            contact.Phone = "123";
            contact.HomeStation = station;           // must also land in station.Residents
            station.Visitors.Add(contact);           // must also set contact.VisitedStation
            Assert.Same(contact, Assert.Single((IEnumerable<object>)station.Residents));
            Assert.Same(station, contact.VisitedStation);

            dynamic order = Activator.CreateInstance(T("Demo.Base.CustomerOrder"))!;
            order.Amount = 12.5m;
            order.Title[""] = "Order";
            order.Title["de"] = "Auftrag";
            order.Customer = contact;                // must also land in contact.Orders
            Assert.Equal(1, contact.Orders.Count);

            dynamic manager = Activator.CreateInstance(T("Demo.Product.StationManager"))!;
            manager.Station = station;               // must also set station.Manager
            Assert.Same(manager, station.Manager);

            foreach (var entity in new object[] { station, contact, order, manager })
                ctx.Add(entity);
            ctx.SaveChanges();
        }

        using (var ctx = NewContext(db))
        {
            var contact = Assert.Single(All(ctx, "Demo.Base.Contact"));
            var station = Assert.Single(All(ctx, "Demo.Product.Station"));
            var order = Assert.Single(All(ctx, "Demo.Base.Order"));
            var manager = Assert.Single(All(ctx, "Demo.Product.StationManager"));

            Assert.Equal(("Ada", "123"), ((string)contact.Name, (string)contact.Phone));
            Assert.Equal(47.5, (double?)station.Latitude);
            Assert.Equal(T("Demo.Base.CustomerOrder"), ((object)order).GetType());
            Assert.Equal(12.5m, (decimal?)order.Amount);
            Assert.Equal(("Order", "Auftrag"), ((string)order.Title[""], (string)order.Title["de"]));
            Assert.Same(contact, order.Customer);
            Assert.Same(station, contact.HomeStation);
            Assert.Same(contact, Assert.Single((IEnumerable<object>)station.Residents));
            Assert.Same(station, contact.VisitedStation);
            Assert.Same(contact, Assert.Single((IEnumerable<object>)station.Visitors));
            Assert.Same(station, manager.Station);
            Assert.Same(manager, station.Manager);
        }
    }

    [Fact]
    public void TptHierarchyAcrossLayers_UsesOneTablePerClassAndRoundTrips()
    {
        using var db = new SqliteMemoryDatabase();
        using (var ctx = NewContext(db))
        {
            Assert.Equal(["BaseAsset", "ProductLocomotive", "ProductElectricLocomotive"],
                new[] { "Demo.Base.Asset", "Demo.Product.Locomotive", "Demo.Product.ElectricLocomotive" }
                    .Select(t => ctx.Model.FindEntityType(T(t))!.GetTableName()));

            ctx.Database.EnsureCreated();
            dynamic asset = Activator.CreateInstance(T("Demo.Base.Asset"))!;
            asset.Label = "Wagon";
            dynamic loco = Activator.CreateInstance(T("Demo.Product.Locomotive"))!;
            loco.Label = "Diesel";
            loco.Power = 1500;
            dynamic electric = Activator.CreateInstance(T("Demo.Product.ElectricLocomotive"))!;
            electric.Label = "E-Lok";
            electric.Power = 6400;
            electric.Voltage = 15000;
            foreach (var entity in new object[] { asset, loco, electric })
                ctx.Add(entity);
            ctx.SaveChanges();
        }

        using (var ctx = NewContext(db))
        {
            var assets = All(ctx, "Demo.Base.Asset").ToDictionary(a => (string)a.Label);

            Assert.Equal(T("Demo.Base.Asset"), ((object)assets["Wagon"]).GetType());
            Assert.Equal(T("Demo.Product.Locomotive"), ((object)assets["Diesel"]).GetType());
            Assert.Equal(1500, (int?)assets["Diesel"].Power);
            Assert.Equal(T("Demo.Product.ElectricLocomotive"), ((object)assets["E-Lok"]).GetType());
            Assert.Equal((6400, 15000), ((int?)assets["E-Lok"].Power, (int?)assets["E-Lok"].Voltage));
            Assert.Equal(2, All(ctx, "Demo.Product.Locomotive").Count);
        }
    }

    [Fact]
    public void Cli_WritesGeneratedFile()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "base.yaml"), BaseYaml);
            var output = Path.Combine(dir.FullName, "Model.g.cs");

            var main = typeof(CSharpGenerator).Assembly.EntryPoint!;
            var exitCode = (int)main.Invoke(null, [new[] { "Base", output, Path.Combine(dir.FullName, "base.yaml") }])!;

            Assert.Equal(0, exitCode);
            Assert.Contains("public partial class BaseModel", File.ReadAllText(output));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
