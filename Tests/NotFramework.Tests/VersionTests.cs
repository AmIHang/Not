using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Not.Core.EF.Persistence.Schema;
using Not.Core.Persistence;
using Xunit;

namespace Not.Core.Tests;

/// <summary>
/// The version of objects, on SQLite and, if the environment variable NOT_TEST_POSTGRES holds the connection string of a
/// server (each test makes a database of its own there), on PostgreSQL.
/// </summary>
public sealed class VersionTests : IDisposable
{
    private static readonly string? Postgres = Environment.GetEnvironmentVariable("NOT_TEST_POSTGRES");
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("not-version-");
    private readonly string _name = $"not_{Guid.NewGuid():N}";
    private DbContextOptions _options = null!;

    public static TheoryData<string> Databases => Postgres == null ? new() { "SQLite" } : new() { "SQLite", "PostgreSQL" };

    public void Dispose()
    {
        if (_options != null)
            using (var context = Open())
                context.Database.EnsureDeleted();
        _dir.Delete(true);
    }

    private DatabaseContext Open() => (DatabaseContext)Activator.CreateInstance(Type("Demo.Product.ProductModel"), _options)!;

    private static Type Type(string name) => GeneratorTests.Compiled.Value.GetType(name, true)!;

    private void Use(string database)
        => _options = database == "SQLite"
            ? new DbContextOptionsBuilder().UseSqlite($"Data Source={Path.Combine(_dir.FullName, "app.db")};Pooling=False").Options
            : new DbContextOptionsBuilder().UseNpgsql($"{Postgres};Database={_name};Pooling=False").Options;

    /// <summary>Creates the database with an object of each: a locomotive (TPT, three tables with its base), an order (TPH) and a contact.</summary>
    private void Create(string database)
    {
        Use(database);
        using var context = Open();
        context.Database.EnsureCreated();
        foreach (var (type, property, value) in new[] { ("Demo.Product.ElectricLocomotive", "Label", "E1"), ("Demo.Base.CustomerOrder", "", ""), ("Demo.Base.Contact", "Name", "Ada") })
        {
            var item = Activator.CreateInstance(Type(type))!;
            if (property != "")
                Set(item, property, value);
            context.Add(item);
        }
        context.SaveChanges();
    }

    private static object Load(DatabaseContext context, string type) => context.Find(Type(type), 1)!;

    private static void Set(object item, string property, object? value) => item.GetType().GetProperty(property)!.SetValue(item, value);

    private static object? Get(object item, string property) => item.GetType().GetProperty(property)!.GetValue(item);

    [Theory]
    [MemberData(nameof(Databases))]
    public void EachSavedChange_RaisesTheVersion_AlsoOfADerivedClassOnly(string database)
    {
        Create(database);
        foreach (var (type, property, value) in new (string, string, object)[] { ("Demo.Product.ElectricLocomotive", "Voltage", 15000), ("Demo.Base.CustomerOrder", "Amount", 5m), ("Demo.Base.Contact", "Phone", "1") })
        {
            using (var context = Open())
            {
                var item = Load(context, type);
                Assert.Equal(0, context.VersionOf(item));
                context.SaveChanges();
                Assert.Equal(0, context.VersionOf(item));   // nothing changed
                Set(item, property, value);
                context.SaveChanges();
                Assert.Equal(1, context.VersionOf(item));
            }
            using (var context = Open())
                Assert.Equal(1, context.VersionOf(Load(context, type)));
        }
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task WithAnExpectedVersion_TheSecondToSaveOrDelete_Fails_AndTheFirstChangeStays(string database)
    {
        Create(database);
        foreach (var (type, property, first, second) in new (string, string, object, object)[] { ("Demo.Product.ElectricLocomotive", "Voltage", 15000, 25000), ("Demo.Base.CustomerOrder", "Amount", 5m, 6m) })
        {
            using var one = Open();
            using var two = Open();
            using var three = Open();
            var (mine, theirs, deleted) = (Load(one, type), Load(two, type), Load(three, type));
            Assert.True(two.ExpectVersion(theirs, 0));
            Assert.True(three.ExpectVersion(deleted, 0));
            Set(mine, property, first);
            one.SaveChanges();

            Set(theirs, property, second);
            Assert.Throws<DbUpdateConcurrencyException>(() => two.SaveChanges());
            three.Remove(deleted);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => three.SaveChangesAsync());

            using var after = Open();
            var item = Load(after, type);
            Assert.Equal(first, Get(item, property));
            Assert.False(after.ExpectVersion(item, 0));
        }
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public async Task WithoutAnExpectedVersion_TheLastToSaveWins_ForWhatItChanged(string database)
    {
        Create(database);
        using (var one = Open())
        using (var two = Open())
        using (var three = Open())
        {
            var (first, second, last) = (Load(one, "Demo.Base.Contact"), Load(two, "Demo.Base.Contact"), Load(three, "Demo.Base.Contact"));
            Set(first, "Name", "Ada L.");
            Set(first, "Phone", "1");
            one.SaveChanges();
            Set(second, "Phone", "2");
            two.SaveChanges();
            Set(last, "Phone", "3");
            await three.SaveChangesAsync();
            Assert.Equal(3, three.VersionOf(last));
        }
        using (var one = Open())
        using (var two = Open())
        {
            var (first, second) = (Load(one, "Demo.Base.Contact"), Load(two, "Demo.Base.Contact"));
            Assert.Equal(("Ada L.", "3"), (Get(first, "Name"), Get(first, "Phone")));
            Set(first, "Phone", "4");
            one.SaveChanges();
            two.Remove(second);
            two.SaveChanges();
        }
        using (var one = Open())
        using (var two = Open())
        {
            // Gone is gone, as before there were versions: this ends instead of trying for ever.
            var (first, second) = (Load(one, "Demo.Base.CustomerOrder"), Load(two, "Demo.Base.CustomerOrder"));
            one.Remove(first);
            one.SaveChanges();
            Set(second, "Amount", 1m);
            Assert.Throws<DbUpdateConcurrencyException>(() => two.SaveChanges());
        }
    }

    [Theory]
    [MemberData(nameof(Databases))]
    public void ADatabaseFromBeforeTheVersions_GetsThemWithAnUpdateScript_AndKeepsItsData(string database)
    {
        Use(database);
        var folder = Path.Combine(_dir.FullName, SchemaUpdates.FolderName);
        using (var context = Open())
        {
            // The first script and its snapshot as they were written before the versions.
            var init = Path.Combine(folder, SchemaUpdates.WriteScript(folder, "Init", context, new DateTime(2026, 12, 27)));
            var sql = File.ReadAllText(init);
            Assert.Contains("\"@Version\"", sql);
            File.WriteAllText(init, Regex.Replace(sql, @",\s*""@Version""[^,\r\n]*", ""));
            var snapshot = SchemaUpdates.SnapshotIn(folder)!;
            foreach (var table in snapshot.Tables)
                table.Columns.RemoveAll(c => c.Id == "@Version");
            File.WriteAllText(Path.Combine(folder, SchemaUpdates.SnapshotFile), snapshot.ToJson());

            if (database != "SQLite")
                context.GetService<IRelationalDatabaseCreator>().Create();
            SchemaUpdates.Apply(context, SchemaUpdates.ScriptsIn(folder));
            context.Database.ExecuteSqlRaw("""
                INSERT INTO "BaseContact" ("Name") VALUES ('Ada');
                INSERT INTO "BaseAsset" ("Label") VALUES ('E1');
                INSERT INTO "ProductLocomotive" ("OID", "Power") VALUES (1, 100);
                INSERT INTO "ProductElectricLocomotive" ("OID", "Voltage") VALUES (1, 15000);
                """);

            var pending = SchemaUpdates.Pending(folder, context);
            Assert.All(pending.Changes, c => Assert.Equal(("column @Version added", false), (c.Text, c.DataLoss)));
            Assert.Equal(["BaseAsset", "BaseContact", "BaseOrder", "ProductStation", "ProductStationManager"], pending.Changes.Select(c => c.Table).Order());   // root classes only
            SchemaUpdates.WriteScript(folder, "Versions", context, new DateTime(2026, 12, 28));
            Assert.Equal(["20261228_01_Versions.sql"], SchemaUpdates.Apply(context, SchemaUpdates.ScriptsIn(folder)));
            Assert.True(SchemaUpdates.Pending(folder, context).IsEmpty);
            context.Database.ExecuteSqlRaw("INSERT INTO \"BaseContact\" (\"Name\") VALUES ('Bob')");   // SQL of one's own needs no version
        }

        using var after = Open();
        var (ada, engine) = (Load(after, "Demo.Base.Contact"), Load(after, "Demo.Product.ElectricLocomotive"));
        Assert.Equal(("Ada", "E1", 100, 15000), (Get(ada, "Name"), Get(engine, "Label"), Get(engine, "Power"), Get(engine, "Voltage")));
        Assert.True(after.ExpectVersion(engine, 0));
        Set(engine, "Voltage", 25000);
        after.SaveChanges();
        Assert.Equal(1, after.VersionOf(engine));
        Assert.Equal(0, after.VersionOf(after.Find(Type("Demo.Base.Contact"), 2)!));
    }
}
