using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.EF;
using Not.Core.Model;
using Not.Core.Persistence;
using Not.Generator;
using Not.Schema;
using Not.Sqlite.Persistence;
using Not.Web;
using Xunit;

namespace Not.Core.Tests;

/// <summary>The interfaces of the System layer (INamed, IDescribed, IOrdered, IValidityPeriod) on classes of a generated model.</summary>
public sealed class ModelInterfaceTests : IAsyncLifetime
{
    private const string ShopYaml = """
        name: Shop
        namespace: Demo.Shop
        cidPrefix: 7
        dependsOn: [System]
        classes:
          - { cid: 1, name: Status, interfaces: [Not.Core.Model.INamed, Not.Core.Model.IDescribed, Not.Core.Model.IOrdered] }
          - { cid: 2, name: FinalStatus, base: Status }
          - cid: 3
            name: Tariff
            interfaces: [INamed, IValidityPeriod]
            properties:
              - { id: 1, name: Name, type: string, required: true, maxLength: 80 }
        """;

    private const string ShopUi = """
        packages:
          Demo.Shop:
            entities:
              Status:
                style: { text: Name }
                lists:
                  complete: { columns: [Name] }
                  byName: { columns: [Name], orderBy: [Name] }
                  byDescription: { columns: [Name], orderBy: [Description] }
                lookups:
                  default: { textFilter: [Name], style: { list: complete } }
        """;

    // The System layer as the framework ships it: the generated classes must fit the interfaces in code.
    private static readonly string SystemYaml = FindUp(Path.Combine("Core", "Modules", "System", "system.yaml"));

    // CS0436: the sample's model, which the tests refer to as well, has a class SystemLayer too.
    private static readonly Lazy<Assembly> Compiled = new(() => GeneratorTests.Compile("#pragma warning disable CS0436\n" + CSharpGenerator.Generate(
        ModelMerger.Merge([LayerLoader.Load(SystemYaml), LayerLoader.Parse(ShopYaml)], "Shop"))));

    private readonly SqliteMemoryDatabase _db = new();
    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory();
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        string Write(string name, string text)
        {
            var path = Path.Combine(_files.FullName, name);
            File.WriteAllText(path, text);
            return path;
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        typeof(Not.Core.EF.ServiceCollectionExtensions).GetMethod(nameof(Not.Core.EF.ServiceCollectionExtensions.AddNotFramework))!
            .MakeGenericMethod(T("ShopModel")).Invoke(null, [builder.Services, (Action<DbContextOptionsBuilder>)(o => _db.Configure(o))]);
        builder.Services.AddNotUi(UiSource.FromFiles("Shop", [SystemYaml, Write("shop.yaml", ShopYaml)], [Write("shop.ui.yaml", ShopUi)]));
        _app = builder.Build();
        _app.MapNotUi();
        using (var scope = _app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        _db.Dispose();
        _files.Delete(recursive: true);
    }

    private static string FindUp(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, file)))
                return Path.Combine(dir.FullName, file);
        throw new FileNotFoundException(file);
    }

    private static Type T(string name) => Compiled.Value.GetType("Demo.Shop." + name, throwOnError: true)!;

    private ISession NewSession() => _app.Services.GetRequiredService<ISessionFactory>().Create();

    private static IOrdered Add(ISession session, string name, int? position = null, string type = "Status")
    {
        var item = session.Broker.Create(T(type));
        ((INamed)item).Name = name;
        ((IOrdered)item).Position = position;
        return (IOrdered)item;
    }

    private async Task<string[]> Names(string url)
        => [.. (await _app.GetTestClient().GetFromJsonAsync<JsonNode>(url))![url.StartsWith("/ui/list/") ? "rows" : "items"]!.AsArray().Select(i => (string)i!["text"]!)];

    [Fact]
    public void NewOrderedObjects_ComeLast_AlsoAmongDerivedClasses()
    {
        using (var session = NewSession())
        {
            var (first, second, third) = (Add(session, "A"), Add(session, "B", type: "FinalStatus"), Add(session, "C"));
            session.Commit();
            Assert.Equal((1, 2, 3), (first.Position, second.Position, third.Position));
        }

        using (var session = NewSession())
        {
            var (given, next) = (Add(session, "D", 10), Add(session, "E", type: "FinalStatus"));   // after one of the same commit
            session.Commit();
            Assert.Equal((10, 11), (given.Position, next.Position));

            next.Position = null;   // only new objects get one
            session.Commit();
            Assert.Null(next.Position);
        }
    }

    [Fact]
    public async Task ListsAndLookups_ShowOrderedObjectsByPosition_UnlessTheyNameAnOrder()
    {
        using (var session = NewSession())
        {
            var none = Add(session, "A");
            Add(session, "C", 1);
            Add(session, "B", 2);
            session.Commit();
            none.Position = null;
            session.Commit();
        }

        Assert.Equal(["C", "B", "A"], await Names("/ui/list/Status"));
        Assert.Equal(["C", "B", "A"], await Names("/ui/lookup/Status"));
        Assert.Equal(["A", "B", "C"], await Names("/ui/list/Status?list=byName"));
        Assert.Equal(["C", "B", "A"], await Names("/ui/list/Status?list=byDescription"));   // all the same: by position
    }

    [Fact]
    public void ValidAt_FindsWhatIsValid_FromTheStartUntilBeforeTheEnd()
    {
        var (start, end) = (new DateTime(2026, 1, 1), new DateTime(2027, 1, 1));
        using var session = NewSession();
        foreach (var (name, from, to) in new (string, DateTime?, DateTime?)[] { ("old", null, start), ("current", start, end), ("next", end, null), ("always", null, null) })
        {
            var tariff = session.Broker.Create(T("Tariff"));
            ((INamed)tariff).Name = name;
            (((IValidityPeriod)tariff).ValidFrom, ((IValidityPeriod)tariff).ValidTo) = (from, to);
        }
        session.Commit();

        foreach (var (time, expected) in new[] { (start.AddTicks(-1), "always old"), (start, "always current"), (end.AddTicks(-1), "always current"), (end, "always next") })
        {
            var found = (IEnumerable<object>)GetType().GetMethod(nameof(ValidTariffs), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(T("Tariff")).Invoke(null, [session, time])!;
            Assert.Equal(expected, string.Join(" ", found.Cast<INamed>().Select(t => t.Name).Order()));
            Assert.Equal(expected, string.Join(" ", session.Query(T("Tariff")).Cast<object>().AsEnumerable().Where(t => ((IValidityPeriod)t).IsValidAt(time)).Select(t => ((INamed)t).Name).Order()));
        }
    }

    private static List<TItem> ValidTariffs<TItem>(ISession session, DateTime time) where TItem : BusinessObject, IValidityPeriod
        => session.Query<TItem>().ValidAt(time).ToList();

    [Fact]
    public void AnInterfacesText_WidensAShorterOneOfTheClass()
    {
        using var scope = _app.Services.CreateScope();
        var model = scope.ServiceProvider.GetRequiredService<DatabaseContext>().Model;
        Assert.Equal(200, model.FindEntityType(T("Tariff"))!.FindProperty("Name")!.GetMaxLength());
        Assert.Equal(1000, model.FindEntityType(T("Status"))!.FindProperty("Description")!.GetMaxLength());
    }
}
