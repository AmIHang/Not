using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Not.Core.EF.Persistence.Schema;
using Not.Core.Persistence;
using Not.Generator;
using Not.Schema;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Update scripts written from the model and run on a SQLite file; the PostgreSQL SQL without a server.</summary>
public sealed class SchemaUpdateTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-schema-");
    private string Folder => Path.Combine(_dir.FullName, SchemaUpdates.FolderName);
    private string Database => Path.Combine(_dir.FullName, "app.db");

    public void Dispose() => _dir.Delete(true);

    /// <summary>Base as it is, then renamed: Contact.Name is FullName, Asset is Equipment, Order.Due is gone, Order.Amount required.</summary>
    private static readonly Lazy<Assembly> Renamed = new(() => GeneratorTests.Compile(CSharpGenerator.Generate(ModelMerger.Merge([LayerLoader.Parse(
        GeneratorTests.BaseYaml
            .Replace("{ id: 1, name: Name, type: string, required: true, maxLength: 80 }", "{ id: 1, name: FullName, type: string, required: true, maxLength: 80 }")
            .Replace("name: Asset ", "name: Equipment ")
            .Replace("- { id: 3, name: Due, type: dateTime }", "")
            .Replace("{ id: 1, name: Amount, type: decimal, precision: 18, scale: 2 }", "{ id: 1, name: Amount, type: decimal, required: true, precision: 18, scale: 2 }"))], "Base"))));

    private DatabaseContext Context(Assembly model, string type)
        => (DatabaseContext)Activator.CreateInstance(model.GetType(type, true)!,
            new DbContextOptionsBuilder().UseSqlite($"Data Source={Database};Pooling=False").Options)!;

    private DatabaseContext Base() => Context(GeneratorTests.BaseOnly.Value, "Demo.Base.BaseModel");

    private List<string?> Query(DatabaseContext context, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var result = new List<string?>();
        while (reader.Read())
            result.Add(reader.IsDBNull(0) ? null : Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture));
        return result;
    }

    /// <summary>The first script creates the database; Ada is a contact, with an order that has no amount, and an asset.</summary>
    private void CreateWithData()
    {
        using var context = Base();
        var file = SchemaUpdates.WriteScript(Folder, "Init", context, new DateTime(2026, 12, 27));
        Assert.Equal("20261227_01_Init.sql", file);
        Assert.Equal([file], SchemaUpdates.Apply(context, SchemaUpdates.ScriptsIn(Folder)));
        context.Database.ExecuteSqlRaw("""
            INSERT INTO "BaseContact" ("Name") VALUES ('Ada');
            INSERT INTO "BaseOrder" ("@CID", "Title", "CustomerOID") VALUES ('10002', 'First', 1);
            INSERT INTO "BaseAsset" ("Label") VALUES ('Crane');
            """);
    }

    [Fact]
    public void TheScripts_CreateTheDatabase_ThenAddWhatAHigherLayerAdds_KeepingTheData()
    {
        CreateWithData();
        using var product = Context(GeneratorTests.Compiled.Value, "Demo.Product.ProductModel");

        var pending = SchemaUpdates.Pending(Folder, product);
        Assert.Contains(pending.Changes, c => c is { Table: "BaseContact", Text: "column Phone added" });
        Assert.Contains(pending.Changes, c => c is { Table: "ProductStation", Text: "new table" });
        Assert.DoesNotContain(pending.Changes, c => c.DataLoss);
        var file = SchemaUpdates.WriteScript(Folder, "Product", product, new DateTime(2026, 12, 27));

        Assert.Equal("20261227_02_Product.sql", file);
        Assert.Equal([file], SchemaUpdates.Apply(product, SchemaUpdates.ScriptsIn(Folder)));
        Assert.Empty(SchemaUpdates.Apply(product, SchemaUpdates.ScriptsIn(Folder)));
        Assert.True(SchemaUpdates.Pending(Folder, product).IsEmpty);
        Assert.Equal(["Ada"], Query(product, "SELECT \"Name\" FROM \"BaseContact\""));
        // The model works on the database: a station with Ada as resident.
        dynamic station = Activator.CreateInstance(GeneratorTests.Compiled.Value.GetType("Demo.Product.Station", true)!)!;
        station.Code = "WIEN";
        product.Add((object)station);
        product.SaveChanges();
        product.Database.ExecuteSqlRaw("UPDATE \"BaseContact\" SET \"HomeStationOID\" = 1");
        Assert.Equal(["1"], Query(product, "SELECT \"HomeStationOID\" FROM \"BaseContact\""));
    }

    [Fact]
    public void RenamedPropertiesAndClasses_KeepTheirData_WhatIsGoneIsMarkedAsLosingData()
    {
        CreateWithData();
        using var renamed = Context(Renamed.Value, "Demo.Base.BaseModel");

        var pending = SchemaUpdates.Pending(Folder, renamed);
        Assert.Contains(pending.Changes, c => c is { Table: "BaseContact", Text: "column FullName renamed from Name", DataLoss: false });
        Assert.Contains(pending.Changes, c => c is { Table: "BaseEquipment", Text: "renamed from BaseAsset" });
        Assert.Contains(pending.Changes, c => c is { Table: "BaseOrder", Text: "column Due dropped", DataLoss: true });
        Assert.DoesNotContain(pending.Changes, c => c.Text.Contains("new table"));
        SchemaUpdates.WriteScript(Folder, "Rename", renamed);
        SchemaUpdates.Apply(renamed, SchemaUpdates.ScriptsIn(Folder));

        Assert.Equal(["Ada"], Query(renamed, "SELECT \"FullName\" FROM \"BaseContact\""));
        Assert.Equal(["Crane"], Query(renamed, "SELECT \"Label\" FROM \"BaseEquipment\""));
        // A required column: the order without an amount got the default, and it still belongs to Ada.
        Assert.Equal(["0.0"], Query(renamed, "SELECT \"Amount\" FROM \"BaseOrder\""));   // SQLite keeps decimals as text
        Assert.Equal(["1"], Query(renamed, "SELECT \"CustomerOID\" FROM \"BaseOrder\""));
        Assert.True(SchemaUpdates.Pending(Folder, renamed).IsEmpty);
    }

    [Fact]
    public void AScriptOfOnesOwn_RunsLikeTheOthers()
    {
        CreateWithData();
        using var context = Base();
        var file = SchemaUpdates.WriteScript(Folder, "FixNames", context);
        Assert.Contains("SQL of its own", File.ReadAllText(Path.Combine(Folder, file)));
        File.AppendAllText(Path.Combine(Folder, file), "UPDATE \"BaseContact\" SET \"Name\" = 'Ada Lovelace';\n");

        SchemaUpdates.Apply(context, SchemaUpdates.ScriptsIn(Folder));

        Assert.Equal(["Ada Lovelace"], Query(context, "SELECT \"Name\" FROM \"BaseContact\""));
    }

    [Fact]
    public void ADatabaseMadeBeforeTheScripts_IsRefused()
    {
        using var context = Base();
        context.Database.EnsureCreated();
        SchemaUpdates.WriteScript(Folder, "Init", context);

        var e = Assert.Throws<InvalidOperationException>(() => SchemaUpdates.Apply(context, SchemaUpdates.ScriptsIn(Folder)));
        Assert.Contains("made before the update scripts", e.Message);
    }

    [Fact]
    public void AFailingScript_ChangesNothing()
    {
        using var context = Base();
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "1_A.sql"), "CREATE TABLE \"A\" (\"X\" int);\n");
        File.WriteAllText(Path.Combine(Folder, "2_B.sql"), "THIS IS NO SQL;\n");

        var e = Assert.Throws<InvalidOperationException>(() => SchemaUpdates.Apply(context, SchemaUpdates.ScriptsIn(Folder)));

        Assert.Contains("2_B.sql failed", e.Message);
        Assert.Empty(Query(context, "SELECT name FROM sqlite_master WHERE name = 'A'"));
    }

    [Fact]
    public void ForPostgreSql_TheScriptWidensAndAdds_InItsOwnSql()
    {
        // No server needed: only the SQL is written.
        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options;
        using var before = (DatabaseContext)Activator.CreateInstance(GeneratorTests.BaseOnly.Value.GetType("Demo.Base.BaseModel", true)!, options)!;
        using var after = (DatabaseContext)Activator.CreateInstance(GeneratorTests.Compiled.Value.GetType("Demo.Product.ProductModel", true)!, options)!;

        var update = SchemaComparer.Compare(SchemaSnapshot.Of(before), after);
        var sql = SchemaComparer.Sql(update, after);

        Assert.Contains("ALTER TABLE \"BaseContact\" ALTER COLUMN \"Name\" TYPE character varying(120);", sql);
        Assert.Contains("ALTER TABLE \"BaseContact\" ADD \"Phone\" text;", sql);
        Assert.Contains("CREATE TABLE \"ProductStation\"", sql);
        Assert.DoesNotContain(update.Changes, c => c.DataLoss);
        Assert.Equal(SchemaSnapshot.Of(after).ToJson(), SchemaSnapshot.FromJson(update.After.ToJson()).ToJson());
    }
}
