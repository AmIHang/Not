using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Sqlite.Persistence;
using Sample.Base;
using Sample.Product;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Uses the model that NotFramework.Sample.Model generates from YAML during its build.</summary>
public sealed class SampleModelTests : IDisposable
{
    private readonly SqliteMemoryDatabase _db = new();
    private readonly ServiceProvider _services;

    public SampleModelTests()
    {
        _services = new ServiceCollection().AddNotFramework<ProductModel>(o => _db.Configure(o)).BuildServiceProvider();
        using var session = NewSession();
        Context(session).Database.EnsureCreated();
        var region = session.Broker.Create<Region>();
        region.Name = "North";
        var station = session.Broker.Create<Station>();
        station.Code = "S1";
        station.Region = region;
        foreach (var (name, phone) in new[] { ("Ada", "123"), ("Bob", "456") })
        {
            var contact = session.Broker.Create<Contact>();
            contact.Name = name;
            contact.Phone = phone;
            contact.HomeStation = station;
        }
        session.Commit();
    }

    public void Dispose()
    {
        _services.Dispose();
        _db.Dispose();
    }

    private ISession NewSession() => _services.GetRequiredService<ISessionFactory>().Create();

    private static DbContext Context(ISession session) => ((Session)session)._dbc;

    [Fact]
    public void ModelGeneratedDuringBuild_IsUsableAsRegularCode()
    {
        using var session = NewSession();

        var station = session.Query<Station>().Include(s => s.Residents).Single();

        Assert.Equal(["Ada", "Bob"], station.Residents.Select(c => c.Name).Order());
    }

    // ── Loading associations ──────────────────────────────────────────────────

    [Fact]
    public void Associations_LoadLazilyOnFirstAccess()
    {
        using var session = NewSession();
        var ada = session.Query<Contact>().Single(c => c.Name == "Ada");
        var reference = Context(session).Entry(ada).Reference(c => c.HomeStation);
        Assert.False(reference.IsLoaded);

        var station = ada.HomeStation!;
        Assert.True(reference.IsLoaded);
        Assert.Equal("S1", station.Code);

        var residents = Context(session).Entry(station).Collection(s => s.Residents);
        Assert.False(residents.IsLoaded);
        Assert.Equal(2, station.Residents.Count);
        Assert.True(residents.IsLoaded);
    }

    [Fact]
    public void Associations_CanBeLoadedEagerly()
    {
        Station station;
        using (var session = NewSession())
        {
            station = session.Query<Station>().Include(s => s.Residents).Single();
            Assert.True(Context(session).Entry(station).Collection(s => s.Residents).IsLoaded);
        }

        // Still usable after the session is gone, because nothing is left to load.
        Assert.Equal(2, station.Residents.Count);
        Assert.All(station.Residents, c => Assert.Same(station, c.HomeStation));
    }

    [Fact]
    public void EagerLoading_SpansSeveralAssociations()
    {
        // Each query in its own session, so nothing is filled in by entities another query already tracks.
        Region region;
        using (var session = NewSession())
            region = session.Query<Region>().Include(r => r.Stations).ThenInclude(s => s.Residents).Single();

        Contact ada;
        using (var session = NewSession())
            ada = session.Query<Contact>().Include(c => c.HomeStation).ThenInclude(s => s!.Region).Single(c => c.Name == "Ada");

        Station station;
        using (var session = NewSession())
            station = session.Query<Station>().Include(s => s.Region).Include(s => s.Residents).Single();

        // All sessions are gone, so any navigation that was not loaded eagerly would throw here.
        Assert.Equal(["Ada", "Bob"], Assert.Single(region.Stations).Residents.Select(c => c.Name).Order());
        Assert.Equal("North", ada.HomeStation!.Region!.Name);
        Assert.Equal(("North", 2), (station.Region!.Name, station.Residents.Count));
    }

    [Fact]
    public void SettingAnUnloadedReference_StillChangesIt()
    {
        using (var session = NewSession())
        {
            var ada = session.Query<Contact>().Single(c => c.Name == "Ada");
            Assert.False(Context(session).Entry(ada).Reference(c => c.HomeStation).IsLoaded);

            ada.HomeStation = null;                      // not loaded yet: must not look like "already null"
            session.Commit();
        }

        using (var session = NewSession())
        {
            Assert.Null(session.Query<Contact>().Include(c => c.HomeStation).Single(c => c.Name == "Ada").HomeStation);
            Assert.Equal("Bob", Assert.Single(session.Query<Station>().Include(s => s.Residents).Single().Residents).Name);
        }
    }

    [Fact]
    public void SettingAReference_DoesNotLoadTheCollections_AndTheyLoadWithTheChange()
    {
        using (var session = NewSession())
        {
            var other = session.Broker.Create<Station>();
            other.Code = "S2";
            session.Commit();
        }

        using (var session = NewSession())
        {
            var ada = session.Query<Contact>().Single(c => c.Name == "Ada");
            var (s1, s2) = (ada.HomeStation!, session.Query<Station>().Single(s => s.Code == "S2"));
            var (old, added) = (Context(session).Entry(s1).Collection(s => s.Residents), Context(session).Entry(s2).Collection(s => s.Residents));

            ada.HomeStation = s2;

            Assert.False(old.IsLoaded);                                  // neither station read all of its residents
            Assert.False(added.IsLoaded);
            Assert.Equal(["Bob"], s1.Residents.Select(c => c.Name));      // loaded later, with the unsaved change
            Assert.Equal(["Ada"], s2.Residents.Select(c => c.Name));
            Assert.Same(s2, ada.HomeStation);
            session.Commit();
        }

        using (var session = NewSession())
            Assert.Equal("S2", session.Query<Contact>().Include(c => c.HomeStation).Single(c => c.Name == "Ada").HomeStation!.Code);
    }

    [Fact]
    public void LazyLoadAfterSessionEnded_Throws()
    {
        Contact ada;
        using (var session = NewSession())
            ada = session.Query<Contact>().Single(c => c.Name == "Ada");

        var e = Assert.Throws<InvalidOperationException>(() => ada.HomeStation);
        Assert.Contains("LazyLoadOnDisposedContextWarning", e.Message);
    }

    [Fact]
    public void NewEntitiesWithoutSession_DoNotTryToLoad()
    {
        var station = new Station { Code = "S2" };
        var contact = new Contact { Name = "Cy", HomeStation = station };

        Assert.Same(contact, Assert.Single(station.Residents));
    }

    // ── Pseudo entities ───────────────────────────────────────────────────────

    [Fact]
    public void Projection_ReadsOnlyTheSelectedColumns()
    {
        using var session = NewSession();
        var query = session.Query<Contact>()
            .Where(c => c.Name == "Ada")
            .Select(c => new { c.Name, StationCode = c.HomeStation!.Code });

        Assert.DoesNotContain("Phone", query.ToQueryString());
        Assert.Equal(new { Name = "Ada", StationCode = "S1" }, query.Single());
    }

    private sealed class ContactAtStation
    {
        public string Name { get; set; } = "";
        public string StationCode { get; set; } = "";
    }

    [Fact]
    public void SqlQuery_MapsJoinIntoPseudoEntityAndComposesWithLinq()
    {
        using var session = NewSession();
        var code = "S1";

        var rows = session.SqlQuery<ContactAtStation>($"""
                SELECT c.Name, s.Code AS StationCode
                FROM BaseContact c JOIN ProductStation s ON s.OID = c.HomeStationOID
                WHERE s.Code = {code}
                """)
            .Where(r => r.Name != "Bob")
            .ToList();

        var row = Assert.Single(rows);
        Assert.Equal(("Ada", "S1"), (row.Name, row.StationCode));
    }
}
