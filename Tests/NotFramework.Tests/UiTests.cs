using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Sqlite.Persistence;
using Not.Web;
using Sample.Base;
using Sample.Product;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Drives the UI endpoints over the generated sample model and its UI declaration.</summary>
public sealed class UiTests : IAsyncLifetime
{
    private readonly SqliteMemoryDatabase _db = new();
    private readonly List<WebApplication> _apps = [];
    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory();
    private int _stationOid, _bareStationOid, _adaOid;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var app in _apps)
            await app.DisposeAsync();
        _db.Dispose();
        _files.Delete(recursive: true);
    }

    /// <summary>Starts a server over the shared database, serving <paramref name="source"/> (default: the compiled UI).</summary>
    private async Task<HttpClient> Start(UiSource? source = null, Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddNotFramework<ProductModel>(o => _db.Configure(o));
        builder.Services.AddNotLayers<ProductLayers>();
        builder.Services.AddNotUi(source ?? UiSource.FromJson(ProductUi.Json));
        configure?.Invoke(builder.Services);
        var app = builder.Build();
        app.UseNotLanguages();
        app.MapNotUi();
        if (_apps.Count == 0)
            using (var scope = app.Services.CreateScope())
                scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();   // before the known objects
        await app.StartAsync();
        _apps.Add(app);

        if (_apps.Count == 1)
            Seed(app);
        return app.GetTestClient();
    }

    private UiRepository Repository => _apps[0].Services.GetRequiredService<UiRepository>();

    private void Seed(WebApplication app)
    {
        using var session = app.Services.GetRequiredService<ISessionFactory>().Create();
        var region = session.Broker.Create<Region>();
        region.Name = "North";
        var station = session.Broker.Create<Station>();
        station.Code = "S1";
        station.Region = region;
        var bare = session.Broker.Create<Station>();
        bare.Code = "S2";
        var ada = session.Broker.Create<Contact>();
        ada.Name = "Ada";
        ada.Phone = "123";
        ada.HomeStation = station;
        var bob = session.Broker.Create<Contact>();
        bob.Name = "Bob";
        bob.Phone = "456";
        session.Commit();
        (_stationOid, _bareStationOid, _adaOid) = (station.OID, bare.OID, ada.OID);
    }

    private static async Task<JsonNode> Get(HttpClient client, string url, string language = "en")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.AcceptLanguage.ParseAdd(language);
        var response = await client.SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    private static IEnumerable<JsonNode> AllFeatures(JsonNode items)
        => items.AsArray().SelectMany(i => (string?)i!["kind"] == "feature" ? [i] : AllFeatures(i["items"]!));

    private static JsonNode Feature(JsonNode form, string name) => AllFeatures(form["items"]!).First(f => (string?)f["name"] == name);

    private static IEnumerable<string?> Names(JsonNode array, string key = "name") => array.AsArray().Select(n => (string?)n![key]);

    private static JsonNode Item(JsonNode array, string name) => array.AsArray().First(n => (string?)n!["name"] == name)!;

    private static async Task<(HttpStatusCode, JsonNode?)> Save(HttpClient client, string url, object values)
    {
        var response = await client.PostAsJsonAsync(url, values);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonNode>());
    }

    // ── Menus ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task MainMenu_HasGroupsCommandsAndReferencedMenusFromAllLayers()
    {
        var client = await Start();

        var items = (await Get(client, "/ui/menu/main", "de"))["items"]!;

        Assert.Equal(["Stammdaten", "Neu", "Sicherheit"], Names(items, "title"));
        var masterData = items[0]!;
        Assert.Equal(["Kontakte", "Bahnhöfe", "Region"], Names(masterData["items"]!, "title"));  // default: the plural of the entity
        Assert.Equal(("database", "person"), ((string?)masterData["icon"], (string?)masterData["items"]![0]!["icon"]));
        Assert.Equal("Ctrl+K", (string?)masterData["items"]![0]!["shortcut"]);      // a later file changed only this of the command
        var open = masterData["items"]![0]!["open"]!;
        Assert.Equal(("Sample.Base.Contact", "complete", "default"), ((string?)open["list"], (string?)open["name"], (string?)open["lookup"]));
        var create = items[1]!["items"]!;
        Assert.Equal(["newStation", "newContact", "shortContacts", "countContacts", "moveResidents"], Names(create));   // the referenced menu's commands in place, by priority
        var newContact = Item(create, "newContact");
        Assert.Equal(("Neuer Kontakt", "Ctrl+N"), ((string?)newContact["title"], (string?)newContact["shortcut"]));
        Assert.Equal(("Sample.Base.Contact", "add", "new"), ((string?)newContact["open"]!["form"], (string?)newContact["open"]!["name"], (string?)newContact["open"]!["oid"]));
        Assert.Equal("Kontakte (kurz)", (string?)Item(create, "shortContacts")["title"]);
    }

    [Fact]
    public async Task EntityMenu_IsFoundByEntity()
    {
        var client = await Start();

        var toolbar = await Get(client, "/ui/menu/toolbar?entity=Contact");

        Assert.Equal(("Sample.Base.Contact", "New contact"), ((string?)toolbar["entity"], (string?)toolbar["items"]![0]!["title"]));
        var main = await Get(client, "/ui/menu/main?entity=Contact");                     // the entity has none: System.Object's
        Assert.Equal("System.Object", (string?)main["entity"]);
        Assert.Equal("System.Object", (string?)(await Get(client, "/ui/menu/main?entity=System.Object"))["entity"]);
    }

    [Theory]
    [InlineData("/ui/menu/nope")]
    [InlineData("/ui/menu/toolbar")]                  // only the entity has one
    [InlineData("/ui/menu/main?entity=Nope")]
    [InlineData("/ui/menu/nope?entity=Contact")]
    public async Task UnknownMenu_IsNotFound(string url)
        => Assert.Equal(HttpStatusCode.NotFound, (await (await Start()).GetAsync(url)).StatusCode);

    // ── Accent ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Me_HasTheAccentOfTheLayers()
    {
        Assert.Null((await Get(await Start(), "/ui/auth/me"))["accent"]);

        var me = await Get(await Start(UiSource.FromJson("""{ "Packages": {}, "Accent": { "": "teal", "dark": "cyan" } }""")), "/ui/auth/me");

        Assert.Equal(("teal", "cyan"), ((string?)me["accent"]![""], (string?)me["accent"]!["dark"]));
    }

    // ── Lists ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task CompleteList_HasColumnsOrderAndReferencesAsText()
    {
        var client = await Start();

        var list = await Get(client, "/ui/list/Contact", "de");

        Assert.Equal(("complete", "Kontakte", 2, true), ((string?)list["list"], (string?)list["title"], (int)list["total"]!, (bool)list["searchable"]!));
        Assert.Equal(["Name", "Telefon", "Heimatbahnhof", "Mandant"], Names(list["columns"]!, "title"));
        Assert.Equal(("reference", "lookup"), ((string?)list["columns"]![2]!["type"], (string?)list["columns"]![2]!["gui"]));
        Assert.Equal(["Ada", "Bob"], Names(list["rows"]!, "text"));   // orderBy: Name
        var ada = list["rows"]![0]!;
        Assert.Equal(("123", "S1"), ((string?)ada["values"]!["Phone"], (string?)ada["values"]!["HomeStation"]!["text"]));
    }

    [Fact]
    public async Task List_SearchesSortsAndPages()
    {
        var client = await Start();

        Assert.Equal(["Bob"], Names((await Get(client, "/ui/list/Contact?q=45"))["rows"]!, "text"));     // Phone, text filter of the default lookup
        Assert.Equal(["Bob", "Ada"], Names((await Get(client, "/ui/list/Contact?orderBy=Name desc"))["rows"]!, "text"));
        var page = await Get(client, "/ui/list/Contact?skip=1&take=1");
        Assert.Equal((2, "Bob"), ((int)page["total"]!, (string?)Assert.Single(page["rows"]!.AsArray())!["text"]));
    }

    [Fact]
    public async Task NamedList_HasItsOwnColumnsAndStyle()
    {
        var client = await Start();

        var list = await Get(client, "/ui/list/Contact?list=short");

        Assert.Equal(["Name", "Phone"], Names(list["columns"]!));
        Assert.Equal((false, 10, "Phone"), ((bool)list["sortable"]!, (int)list["pageSize"]!, (string?)list["groupBy"]![0]));
        Assert.Equal(["Ada", "Bob"], Names(list["rows"]!, "text"));   // grouped by Phone: 123 before 456
    }

    [Fact]
    public async Task List_ColumnsCarryFeatureAndColumnStyles()
    {
        var client = await Start();

        var phone = (await Get(client, "/ui/list/Contact"))["columns"]![1]!;

        Assert.Equal(("+00 000 0000", 120, "phone"), ((string?)phone["style"]!["mask"], (int)phone["style"]!["width"]!, (string?)phone["gui"]));
    }

    [Fact]
    public async Task ControlSource_ComesFromTheNearestLevel()
    {
        var client = await Start();

        var complete = (await Get(client, "/ui/list/Contact"))["columns"]!;
        var shortList = (await Get(client, "/ui/list/Contact?list=short"))["columns"]!;

        string? Source(JsonNode column) => (string?)column["style"]!["control-source"];
        Assert.Equal(("TextBox", "Name"), (Source(complete[0]!), (string?)complete[0]!["title"]));   // the type's (System.String), not its title
        Assert.Equal("PhoneBox", Source(complete[1]!));                                                // the feature's
        Assert.Equal("StationPicker", Source(complete[2]!));                                           // the referenced entity's
        Assert.Equal("Label", Source(shortList[1]!));                                                  // the column's
    }

    [Theory]
    [InlineData("/ui/list/Contact?list=short&orderBy=Name")]           // not sortable
    [InlineData("/ui/list/Contact?orderBy=HomeStation")]               // references cannot be sorted by
    [InlineData("/ui/list/Contact?orderBy=Nope")]
    [InlineData("/ui/list/Contact?take=0")]
    [InlineData("/ui/list/Contact?lookup=search&f.Phone=1")]           // not a filter feature of the lookup
    [InlineData("/ui/list/Contact?lookup=search&f.HomeStation=x")]     // no OID
    [InlineData("/ui/lookup/Contact?f.Name=x")]                        // the default lookup has no filter features
    [InlineData("/ui/lookup/Station?lookup=withRegion&take=0")]
    public async Task InvalidRequests_AreRejected(string url)
        => Assert.Equal(HttpStatusCode.BadRequest, (await (await Start()).GetAsync(url)).StatusCode);

    // ── Forms ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Form_MixesFeaturesSectionsTilesAndTabsInOrder()
    {
        var client = await Start();

        var form = await Get(client, $"/ui/form/Contact/{_adaOid}", "de");

        Assert.Equal(("default", "Kontakt", "Ada", "blue"), ((string?)form["form"], (string?)form["title"], (string?)form["text"], (string?)form["entityStyle"]!["accent"]));
        var items = form["items"]!;
        Assert.Equal(["feature", "section", "feature", "tabs"], Names(items, "kind"));   // the choose shows its branch in its place
        var name = items[0]!;
        Assert.Equal((true, 80, "Ada", "text", 200), ((bool)name["required"]!, (int)name["maxLength"]!, (string?)name["value"], (string?)name["gui"], (int)name["style"]!["width"]!));
        var general = items[1]!;
        Assert.Equal(("general", "Allgemein"), ((string?)general["name"], (string?)general["title"]));
        var phone = general["items"]![0]!;
        Assert.Equal(("+00 000 0000", "left", "phone"),   // feature style + placement style, custom control
            ((string?)phone["style"]!["mask"], (string?)phone["style"]!["title-placement"], (string?)phone["gui"]));
        Assert.Equal(("StationRegion", "North", true), ((string?)items[2]!["name"], (string?)items[2]!["value"], (bool)items[2]!["computed"]!));
        var location = items[3]!["items"]![0]!;
        Assert.Equal(("section", "Heimatbahnhof"), ((string?)location["kind"], (string?)location["title"]));   // title: { ref: HomeStation }
        var tiles = location["items"]!;
        Assert.Equal(["tile", "tile"], Names(tiles, "kind"));
        var summary = tiles[1]!["items"]![0]!;
        Assert.Equal(("add", true), ((string?)summary["ref"], (bool)summary["style"]!["readOnly"]!));
        Assert.Equal(["Name", "Phone", "Summary"], AllFeatures(summary["items"]!).Select(f => (string?)f["name"]));   // the "add" form's items, shown here
        var home = Feature(form, "HomeStation");
        Assert.Equal(("Sample.Product.Station", "S1"), ((string?)home["target"], (string?)home["value"]!["text"]));
    }

    [Fact]
    public async Task NewForm_UsesInitialValuesAndCreatesNothing()
    {
        var client = await Start();

        var contact = await Get(client, "/ui/form/Contact/new?form=add");
        Assert.Equal(("add", null), ((string?)contact["form"], (int?)contact["oid"]));
        Assert.Equal(["Name", "Phone", "Summary"], AllFeatures(contact["items"]!).Select(f => (string?)f["name"]));

        Assert.Equal("NEW", (string?)Feature(await Get(client, "/ui/form/Station/new"), "Code")["value"]);
        Assert.Equal(2, (int)(await Get(client, "/ui/list/Station"))["total"]!);
    }

    [Fact]
    public async Task Form_DefaultsToTheDefaultForm()
    {
        var client = await Start();

        Assert.Equal("default", (string?)(await Get(client, "/ui/form/Contact/new"))["form"]);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/ui/form/Contact/{_adaOid}?form=nope")).StatusCode);
    }

    [Fact]
    public async Task Mobile_ShowsTheAlternativeOfAListOrForm_WhereThereIsOne()
    {
        var client = await Start();

        var form = await Get(client, $"/ui/form/Contact/{_adaOid}?mobile=true");
        Assert.Equal("mobile", (string?)form["form"]);
        Assert.Equal(["Name", "Phone", "HomeStation", "Active"], Names(form["items"]!));
        Assert.Equal("default", (string?)(await Get(client, $"/ui/form/Contact/{_adaOid}?mobile=false"))["form"]);
        Assert.Equal("add", (string?)(await Get(client, "/ui/form/Contact/new?form=add&mobile=true"))["form"]);       // has none

        var list = await Get(client, "/ui/list/Contact?mobile=true");
        Assert.Equal("mobile", (string?)list["list"]);
        Assert.Equal(["Name", "Phone"], Names(list["columns"]!));
        Assert.Equal("complete", (string?)(await Get(client, "/ui/list/Contact"))["list"]);
        var residents = $"/ui/form/Station/{_stationOid}/collection/Residents";
        Assert.Equal("mobile", (string?)(await Get(client, $"{residents}?list=complete&mobile=true"))["list"]);
        Assert.Equal("residents", (string?)(await Get(client, $"{residents}?mobile=true"))["list"]);                  // has none

        // Saved with the form that was shown.
        var (status, saved) = await Save(client, $"/ui/form/Contact/{_adaOid}?form=mobile", new { Phone = "789" });
        Assert.Equal((HttpStatusCode.OK, "mobile"), (status, (string?)saved!["form"]));
    }

    [Fact]
    public async Task Save_CreatesWithOneFormAndUpdatesWithAnother()
    {
        var client = await Start();

        var (created, form) = await Save(client, "/ui/form/Contact/new?form=add", new { name = "Cy", phone = "9" });
        Assert.Equal(HttpStatusCode.Created, created);
        var oid = (int)form!["oid"]!;

        var (updated, _) = await Save(client, $"/ui/form/Contact/{oid}", new { HomeStation = _stationOid });
        Assert.Equal(HttpStatusCode.OK, updated);

        var saved = await Get(client, $"/ui/form/Contact/{oid}");
        Assert.Equal(("Cy", "9", "S1"),
            ((string?)Feature(saved, "Name")["value"], (string?)Feature(saved, "Phone")["value"], (string?)Feature(saved, "HomeStation")["value"]!["text"]));
    }

    [Theory]
    [InlineData("""{ "Name": "" }""", "Name", "Required.")]
    [InlineData("""{ "Name": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx" }""", "Name", "At most 80 characters.")]
    [InlineData("""{ "Nope": 1 }""", "Nope", "Not a feature of this form.")]
    [InlineData("""{ "HomeStation": 999 }""", "HomeStation", "Station 999 does not exist.")]
    public async Task Save_ReturnsErrorsPerFeature(string body, string feature, string error)
    {
        var client = await Start();

        var response = await client.PostAsync($"/ui/form/Contact/{_adaOid}",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (string?)(await response.Content.ReadFromJsonAsync<JsonNode>())!["errors"]![feature]![0]);
    }

    [Theory]
    [InlineData("""{ "Name": "" }""", "Name", "Pflichtfeld.")]
    [InlineData("""{ "Name": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx" }""", "Name", "Höchstens 80 Zeichen.")]
    [InlineData("""{ "HomeStation": 999 }""", "HomeStation", "Station 999 existiert nicht.")]
    public async Task Save_ErrorsComeInTheRequestsLanguage(string body, string feature, string error)
    {
        var client = await Start();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/ui/form/Contact/{_adaOid}")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.AcceptLanguage.ParseAdd("de");

        var response = await client.SendAsync(request);

        Assert.Equal(error, (string?)(await response.Content.ReadFromJsonAsync<JsonNode>())!["errors"]![feature]![0]);
    }

    [Fact]
    public void Messages_HaveEnglishDefaultsWithoutAUi()
        => Assert.Equal("At most 5 characters.", new UiRepository(UiSource.FromJson("{}"), new LookupFilters()).GetMessage(UiMessages.MaxLength, 5));

    [Fact]
    public async Task Save_RefusesReferencesOutsideTheFeaturesLookupFilter()
    {
        var client = await Start();

        var (status, problem) = await Save(client, $"/ui/form/Contact/{_adaOid}", new { HomeStation = _bareStationOid });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal($"Station {_bareStationOid} is not one of the choices.", (string?)problem!["errors"]!["HomeStation"]![0]);
    }

    [Fact]
    public async Task EditAdd_AllowsEditingOnlyWhileNew()
    {
        var client = await Start();

        Assert.False((bool)Feature(await Get(client, "/ui/form/Station/new"), "Code")["readOnly"]!);
        Assert.True((bool)Feature(await Get(client, $"/ui/form/Station/{_stationOid}"), "Code")["readOnly"]!);
        var (status, problem) = await Save(client, $"/ui/form/Station/{_stationOid}", new { Code = "X" });
        Assert.Equal((HttpStatusCode.BadRequest, "This feature is read-only."), (status, (string?)problem!["errors"]!["Code"]![0]));
    }

    [Fact]
    public async Task Delete_RemovesTheObject()
    {
        var client = await Start();

        var bob = (await Get(client, "/ui/lookup/Contact?q=BO"))["items"]![0]!;
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/ui/form/Contact/{(int)bob["oid"]!}")).StatusCode);
        Assert.Equal(1, (int)(await Get(client, "/ui/list/Contact"))["total"]!);
    }

    // ── Expressions ───────────────────────────────────────────────────────────

    private static async Task<JsonNode> Evaluate(HttpClient client, string url, object values)
    {
        var response = await client.PostAsJsonAsync(url, values);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    [Fact]
    public async Task Form_ShowsWhatItsConditionsAllow_AndEvaluatesUnsavedValues()
    {
        var client = await Start();

        var saved = await Get(client, $"/ui/form/Contact/{_adaOid}");
        Assert.True((bool)saved["dynamic"]!);
        Assert.DoesNotContain("Birthday", AllFeatures(saved["items"]!).Select(f => (string?)f["name"]));   // visibility-condition: Active

        var active = await Evaluate(client, $"/ui/form/Contact/{_adaOid}/evaluate", new { Active = true, HomeStation = (int?)null });
        var features = AllFeatures(active["items"]!).Select(f => (string?)f["name"]).ToList();
        Assert.Contains("Birthday", features);
        Assert.Equal("Ada (-)", (string?)Feature(active, "Summary")["value"]);         // choose: else branch, computed from unsaved values
        Assert.DoesNotContain("StationRegion", features);

        Assert.Equal("S1", (string?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "HomeStation")["value"]!["text"]);   // nothing saved
    }

    [Fact]
    public async Task Save_RefusesWhatConditionsHide_AndCustomFeatures()
    {
        var client = await Start();

        var (hidden, problem) = await Save(client, $"/ui/form/Contact/{_adaOid}", new { Birthday = "1999-01-01T00:00:00" });
        Assert.Equal((HttpStatusCode.BadRequest, "This feature is read-only."), (hidden, (string?)problem!["errors"]!["Birthday"]![0]));
        var (computed, error) = await Save(client, $"/ui/form/Contact/{_adaOid}", new { Summary = "x" });
        Assert.Equal((HttpStatusCode.BadRequest, "This feature is read-only."), (computed, (string?)error!["errors"]!["Summary"]![0]));

        var (shown, _) = await Save(client, $"/ui/form/Contact/{_adaOid}", new { Active = true, Birthday = "1999-01-01T00:00:00" });   // shown once Active is set
        Assert.Equal(HttpStatusCode.OK, shown);
    }

    [Fact]
    public async Task List_ComputesCustomFeaturesInTheDatabase_AndSortsAndFiltersByThem()
    {
        var client = await Start();

        var list = await Get(client, "/ui/list/Contact?list=overview");
        var sorted = await Get(client, "/ui/list/Contact?list=overview&orderBy=Summary%20desc");
        var filtered = await Get(client, "/ui/list/Contact?list=overview&lookup=search&f.StationRegion=nor");

        Assert.Equal(["Name", "Summary", "StationRegion", "HomeStation"], Names(list["columns"]!));
        Assert.Equal("S1", (string?)list["rows"]![0]!["values"]!["HomeStation"]!["text"]);   // a reference column next to computed ones
        Assert.True((bool)list["columns"]![1]!["computed"]!);
        var (ada, bob) = (list["rows"]![0]!["values"]!, list["rows"]![1]!["values"]!);
        Assert.Equal(("Ada (S1)", "North"), ((string?)ada["Summary"], (string?)ada["StationRegion"]));
        Assert.Equal(("Bob (-)", null), ((string?)bob["Summary"], (string?)bob["StationRegion"]));   // np: no station, no region
        Assert.Equal(["Bob", "Ada"], Names(sorted["rows"]!, "text"));
        Assert.Equal(["Ada"], Names(filtered["rows"]!, "text"));
        Assert.False((bool)filtered["filters"]![2]!["readOnly"]!);
    }

    [Fact]
    public async Task CustomFeature_WithoutAutoUpdate_DoesNotMakeAFormDynamic()
    {
        var client = await Start(FilesSource());

        var add = await Get(client, $"/ui/form/Contact/{_adaOid}?form=add");
        Assert.False((bool)add["dynamic"]!);
        Assert.Equal(("Ada (S1)", false), ((string?)Feature(add, "Summary")["value"], (bool)Feature(add, "Summary")["style"]!["auto-update"]!));

        Edit("product.ui.yaml", "{ feature: Summary, style: { auto-update: false } }", "{ feature: Summary }");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);
        Assert.True((bool)(await Get(client, $"/ui/form/Contact/{_adaOid}?form=add"))["dynamic"]!);
    }

    [Fact]
    public async Task Expressions_UseOtherCustomFeaturesAndTheSession()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "expression: np(HomeStation.Region.Name)", "expression: 'np(HomeStation.Region.Name) + \" / \" + Summary'");
        Edit("product.ui.yaml", "visibility-condition: Active", "visibility-condition: Active && session.Broker != null");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);

        var ada = (await Get(client, "/ui/list/Contact?list=overview"))["rows"]![0]!["values"]!;
        var active = await Evaluate(client, $"/ui/form/Contact/{_adaOid}/evaluate", new { Active = true });

        Assert.Equal("North / Ada (S1)", (string?)ada["StationRegion"]);
        Assert.Contains("Birthday", AllFeatures(active["items"]!).Select(f => (string?)f["name"]));
    }

    [Fact]
    public async Task Reload_RejectsCustomFeaturesThatReferToEachOther()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "expression: np(HomeStation.Region.Name)", "expression: Summary");
        Edit("product.ui.yaml", "expression: 'Name + \" (\" + (HomeStation == null ? \"-\" : HomeStation.Code) + \")\"'", "expression: StationRegion");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("refer to each other in a circle: StationRegion -> Summary -> StationRegion", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reload_RejectsAnExpressionThatDoesNotParse()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "visibility-condition: Active", "visibility-condition: Activ");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("expression 'Activ' does not work", await response.Content.ReadAsStringAsync());
    }

    // ── Workflows ─────────────────────────────────────────────────────────────

    private static async Task<(HttpStatusCode Status, JsonNode? Body)> Post(HttpClient client, string url, object? body = null)
    {
        var response = body == null ? await client.PostAsync(url, null) : await client.PostAsJsonAsync(url, body);
        return (response.StatusCode, response.Content.Headers.ContentLength == 0 ? null : await response.Content.ReadFromJsonAsync<JsonNode>());
    }

    private static async Task<JsonNode> Answer(HttpClient client, JsonNode asked, object? answer)
    {
        var (status, body) = await Post(client, $"/ui/workflow/run/{(string?)asked["run"]}", new { answer });
        Assert.True(status == HttpStatusCode.OK, $"{status}: {body}");
        return body!;
    }

    private static JsonNode Command(JsonNode menu, string name) => menu["items"]!.AsArray().Single(i => (string?)i!["name"] == name)!;

    [Fact]
    public async Task Workflow_AsksFirst_AndKeepsOnlyWhatItSaves()
    {
        var client = await Start();
        var toolbar = $"/ui/menu/toolbar?entity=Contact&oid={_adaOid}";
        Assert.False((bool)Command(await Get(client, toolbar), "deactivate")["available"]!);           // condition: Active
        Assert.Equal(HttpStatusCode.Conflict, (await Post(client, $"/ui/workflow/Contact/deactivate?oid={_adaOid}")).Status);
        await Save(client, $"/ui/form/Contact/{_adaOid}", new { Active = true });
        var command = Command(await Get(client, toolbar), "deactivate");
        Assert.Equal((true, "Sample.Base.Contact", true), ((bool)command["available"]!, (string?)command["run"]!["entity"], (bool)command["run"]!["forObject"]!));

        var (_, asked) = await Post(client, $"/ui/workflow/Contact/deactivate?oid={_adaOid}");
        Assert.Equal(("question", "Deactivate Ada? The home station is removed too.", "Yes"),
            ((string?)asked!["ask"]!["kind"], (string?)asked["ask"]!["text"], (string?)asked["ask"]!["buttons"]!["yes"]));
        Assert.True((bool)(await Answer(client, asked, false))["cancelled"]!);   // "no" ends it

        (_, asked) = await Post(client, $"/ui/workflow/Contact/deactivate?oid={_adaOid}");
        var told = await Answer(client, asked!, true);
        Assert.Equal(("message", "Ada is not active any more."), ((string?)told["ask"]!["kind"], (string?)told["ask"]!["text"]));
        var done = await Answer(client, told, null);
        Assert.Equal((true, true), ((bool)done["done"]!, (bool)done["saved"]!));

        var ada = await Get(client, $"/ui/form/Contact/{_adaOid}");
        Assert.Equal((false, null), ((bool?)Feature(ada, "Active")["value"], Feature(ada, "HomeStation")["value"]));   // what Contact.Deactivate() did
    }

    [Fact]
    public async Task Workflow_LetsTheUserChooseFromALookup()
    {
        var client = await Start();
        var bob = (int)(await Get(client, "/ui/lookup/Contact?q=BO"))["items"]![0]!["oid"]!;

        var (_, asked) = await Post(client, $"/ui/workflow/Contact/moveHome?oid={bob}");
        Assert.Equal(("selectObject", "Sample.Product.Station", "withRegion"),
            ((string?)asked!["ask"]!["kind"], (string?)asked["ask"]!["entity"], (string?)asked["ask"]!["lookup"]));
        var (refused, problem) = await Post(client, $"/ui/workflow/run/{(string?)asked["run"]}", new { answer = _bareStationOid });
        Assert.Equal((HttpStatusCode.BadRequest, $"Station {_bareStationOid} is not one of the choices."), (refused, (string?)problem!["detail"]));
        var question = await Answer(client, asked, _stationOid);                                    // the run still waits
        Assert.Equal("Move Bob to S1?", (string?)question["ask"]!["text"]);
        Assert.True((bool)(await Answer(client, question, true))["saved"]!);

        var moved = await Get(client, $"/ui/form/Contact/{bob}");
        Assert.Equal(("S1", true), ((string?)Feature(moved, "HomeStation")["value"]!["text"], (bool?)Feature(moved, "Active")["value"]));
    }

    [Fact]
    public async Task Workflow_ForNoObject_CallsAModuleService_AndCanBeCancelled()
    {
        var client = await Start();
        var command = Command((await Get(client, "/ui/menu/extras")), "countContacts");
        Assert.Equal(("System.Object", false, true), ((string?)command["run"]!["entity"], (bool)command["run"]!["forObject"]!, (bool)command["available"]!));

        var (_, asked) = await Post(client, "/ui/workflow/System.Object/countContacts");
        Assert.Equal("There are 2 contacts.", (string?)asked!["ask"]!["text"]);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/ui/workflow/run/{(string?)asked["run"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, $"/ui/workflow/run/{(string?)asked["run"]}", new { answer = (object?)null })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, "/ui/workflow/System.Object/nope")).Status);
    }

    [Fact]
    public async Task Workflow_ThatFails_StopsWithoutSaving()
    {
        var client = await Start(FilesSource());
        Edit("product.workflows.yaml", "- script: context.Deactivate()", "- script: context.Deactivate()\n              - script: 1 / (Name.Length - 3)");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);
        await Save(client, $"/ui/form/Contact/{_adaOid}", new { Active = true });

        var (_, asked) = await Post(client, $"/ui/workflow/Contact/deactivate?oid={_adaOid}");
        var (status, problem) = await Post(client, $"/ui/workflow/run/{(string?)asked!["run"]}", new { answer = true });

        Assert.Equal((HttpStatusCode.BadRequest, "Workflow 'deactivate' stopped: Attempted to divide by zero."), (status, (string?)problem!["detail"]));
        Assert.True((bool?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "Active")["value"]);   // Deactivate() was not saved
    }

    [Fact]
    public async Task Reload_RejectsAWorkflowThatDoesNotWork()
    {
        var client = await Start(FilesSource());
        Edit("product.workflows.yaml", "script: context.Deactivate()", "script: context.Retire()");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Workflow 'deactivate' of 'Sample.Base.Contact', step 2: expression 'context.Retire()' does not work", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Workflow_EditsAViewModelInADialog()
    {
        var client = await Start();
        var move = "Sample.Product.ResidentsMove";
        var (_, asked) = await Post(client, "/ui/workflow/System.Object/moveResidents");
        var form = asked!["ask"]!["form"]!;
        Assert.Equal(("editForm", move, "Move residents", null), ((string?)asked["ask"]!["kind"], (string?)form["entity"], (string?)form["title"], (int?)form["oid"]));
        Assert.True((bool)Feature(form, "OnlyActive")["value"]!);                                    // its initial value
        Assert.True((bool)Feature(form, "From")["required"]!);
        var url = $"/ui/workflow/run/{(string?)asked["run"]}";
        async Task<(HttpStatusCode Status, JsonNode? Body)> Send(object? answer, bool acceptWarnings = false) => await Post(client, url, new { step = 1, answer, acceptWarnings });

        // Its references are chosen as those of an entity.
        Assert.Equal(["S1", "S2"], (await Get(client, $"/ui/lookup/{move}/To"))["items"]!.AsArray().Select(i => (string?)i!["text"]));
        // Unsaved values show in the form, and are gone again.
        var (_, evaluated) = await Post(client, url + "/evaluate", new { step = 1, values = new { From = _stationOid, OnlyActive = false } });
        Assert.Equal((1, "S1"), ((int)Feature(evaluated!, "Residents")["value"]!, (string?)Feature(evaluated!, "From")["value"]!["text"]));
        (_, evaluated) = await Post(client, url + "/evaluate", new { step = 1, values = new { } });
        Assert.Equal((0, null), ((int)Feature(evaluated!, "Residents")["value"]!, Feature(evaluated!, "From")["value"]));

        // What does not fit is refused at its feature; the run waits still.
        var (status, problem) = await Send(new { From = _stationOid });
        Assert.Equal((HttpStatusCode.BadRequest, "Required."), (status, (string?)problem!["errors"]!["To"]![0]));
        (status, problem) = await Send(new { From = _stationOid, To = _stationOid });
        Assert.Equal((HttpStatusCode.BadRequest, "Choose another station."), (status, (string?)problem!["errors"]!["To"]![0]));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(new { From = _stationOid, To = 999 })).Status);
        var values = new { From = _stationOid, To = _bareStationOid, OnlyActive = false };
        (status, problem) = await Send(values);
        Assert.Equal((HttpStatusCode.Conflict, "To: The station has no region."), (status, (string?)problem!["warnings"]![0]));

        // Confirmed: it lives on through the next questions, its stations with it.
        (_, asked) = await Send(values, acceptWarnings: true);
        Assert.Equal("Move 1 residents from S1 to S2?", (string?)asked!["ask"]!["text"]);
        var told = await Answer(client, asked, true);
        Assert.Equal("1 residents live in S2 now.", (string?)told["ask"]!["text"]);
        Assert.True((bool)(await Answer(client, told, null))["saved"]!);
        Assert.Equal("S2", (string?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "HomeStation")["value"]!["text"]);

        (_, asked) = await Post(client, "/ui/workflow/System.Object/moveResidents");
        Assert.True((bool)(await Answer(client, asked!, null))["cancelled"]!);

        // It is no entity: no list, no form or lookup of its own.
        foreach (var path in new[] { $"list/{move}", $"form/{move}/new", $"lookup/{move}" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/ui/{path}")).StatusCode);
    }

    [Fact]
    public async Task Workflow_EditsAnEntityInADialog_AndSavesItOnlyWithAStep()
    {
        var (client, watch) = await StartWithWorkflow("""
            - editForm: { form: add }
            - create: { entity: Sample.Product.Region, variable: region }
            - editForm: { object: region }
            - question: { text: "{0}, {1}?", args: [Phone, region.Name] }
            - save: {}
            """);
        async Task<JsonNode> Begin()
        {
            var (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
            Assert.Equal((_adaOid, "Ada"), ((int?)asked!["ask"]!["form"]!["oid"], (string?)Feature(asked["ask"]!["form"]!, "Name")["value"]));
            Assert.True(watch.AllClosed);
            var next = await Answer(client, asked, new { Phone = "555" });
            Assert.Null(next["ask"]!["form"]!["oid"]);
            var question = await Answer(client, next, new { Name = "West" });
            Assert.Equal("555, West?", (string?)question["ask"]!["text"]);
            return question;
        }
        async Task<string?> Phone() => (string?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "Phone")["value"];

        Assert.True((bool)(await Answer(client, await Begin(), false))["cancelled"]!);
        Assert.Equal("123", await Phone());
        Assert.True((bool)(await Answer(client, await Begin(), true))["saved"]!);
        Assert.Equal("555", await Phone());
        using var check = _apps[0].Services.GetRequiredService<ISessionFactory>().Create();
        Assert.Equal(1, check.Query<Region>().Count(r => r.Name == "West"));
    }

    [Fact]
    public async Task Workflow_KeepsWhatTheConstructorOfAViewModelSet_WhileItWaits()
    {
        var (client, _) = await StartWithWorkflow("""
            - set: { variable: move, value: ResidentsMove(context) }
            - editForm: { object: move }
            - set: { object: move.StartedFor, feature: Phone, value: '"555"' }
            - save: {}
            """);
        var (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        Assert.Equal("S1", (string?)Feature(asked!["ask"]!["form"]!, "From")["value"]!["text"]);

        var (_, ended) = await Post(client, $"/ui/workflow/run/{(string?)asked["run"]}",
            new { step = 1, answer = new { From = _stationOid, To = _bareStationOid }, acceptWarnings = true });

        Assert.True((bool)ended!["saved"]!);
        // The contact of the new session, not the one of the closed session: its change is saved.
        Assert.Equal("555", (string?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "Phone")["value"]);
    }

    [Fact]
    public async Task Workflow_CreatesAViewModel_WithTheConstructorOfItsArguments()
    {
        var (client, _) = await StartWithWorkflow("""
            - create: { entity: Sample.Product.ResidentsMove, arguments: { station: context.HomeStation }, variable: move }
            - editForm: { object: move }
            """);
        var (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        var form = asked!["ask"]!["form"]!;
        Assert.Equal("S1", (string?)Feature(form, "From")["value"]!["text"]);
        Assert.False((bool)Feature(form, "OnlyActive")["value"]!);   // the constructor's value, not the initial one of the UI
    }

    [Fact]
    public async Task Start_RejectsAnArgumentOfAnotherType()
        => Assert.Contains("step 1, argument 'station': expression 'Name' does not work", (await Assert.ThrowsAsync<Not.Schema.ModelDefinitionException>(
            () => StartWithWorkflow("- create: { entity: Sample.Product.ResidentsMove, arguments: { station: Name }, variable: move }"))).Message);

    /// <summary>A view model with objects in a field of its own.</summary>
    public sealed class MovePlan : Not.Core.Model.IViewModel
    {
        private readonly List<Contact> _contacts = [];
        public int Count() => _contacts.Count;
    }

    [Fact]
    public async Task Start_RejectsAViewModelWithAListOfObjects_ThatWouldHaveToWait()
    {
        UiExpressions.AllowMethodsOf([typeof(MovePlan)]);
        var error = await Assert.ThrowsAsync<Not.Schema.ModelDefinitionException>(() => StartWithWorkflow("""
            - set: { variable: plan, value: MovePlan() }
            - question: { text: "Go on?" }
            - message: { text: "{0}", args: [plan.Count()] }
            """));
        Assert.Contains("variable 'plan' holds a MovePlan, which cannot be kept", error.Message);
    }

    [Theory]
    [InlineData("- editForm: { form: nope }", "step 1: 'Contact' has no form 'nope' to edit")]
    [InlineData("- editForm: { object: Name }", "'Name' is no object of the model")]
    [InlineData("- create: { entity: Sample.Product.ResidentsMove, variable: move }\n- delete: { object: move }", "'move' is no object of the model")]
    [InlineData("- create: { entity: Sample.Product.ResidentsMove, variable: move }\n- showForm: { object: move }", "'move' is no object of the model")]
    public async Task Start_RejectsAFormThatCannotBeEdited(string steps, string error)
        => Assert.Contains(error, (await Assert.ThrowsAsync<Not.Schema.ModelDefinitionException>(() => StartWithWorkflow(steps))).Message);

    /// <summary>Counts the sessions in use and the objects that came into one as new.</summary>
    private sealed class Watch(ISessionFactory? inner = null) : ISessionFactory, ICommitInterceptor
    {
        public List<ISession> Sessions { get; } = [];
        public List<string> New { get; } = [];
        public ISessionFactory? Inner { get; set; } = inner;

        public ISession Create()
        {
            var session = Inner!.Create();
            Sessions.Add(session);
            return session;
        }

        public ISession CreateSystem() => Inner!.CreateSystem();
        public void Committing(ISession session, Func<IReadOnlyList<CommitChange>> changes) { }
        public void Created(ISession session, Not.Core.Model.BusinessObject item) => New.Add(item.GetType().Name);
        public bool AllClosed => Sessions.All(s => Assert.ThrowsAny<Exception>(() => s.Query<Contact>().Count()) is ObjectDisposedException);
    }

    /// <summary>A server with one more workflow of Contact, "test", with these steps.</summary>
    private async Task<(HttpClient Client, Watch Watch)> StartWithWorkflow(string steps, Action<IServiceCollection>? configure = null)
    {
        var watch = new Watch();
        var source = FilesSource();
        Edit("product.workflows.yaml", "          - name: moveHome\n", "          - name: test\n            steps:\n"
            + string.Concat(steps.ReplaceLineEndings("\n").Split('\n').Select(line => $"              {line}\n")) + "          - name: moveHome\n");
        source.Reload(_ => { });
        var client = await Start(source, services =>
        {
            services.AddSingleton<ISessionFactory>(p => { watch.Inner = ActivatorUtilities.CreateInstance<SessionFactory>(p); return watch; });
            services.AddSingleton<ICommitInterceptor>(watch);
            configure?.Invoke(services);
        });
        watch.Sessions.Clear();
        watch.New.Clear();
        return (client, watch);
    }

    private const string BranchSteps = """
        - set: { feature: Phone, value: '"777"' }
        - create: { entity: Sample.Product.Region, variable: region }
        - set: { object: region, feature: Name, value: '"West"' }
        - set: { object: region, feature: Description, value: '"By the sea"' }
        - create: { entity: Sample.Product.Station, variable: station }
        - set: { object: station, feature: Code, value: '"W1"' }
        - set: { object: station, feature: Region, value: region }
        - set: { feature: HomeStation, value: station }
        - service: { type: Sample.Product.ContactService, variable: contacts }
        - set: { variable: count, value: contacts.Count(session) }
        - question: { text: "Open {0} of {1}?", args: [station.Code, station.Region.Name], variable: sure }
        - question: { text: "Really, for {0} ({1})?", args: [Name, HomeStation.Region.Name], variable: sure }
        - save: {}
        - message: { text: "{0} moved; there were {1}, now {2}.", args: [Name, count, contacts.Count(session)] }
        """;

    [Fact]
    public async Task Workflow_HoldsNoSessionWhileItWaits_AndGoesOnWithWhatItDidNotSave()
    {
        var (client, watch) = await StartWithWorkflow(BranchSteps);

        var (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        Assert.Equal("Open W1 of West?", (string?)asked!["ask"]!["text"]);
        Assert.True(watch.Sessions.Count == 1 && watch.AllClosed);
        Assert.Equal("S1", (string?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "HomeStation")["value"]!["text"]);

        // Meanwhile others work with the same contact, and add one.
        Assert.Equal(HttpStatusCode.OK, (await Save(client, $"/ui/form/Contact/{_adaOid}", new { Name = "Ada L." })).Item1);
        using (var session = _apps[0].Services.GetRequiredService<ISessionFactory>().Create())
        {
            session.Broker.Create<Contact>().Name = "Carl";
            session.Commit();
        }

        asked = await Answer(client, asked, true);
        Assert.Equal("Really, for Ada L. (West)?", (string?)asked["ask"]!["text"]);                  // paused again, still nothing saved
        var told = await Answer(client, asked, true);
        Assert.Equal("Ada L. moved; there were 2, now 3.", (string?)told["ask"]!["text"]);           // the first count did not run again
        Assert.Equal(["Region", "Station", "Contact"], watch.New.Where(name => name != "AuditEntry"));   // nor did the created events
        var sessions = watch.Sessions.Count;
        Assert.Equal((true, true), ((bool)(await Answer(client, told, null))["done"]!, watch.AllClosed));
        Assert.Equal(sessions, watch.Sessions.Count);                                                // nothing left to do: no session for it

        using var check = _apps[0].Services.GetRequiredService<ISessionFactory>().Create();
        var ada = check.Query<Contact>().Single(c => c.OID == _adaOid);
        Assert.Equal(("Ada L.", "777", "W1", "West", "By the sea"),
            (ada.Name, ada.Phone, ada.HomeStation!.Code, ada.HomeStation.Region!.Name, ada.HomeStation.Region.Description[""]));   // English is the default
        Assert.Equal((1, 1), (check.Query<Region>().Count(r => r.Name == "West"), check.Query<Station>().Count(s => s.Code == "W1")));
    }

    [Fact]
    public async Task Workflow_KeepsADeletion_AndAnEmptiedReference_WhileItWaits()
    {
        var (client, _) = await StartWithWorkflow("""
            - set: { variable: home, value: HomeStation }
            - set: { feature: HomeStation, value: "null" }
            - delete: { object: home }
            - question: { text: "{0}?", args: [home.Code] }
            - save: {}
            """);

        var (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        Assert.Equal("S1?", (string?)asked!["ask"]!["text"]);
        Assert.True((bool)(await Answer(client, asked, true))["saved"]!);

        using var session = _apps[0].Services.GetRequiredService<ISessionFactory>().Create();
        Assert.Null(session.Query<Contact>().Single(c => c.OID == _adaOid).HomeStation);
        Assert.Equal(["S2"], session.Query<Station>().Select(s => s.Code));
    }

    [Fact]
    public async Task Workflow_ChangesOnlyTheLanguageItSet()
    {
        var (client, _) = await StartWithWorkflow("""
            - set: { variable: region, value: HomeStation.Region }
            - set: { object: region, feature: Description, value: '"English"' }
            - question: { text: "?" }
            - save: {}
            """);
        void Describe(string language, string text)
        {
            using var session = _apps[0].Services.GetRequiredService<ISessionFactory>().Create();
            session.Query<Region>().Single().Description[language] = text;
            session.Commit();
        }
        Describe("de", "Alt");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/ui/workflow/Contact/test?oid={_adaOid}");
        request.Headers.AcceptLanguage.ParseAdd("en");
        var asked = (await (await client.SendAsync(request)).Content.ReadFromJsonAsync<JsonNode>())!;
        Describe("de", "Neu");
        await Answer(client, asked, true);

        using var check = _apps[0].Services.GetRequiredService<ISessionFactory>().Create();
        var description = check.Query<Region>().Single().Description;
        Assert.Equal(("Neu", "English"), (description["de"], description[""]));
    }

    [Fact]
    public async Task Workflow_TakesAnAnswerSentTwiceOnlyOnce()
    {
        var (client, _) = await StartWithWorkflow("""
            - question: { text: First? }
            - question: { text: Second? }
            - set: { feature: Phone, value: '"777"' }
            - save: {}
            """);
        var (_, first) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        var url = $"/ui/workflow/run/{(string?)first!["run"]}";
        var answer = new { step = (int)first["step"]!, answer = true };

        var both = await Task.WhenAll(Post(client, url, answer), Post(client, url, answer));

        Assert.All(both, b => Assert.Equal((HttpStatusCode.OK, "Second?"), (b.Status, (string?)b.Body!["ask"]!["text"])));
        Assert.Equal("123", (string?)Feature(await Get(client, $"/ui/form/Contact/{_adaOid}"), "Phone")["value"]);
        Assert.True((bool)(await Post(client, url, new { step = 2, answer = true })).Body!["saved"]!);
    }

    [Fact]
    public async Task Workflow_EndsWhenItsObjectWasDeleted_OrNobodyAnswers()
    {
        var clock = new Clock();
        var (client, _) = await StartWithWorkflow("""
            - question: { text: Sure? }
            - set: { feature: Phone, value: '"777"' }
            - save: {}
            """, services => services.AddSingleton<TimeProvider>(clock));

        // Nobody answers: forgotten by the timer, not only refused (the clock goes back for that).
        var (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        clock.Now += TimeSpan.FromMinutes(16);
        clock.Tick();
        clock.Now -= TimeSpan.FromMinutes(16);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, $"/ui/workflow/run/{(string?)asked!["run"]}", new { answer = true })).Status);

        (_, asked) = await Post(client, $"/ui/workflow/Contact/test?oid={_adaOid}");
        using (var session = _apps[0].Services.GetRequiredService<ISessionFactory>().Create())
        {
            session.Broker.Delete(session.Query<Contact>().Single(c => c.OID == _adaOid));
            session.Commit();
        }
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de");
        var (status, problem) = await Post(client, $"/ui/workflow/run/{(string?)asked!["run"]}", new { answer = true });
        Assert.Equal((HttpStatusCode.Conflict, true, "Ein Objekt dieses Vorgangs wurde inzwischen gelöscht. Was noch nicht gespeichert war, ist verloren."),
            (status, (bool)problem!["ended"]!, (string?)problem["detail"]));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(client, $"/ui/workflow/run/{(string?)asked["run"]}", new { answer = true })).Status);
    }

    private sealed class Clock : TimeProvider
    {
        private readonly List<Action> _timers = [];
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
        public void Tick() => _timers.ForEach(t => t());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timers.Add(() => callback(state));
            return new Timer(_ => { }, null, Timeout.Infinite, Timeout.Infinite);
        }
    }

    [Theory]
    [InlineData("question: { text: Sure? }", true)]
    [InlineData("save: {}", false)]        // only the last message waits after it, and nothing follows that
    public async Task Reload_RejectsAVariableThatNeedsTheSession_WhereTheWorkflowGoesOn(string step, bool rejected)
    {
        var client = await Start(FilesSource());
        Edit("product.workflows.yaml", "              - script: context.Deactivate()", $"              - set: {{ variable: all, value: HomeStation.Residents }}\n              - {step}");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(rejected ? HttpStatusCode.BadRequest : HttpStatusCode.NoContent, response.StatusCode);
        if (rejected)
            Assert.Contains("variable 'all' holds a", await response.Content.ReadAsStringAsync());
    }

    // ── Collections ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Form_ShowsACollection_WithWhatTheUserMayDo()
    {
        var client = await Start();

        var residents = Feature(await Get(client, $"/ui/form/Station/{_stationOid}"), "Residents");
        var fresh = Feature(await Get(client, "/ui/form/Station/new"), "Residents");

        Assert.Equal(("collection", "table", "Sample.Base.Contact", true), ((string?)residents["type"], (string?)residents["gui"], (string?)residents["target"], (bool)residents["readOnly"]!));
        var collection = residents["collection"]!;
        Assert.Equal(("residents", true, true, true, "add"),
            ((string?)collection["list"], (bool)collection["add"]!, (bool)collection["edit"]!, (bool)collection["delete"]!, (string?)collection["addForm"]));
        Assert.Equal(("New", "Delete {0}?"), ((string?)collection["texts"]!["new"], (string?)collection["texts"]!["deleteQuestion"]));
        Assert.Null(residents["value"]);                                                           // rows come page by page
        Assert.False((bool)fresh["collection"]!["add"]!);                                           // not for an unsaved station
    }

    [Fact]
    public async Task Collection_ListsTheObjectsThatPointToTheOwner_InTheDatabase()
    {
        var client = await Start();

        var residents = await Get(client, $"/ui/form/Station/{_stationOid}/collection/Residents");
        var none = await Get(client, $"/ui/form/Station/{_bareStationOid}/collection/Residents");

        Assert.Equal("residents", (string?)residents["list"]);
        Assert.Equal(["Name", "Phone", "Active"], Names(residents["columns"]!));
        Assert.Equal(["Ada"], Names(residents["rows"]!, "text"));
        Assert.Equal(1, (int)residents["total"]!);
        Assert.Equal(0, (int)none["total"]!);
        Assert.Equal(["Ada"], Names((await Get(client, $"/ui/form/Station/{_stationOid}/collection/Residents?list=residents&orderBy=Name%20desc"))["rows"]!, "text"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/ui/form/Station/{_stationOid}/collection/Code")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/ui/form/Station/{_stationOid}/collection/Residents?take=0")).StatusCode);
    }

    [Fact]
    public async Task NewObject_OfACollection_PointsToItsOwner()
    {
        var client = await Start();
        var owner = $"parent=Station&parentOid={_bareStationOid}&habitat=Residents";

        var (created, form) = await Save(client, $"/ui/form/Contact/new?form=add&{owner}", new { Name = "Cy" });

        Assert.Equal(HttpStatusCode.Created, created);
        Assert.Equal("S2", (string?)Feature(await Get(client, $"/ui/form/Contact/{(int)form!["oid"]!}"), "HomeStation")["value"]!["text"]);
        Assert.Equal(["Cy"], Names((await Get(client, $"/ui/form/Station/{_bareStationOid}/collection/Residents"))["rows"]!, "text"));
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/ui/form/Contact/new?form=add&parent=Station&parentOid=999&habitat=Residents", new { Name = "Di" })).StatusCode);
    }

    [Fact]
    public async Task CollectionCommands_FollowTheirExpressions()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "delete-command: Code != \"HH\"", "delete-command: Code != \"S1\"\n              add-command: Code == \"S1\"");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);

        var s1 = Feature(await Get(client, $"/ui/form/Station/{_stationOid}"), "Residents")["collection"]!;
        var s2 = Feature(await Get(client, $"/ui/form/Station/{_bareStationOid}"), "Residents")["collection"]!;

        Assert.Equal((true, false), ((bool)s1["add"]!, (bool)s1["delete"]!));
        Assert.Equal((false, true), ((bool)s2["add"]!, (bool)s2["delete"]!));
        Assert.Equal(HttpStatusCode.Conflict,
            (await Save(client, $"/ui/form/Contact/new?form=add&parent=Station&parentOid={_bareStationOid}&habitat=Residents", new { Name = "Di" })).Item1);
        Assert.Equal(HttpStatusCode.Forbidden,                                                   // delete-command: Code != "S1"
            (await client.DeleteAsync($"/ui/form/Contact/{_adaOid}?parent=Station&parentOid={_stationOid}&habitat=Residents")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,                                                    // Ada is no resident of S2
            (await client.DeleteAsync($"/ui/form/Contact/{_adaOid}?parent=Station&parentOid={_bareStationOid}&habitat=Residents")).StatusCode);
    }

    [Fact]
    public async Task CollectionCommands_OfTheFormPlacement_HoldOnTheServerToo()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "              - feature: Residents\n", "              - { feature: Residents, style: { add-command: false } }\n");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);

        Assert.False((bool)Feature(await Get(client, $"/ui/form/Station/{_bareStationOid}"), "Residents")["collection"]!["add"]!);
        Assert.Equal(HttpStatusCode.Conflict,   // the feature allows it, but the only form that shows it does not
            (await Save(client, $"/ui/form/Contact/new?form=add&parent=Station&parentOid={_bareStationOid}&habitat=Residents", new { Name = "Di" })).Item1);
    }

    // ── Rules ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Rules_StopSaving_AtTheirFeatures()
    {
        var client = await Start();

        var (status, problem) = await Save(client, "/ui/form/Station/new", new { Code = "S1" });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("This is already used.", (string?)problem!["errors"]!["Code"]![0]);   // unique: [Code]
        Assert.Equal(HttpStatusCode.Created, (await Save(client, "/ui/form/Station/new", new { Code = "S3" })).Item1);
        var (old, tooOld) = await Save(client, $"/ui/form/Contact/{_adaOid}", new { Active = true, Birthday = "1700-05-01" });
        Assert.Equal((HttpStatusCode.BadRequest, "At least 1/1/1800."), (old, (string?)tooOld!["errors"]!["Birthday"]![0]));
    }

    [Fact]
    public async Task RuleWarnings_StopSaving_UntilTheUserGoesOn()
    {
        var client = await Start();
        var url = $"/ui/form/Contact/{_adaOid}?form=add";

        var (status, problem) = await Save(client, url, new { Phone = "call me" });

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(["Phone: Phone numbers have digits, spaces and + / - only."], problem!["warnings"]!.AsArray().Select(w => (string?)w));
        Assert.Equal("Go on anyway?", (string?)problem["question"]);
        Assert.Equal(HttpStatusCode.OK, (await Save(client, url + "&acceptWarnings=true", new { Phone = "call me" })).Item1);
        Assert.Equal("call me", (string?)Feature(await Get(client, url), "Phone")["value"]);
    }

    [Fact]
    public async Task RulesWhenDeleting_KeepObjectsThatOthersNeed()
    {
        var client = await Start();
        var north = (int)(await Get(client, "/ui/list/Region"))["rows"]![0]!["oid"]!;

        var response = await client.DeleteAsync($"/ui/form/Region/{north}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("North still has", await response.Content.ReadAsStringAsync());   // emptyOnDelete: Stations
    }

    // ── Localized texts ───────────────────────────────────────────────────────

    private static async Task<(HttpStatusCode, JsonNode?)> Save(HttpClient client, string url, object values, string language)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(values) };
        request.Headers.AcceptLanguage.ParseAdd(language);
        var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonNode>());
    }

    [Fact]
    public async Task LocalizedText_IsEditedInEveryLanguage_AndShownInTheCurrentOneWithTheDefaultAsFallback()
    {
        var client = await Start();
        var north = (int)(await Get(client, "/ui/list/Region"))["rows"]![0]!["oid"]!;

        var form = await Get(client, $"/ui/form/Region/{north}", "de");
        var description = Feature(form, "Description");
        Assert.Equal(["", "de"], Names(description["languages"]!, "code"));               // the default, then the configured cultures
        Assert.Equal(["Standard", "DE"], Names(description["languages"]!, "title"));        // the default's title is a message, here in German
        Assert.Equal(("", ""), ((string?)description["value"]![""], (string?)description["value"]!["de"]));

        var (saved, after) = await Save(client, $"/ui/form/Region/{north}", new Dictionary<string, object> { ["Description"] = new Dictionary<string, string> { [""] = "The north", ["de"] = "Der Norden" } }, "de");
        Assert.Equal(HttpStatusCode.OK, saved);
        Assert.Equal(("The north", "Der Norden"), ((string?)Feature(after!, "Description")["value"]![""], (string?)Feature(after!, "Description")["value"]!["de"]));
        Assert.Equal("Der Norden", (string?)(await Get(client, "/ui/list/Region", "de"))["rows"]![0]!["values"]!["Description"]);
        Assert.Equal("The north", (string?)(await Get(client, "/ui/list/Region", "en"))["rows"]![0]!["values"]!["Description"]);

        await Save(client, $"/ui/form/Region/{north}", new { Description = new Dictionary<string, string> { ["de"] = "" } }, "de");   // only the languages sent change
        Assert.Equal("The north", (string?)(await Get(client, "/ui/list/Region", "de"))["rows"]![0]!["values"]!["Description"]);   // not translated: the default

        await Save(client, $"/ui/form/Region/{north}", new { Description = "Up there" }, "fr");    // a single text, in a language not kept: the default
        Assert.Equal("Up there", (string?)Feature(await Get(client, $"/ui/form/Region/{north}"), "Description")["value"]![""]);
    }

    [Fact]
    public async Task LocalizedText_IsCheckedInEveryLanguage()
    {
        var client = await Start();
        var north = (int)(await Get(client, "/ui/list/Region"))["rows"]![0]!["oid"]!;

        var (status, problem) = await Save(client, $"/ui/form/Region/{north}", new { Description = new Dictionary<string, string> { ["de"] = new string('x', 201) } }, "en");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("DE: At most 200 characters.", (string?)problem!["errors"]!["Description"]![0]);
    }

    // ── Events ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Events_RunWhenSaving_OnceTheirPropertiesChanged()
    {
        var client = await Start();
        var url = $"/ui/form/Contact/{_adaOid}";

        var (_, inactive) = await Save(client, url, new { Active = false });
        var (_, back) = await Save(client, url, new { HomeStation = _stationOid });   // Active did not change: the event does not run

        Assert.Null(Feature(inactive!, "HomeStation")["value"]);   // NoStationWhenInactive
        Assert.Equal("S1", (string?)Feature(back!, "HomeStation")["value"]!["text"]);
    }

    [Fact]
    public async Task Events_RunWhenCreatedAndDeleting_AndAreSwitchedOffByName()
    {
        var client = await Start(FilesSource());
        Edit("product.events.yaml", "packages:\n", """
            packages:
              Sample.Product:
                entities:
                  Station:
                    events:
                      - cascadeDelete: Residents

            """);
        Edit("product.events.yaml", "            steps: [{ set: { feature: HomeStation, value: \"null\" } }]\n", """
                        steps: [{ set: { feature: HomeStation, value: "null" } }]
                      - { name: NoStationWhenInactive, enabled: false }
                      - name: StartActive
                        on: created
                        steps: [{ set: { feature: Active, value: "true" } }]

            """);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);

        Assert.True((bool?)Feature(await Get(client, "/ui/form/Contact/new"), "Active")["value"]);   // shown before saving
        var (created, cy) = await Save(client, "/ui/form/Contact/new", new { Name = "Cy" });
        Assert.Equal((HttpStatusCode.Created, true), (created, (bool?)Feature(cy!, "Active")["value"]));
        var (_, ada) = await Save(client, $"/ui/form/Contact/{_adaOid}", new { Active = false });
        Assert.Equal("S1", (string?)Feature(ada!, "HomeStation")["value"]!["text"]);   // switched off

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/ui/form/Station/{_stationOid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/ui/form/Contact/{_adaOid}")).StatusCode);   // a resident of S1
    }

    // ── Conflicts ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Save_OfAnObjectSomeoneElseChanged_IsAConflict_UntilTheUserOverwrites()
    {
        var client = await Start();
        var url = $"/ui/form/Contact/{_adaOid}";
        var seen = (int)(await Get(client, url))["version"]!;
        Assert.Null((await Get(client, "/ui/form/Contact/new"))["version"]);

        var (saved, first) = await Save(client, $"{url}?version={seen}", new { Phone = "111" });
        Assert.Equal((HttpStatusCode.OK, seen + 1), (saved, (int)first!["version"]!));

        var (status, problem) = await Save(client, $"{url}?version={seen}", new { Name = "Ada L." });   // another feature: still a conflict
        var conflict = problem!["conflict"]!;
        Assert.Equal((HttpStatusCode.Conflict, "changed", seen + 1), (status, (string?)conflict["reason"], (int)conflict["version"]!));
        Assert.StartsWith("Ada was changed in the meantime.", (string?)problem["detail"]);
        Assert.Equal(("Reload", "Overwrite", "Cancel"), ((string?)conflict["reload"], (string?)conflict["goOn"], (string?)conflict["close"]));
        Assert.Equal("Ada", (string?)Feature(await Get(client, url), "Name")["value"]);

        // Going on sends the version of the conflict; it keeps what the first changed, and a further change is a conflict again.
        var (overwritten, second) = await Save(client, $"{url}?version={(int)conflict["version"]!}", new { Name = "Ada L." });
        Assert.Equal((HttpStatusCode.OK, "Ada L.", "111"), (overwritten, (string?)Feature(second!, "Name")["value"], (string?)Feature(second!, "Phone")["value"]));
        Assert.Equal(HttpStatusCode.Conflict, (await Save(client, $"{url}?version={(int)conflict["version"]!}", new { Name = "Ada" })).Item1);

        Assert.Equal(HttpStatusCode.OK, (await Save(client, url, new { Name = "Ada" })).Item1);   // without a version, as ever
    }

    [Fact]
    public async Task Conflicts_ComeInTheRequestsLanguage()
    {
        var client = await Start();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de");
        await Save(client, $"/ui/form/Contact/{_adaOid}", new { Phone = "1" });

        var (_, problem) = await Save(client, $"/ui/form/Contact/{_adaOid}?version=0", new { Phone = "2" });

        Assert.StartsWith("Ada wurde inzwischen geändert.", (string?)problem!["detail"]);
        Assert.Equal(("Neu laden", "Überschreiben"), ((string?)problem["conflict"]!["reload"], (string?)problem["conflict"]!["goOn"]));
    }

    [Fact]
    public async Task Delete_OfAChangedObject_IsAConflict_AlsoInACollection()
    {
        var client = await Start();
        var url = $"/ui/form/Contact/{_adaOid}";
        var row = (await Get(client, $"/ui/form/Station/{_stationOid}/collection/Residents"))["rows"]![0]!;
        Assert.Equal((_adaOid, 0), ((int)row["oid"]!, (int)row["version"]!));
        await Save(client, url, new { Phone = "1" });

        foreach (var from in new[] { "", $"&parent=Station&parentOid={_stationOid}&habitat=Residents" })
        {
            var refused = await client.DeleteAsync($"{url}?version=0{from}");
            var problem = await refused.Content.ReadFromJsonAsync<JsonNode>();
            Assert.Equal((HttpStatusCode.Conflict, "changed", "Delete anyway"), (refused.StatusCode, (string?)problem!["conflict"]!["reason"], (string?)problem["conflict"]!["goOn"]));
        }
        Assert.Equal(0, (int)(await Get(client, $"/ui/form/Station/{_stationOid}"))["version"]!);   // its own values did not change

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{url}?version=1")).StatusCode);
        // Someone else still has the form open.
        var (status, gone) = await Save(client, $"{url}?version=1", new { Phone = "2" });
        Assert.Equal((HttpStatusCode.Conflict, "deleted", "OK"), (status, (string?)gone!["conflict"]!["reason"], (string?)gone["conflict"]!["close"]));
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"{url}?version=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Workflow_SavesOverWhatOthersChanged_WhileItAsked()
    {
        var client = await Start();
        var url = $"/ui/form/Contact/{_adaOid}";
        await Save(client, url, new { Active = true });

        var (_, asked) = await Post(client, $"/ui/workflow/Contact/deactivate?oid={_adaOid}");
        await Save(client, url, new { Phone = "2" });
        Assert.Equal("message", (string?)(await Answer(client, asked!, true))["ask"]!["kind"]);

        var ada = await Get(client, url);
        Assert.Equal((false, "2"), ((bool?)Feature(ada, "Active")["value"], (string?)Feature(ada, "Phone")["value"]));
    }

    // ── Lookups ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Lookup_SearchesSeveralFeaturesIgnoringCaseAndShowsItsList()
    {
        var client = await Start();

        var byName = await Get(client, "/ui/lookup/Contact?q=AD");
        var byPhone = await Get(client, "/ui/lookup/Contact?q=456");

        Assert.Equal(("choices", "Phone"), ((string?)byName["list"], Names(byName["columns"]!).Single()));
        Assert.Equal(("Ada", "123"), ((string?)Assert.Single(byName["items"]!.AsArray())!["text"], (string?)byName["items"]![0]!["values"]!["Phone"]));
        Assert.Equal("Bob", (string?)Assert.Single(byPhone["items"]!.AsArray())!["text"]);
    }

    [Fact]
    public async Task List_IsSearchedAndFilteredByALookup()
    {
        var client = await Start();

        var open = Item((await Get(client, "/ui/menu/extras"))["items"]!, "shortContacts")["open"]!;
        Assert.Equal(("short", "search"), ((string?)open["name"], (string?)open["lookup"]));
        Assert.Empty((await Get(client, "/ui/list/Contact?list=short&lookup=search&q=AD"))["rows"]!.AsArray());   // Name is not searched
        var byPhone = await Get(client, "/ui/list/Contact?list=short&lookup=search&q=12");
        Assert.Equal(["Ada"], Names(byPhone["rows"]!, "text"));
        Assert.Equal("search", (string?)byPhone["lookup"]);
    }

    [Fact]
    public async Task List_IsFilteredByTheLookupsFilterFeatures()
    {
        var client = await Start();

        var all = await Get(client, "/ui/list/Contact?lookup=search");
        Assert.Equal(["Name", "HomeStation", "StationRegion"], Names(all["filters"]!));
        Assert.Equal(("reference", 200), ((string?)all["filters"]![1]!["type"], (int)all["filters"]![1]!["style"]!["width"]!));
        Assert.Equal(["Bob"], Names((await Get(client, "/ui/list/Contact?lookup=search&f.Name=OB"))["rows"]!, "text"));            // contains, ignoring case
        Assert.Equal(["Ada"], Names((await Get(client, $"/ui/list/Contact?lookup=search&f.HomeStation={_stationOid}"))["rows"]!, "text"));
        Assert.Empty((await Get(client, $"/ui/list/Contact?lookup=search&f.HomeStation={_stationOid}&f.Name=bob"))["rows"]!.AsArray()); // all must match
        Assert.Equal(2, (int)(await Get(client, "/ui/list/Contact?lookup=search&f.Name="))["total"]!);                                  // empty: not filtered
        Assert.Equal(["Bob"], Names((await Get(client, "/ui/lookup/Contact?lookup=search&f.Name=b"))["items"]!, "text"));
    }

    [Fact]
    public async Task List_TellsWhatItIsFilteredBy()
    {
        var client = await Start();

        var list = await Get(client, $"/ui/list/Contact?lookup=search&f.HomeStation={_stationOid}&f.StationRegion=nor&f.Name=", "de");

        Assert.Null(list["filters"]![0]!["value"]);
        var station = list["filters"]![1]!["value"]!;
        Assert.Equal(("Sample.Product.Station", _stationOid, "S1"), ((string?)station["entity"], (int)station["oid"]!, (string?)station["text"]));
        Assert.Equal("nor", (string?)list["filters"]![2]!["value"]);
        Assert.Equal(("Suchen", "Filter {0} entfernen"), ((string?)list["texts"]!["search"], (string?)list["texts"]!["removeFilter"]));
        // An object that does not exist (any more) still has a text, so the filter can be seen and removed.
        Assert.Equal("#999", (string?)(await Get(client, "/ui/list/Contact?lookup=search&f.HomeStation=999"))["filters"]![1]!["value"]!["text"]);
    }

    [Fact]
    public async Task FilterFeature_StartsWithItsInitialValue()
    {
        var client = await Start(FilesSource());
        // The feature's own initial value is for new objects; only the filter's filters the list.
        Edit("product.ui.yaml", "Phone: { gui: phone, style: {", "Phone: { gui: phone, style: { initial-value: none,");
        Edit("product.ui.yaml", "- StationRegion   #", "- { name: StationRegion, style: { initial-value: nor } }\n              - Phone   #");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);

        var first = await Get(client, "/ui/list/Contact?lookup=search");

        Assert.Equal(["Ada"], Names(first["rows"]!, "text"));
        Assert.Equal((true, "nor"), ((bool?)first["filters"]![2]!["initial"], (string?)first["filters"]![2]!["value"]));
        Assert.Equal((null, null), ((bool?)first["filters"]![3]!["initial"], (string?)first["filters"]![3]!["value"]));
        Assert.Empty((await Get(client, "/ui/list/Contact?lookup=search&f.StationRegion=sou"))["rows"]!.AsArray());
        Assert.Equal(2, (int)(await Get(client, "/ui/list/Contact?lookup=search&f.StationRegion="))["total"]!);       // cleared by the user
        Assert.Equal(2, (int)(await Get(client, "/ui/lookup/Contact?lookup=search"))["total"]!);             // choices have no filter inputs
    }

    [Fact]
    public async Task FilterFeature_WithAnInitialValueThatDoesNotFit_IsRefused()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "style: { width: 200 }", "style: { width: 200, initial-value: north }");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("initial value 'north' does not fit", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReferenceFeature_ChoosesWithItsOwnLookupAndList()
    {
        var client = await Start();

        var choices = await Get(client, "/ui/lookup/Contact/HomeStation");

        Assert.Equal(("Contact.HomeStation", "complete"), ((string?)choices["lookup"], (string?)choices["list"]));
        Assert.Equal(["Code", "Region"], Names(choices["columns"]!));
        Assert.Equal(["S1"], Names(choices["items"]!, "text"));                                          // the feature's filter
        Assert.Equal(["S1"], Names((await Get(client, "/ui/lookup/Contact/HomeStation?q=s1"))["items"]!, "text"));   // text filter of Station's default lookup
    }

    [Fact]
    public async Task FilterFeature_HasItsOwnGuiAndChoices()
    {
        var client = await Start();

        var filter = (await Get(client, "/ui/list/Contact?lookup=search"))["filters"]![1]!;
        Assert.Equal(("HomeStation", "dropdown", false), ((string?)filter["name"], (string?)filter["gui"], (bool)filter["readOnly"]!));

        var choices = await Get(client, "/ui/lookup/Contact/HomeStation?lookup=search");
        Assert.Equal(["S1"], Names(choices["items"]!, "text"));                                     // its own lookup's filter
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/ui/lookup/Contact/Phone?lookup=search")).StatusCode);   // no filter feature
    }

    [Fact]
    public async Task ValueFeature_ChoosesFromItems()
    {
        var client = await Start();

        Assert.Equal(["North", "South", "East", "West"], Names((await Get(client, "/ui/lookup/Region/Name"))["items"]!, "value"));
        var region = (int)(await Get(client, "/ui/list/Region"))["rows"]![0]!["oid"]!;
        var (status, problem) = await Save(client, $"/ui/form/Region/{region}", new { Name = "Nowhere" });
        Assert.Equal((HttpStatusCode.BadRequest, "'Nowhere' is not one of the choices."), (status, (string?)problem!["errors"]!["Name"]![0]));
        Assert.Equal(HttpStatusCode.OK, (await Save(client, $"/ui/form/Region/{region}", new { Name = "South" })).Item1);
    }

    [Fact]
    public async Task NamedLookup_AppliesItsFilterAndList()
    {
        var client = await Start();

        var all = await Get(client, "/ui/lookup/Station");
        Assert.Equal("short", (string?)all["list"]);
        Assert.Equal(["S1", "S2"], Names(all["items"]!, "text"));
        var filtered = await Get(client, "/ui/lookup/Station?lookup=withRegion");
        Assert.Equal(("S1", "North"), ((string?)Assert.Single(filtered["items"]!.AsArray())!["text"], (string?)filtered["items"]![0]!["values"]!["Region"]!["text"]));
    }

    [Theory]
    [InlineData("/ui/list/Nope")]
    [InlineData("/ui/list/Contact?list=nope")]
    [InlineData("/ui/list/Contact?lookup=nope")]
    [InlineData("/ui/lookup/Contact?lookup=nope")]
    [InlineData("/ui/lookup/Station?list=nope")]
    [InlineData("/ui/lookup/Contact/Nope")]
    [InlineData("/ui/lookup/Contact/Phone")]             // not a reference
    [InlineData("/ui/form/Contact/999")]
    [InlineData("/ui/form/Contact/abc")]
    public async Task Unknown_IsNotFound(string url)
        => Assert.Equal(HttpStatusCode.NotFound, (await (await Start()).GetAsync(url)).StatusCode);

    // ── Repository for C# code ────────────────────────────────────────────────

    private static T InCulture<T>(string culture, Func<T> read)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try { return read(); }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public async Task Repository_GivesTitlesTextsAndFeaturesToCode()
    {
        await Start();
        var ui = Repository;

        Assert.Equal(("Bahnhof", "Kontakte", "Telefon", "Name"),
            InCulture("de", () => (ui.GetTitle<Station>(), ui.GetPlural<Contact>(), ui.GetTitle(Contact.PhoneInfo), ui.GetTitle(Contact.NameInfo))));
        Assert.Equal(("Station", "Phone", "Region"), InCulture("en", () => (ui.GetTitle<Station>(), ui.GetTitle(Contact.PhoneInfo), ui.GetPlural<Region>())));
        Assert.Equal("Bahnhof S1 ist geschlossen.", InCulture("de", () => string.Format(ui.GetText<Station>("Closed"), "S1")));
        Assert.Throws<KeyNotFoundException>(() => ui.GetText<Station>("Nope"));
        Assert.Equal("fallback", ui.GetTextOrDefault(typeof(Station), "Nope", "fallback"));
        Assert.Equal(("HasRegion", "complete"), (ui.GetFeature(Contact.HomeStationInfo).Lookup!.FilterExpression, ui.GetStyle(Contact.HomeStationInfo)["list"]));
    }

    [Fact]
    public async Task Repository_GivesDisplayTextsAndIsReachableFromTheSession()
    {
        await Start();
        using var session = _apps[0].Services.GetRequiredService<ISessionFactory>().Create();
        var ui = session.GetRequiredService<UiRepository>();
        var ada = session.Query<Contact>().Single(c => c.Name == "Ada");

        Assert.Equal("Ada", ui.GetDisplayText(ada));
        Assert.Equal("S1", ui.GetDisplayText(ada, Contact.HomeStationInfo));   // loads the reference
        Assert.Same(Repository, ui);
    }

    // ── Reload ────────────────────────────────────────────────────────────────

    private static string SampleDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "NotFramework.slnx")))
            dir = dir.Parent!;
        return Path.Combine(dir.FullName, "Tests", "NotFramework.Sample.Model");
    }

    /// <summary>Copies the sample's layer files (and the framework's), so a test can change them.</summary>
    private UiSource FilesSource()
    {
        var modules = Path.Combine(SampleDirectory(), "..", "..", "Core", "Modules");
        foreach (var file in Directory.GetFiles(SampleDirectory(), "*.yaml").Concat(Directory.GetFiles(modules, "*.yaml", SearchOption.AllDirectories)))
            File.Copy(file, Path.Combine(_files.FullName, Path.GetFileName(file)), overwrite: true);
        string In(string file) => Path.Combine(_files.FullName, file);
        return UiSource.FromFiles("Product", [In("product.yaml"), In("base.yaml"), In("security.yaml"), In("system.yaml")],
            [In("system.ui.yaml"), In("security.ui.yaml"), In("base.ui.yaml"), In("product.ui.yaml")],
            [In("product.workflows.yaml")], [In("security.rules.yaml"), In("product.rules.yaml")], [In("product.events.yaml")]);
    }

    private void Edit(string file, string from, string to)
    {
        var path = Path.Combine(_files.FullName, file);
        var text = File.ReadAllText(path);
        Assert.Contains(from, text);
        File.WriteAllText(path, text.Replace(from, to));
    }

    [Fact]
    public async Task Reload_ShowsChangedUiWithoutRestart()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "de: Telefon", "de: Handy");

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/ui/reload", null)).StatusCode);

        Assert.Contains("Handy", Names((await Get(client, "/ui/list/Contact", "de"))["columns"]!, "title"));
        Assert.Equal("Handy", InCulture("de", () => Repository.GetTitle(Contact.PhoneInfo)));
    }

    /// <summary>The copied files as a project: the framework's layers and the sample's, each with its UI, workflow, rule and event files.</summary>
    private string ProjectOfFiles()
    {
        FilesSource();
        var project = Path.Combine(_files.FullName, "product.notproject");
        File.WriteAllText(project, """
            name: Product
            layers:
              - { model: [system.yaml], ui: [system.ui.yaml] }
              - { model: [security.yaml], ui: [security.ui.yaml], rules: [security.rules.yaml] }
              - { model: [base.yaml], ui: [base.ui.yaml] }
              - { model: [product.yaml], ui: [product.ui.yaml], workflows: [product.workflows.yaml], rules: [product.rules.yaml], events: [product.events.yaml] }
            """);
        return project;
    }

    [Fact]
    public async Task AWatchedProject_ReadsItsUiAgain_WhenAFileChanges()
    {
        var source = UiSource.FromProject(ProjectOfFiles(), watch: true);
        var client = await Start(source);
        Assert.Contains(Path.Combine(_files.FullName, "product.ui.yaml"), source.Files);

        Edit("product.ui.yaml", "de: Telefon", "de: Handy");

        // No reload asked for: the watcher reads the files again shortly after they changed.
        for (var i = 0; i < 50 && !Names((await Get(client, "/ui/list/Contact", "de"))["columns"]!, "title").Contains("Handy"); i++)
            await Task.Delay(100);
        Assert.Contains("Handy", Names((await Get(client, "/ui/list/Contact", "de"))["columns"]!, "title"));
    }

    [Fact]
    public async Task AWatchedProject_KeepsItsUi_WhenAChangedFileDoesNotCheck()
    {
        var client = await Start(UiSource.FromProject(ProjectOfFiles(), watch: true));
        Edit("product.ui.yaml", "{ width: 120 } }, HomeStation, Tenant]", "{ width: 120 } }, Nope]");
        await Task.Delay(1500);

        Assert.Equal(4, (await Get(client, "/ui/list/Contact"))["columns"]!.AsArray().Count);
    }

    [Fact]
    public async Task Reload_KeepsTheCurrentUiWhenTheNewOneIsInvalid()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "{ width: 120 } }, HomeStation, Tenant]", "{ width: 120 } }, Nope]");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("'Nope' is no property", await response.Content.ReadAsStringAsync());
        Assert.Equal(4, (await Get(client, "/ui/list/Contact"))["columns"]!.AsArray().Count);
    }

    [Fact]
    public async Task Reload_RejectsUiThatNeedsAModelChange()
    {
        var client = await Start(FilesSource());
        // The files gain a property the compiled model does not have yet; the UI must not use it before a rebuild.
        Edit("product.yaml", "      - { id: 1, name: Phone, type: string }", "      - { id: 1, name: Phone, type: string }\n      - { id: 9, name: Email, type: string }");
        Edit("product.ui.yaml", "{ width: 120 } }, HomeStation, Tenant]", "{ width: 120 } }, HomeStation, Email]");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("compiled model has no member 'Email'", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reload_RejectsUnregisteredLookupFilter()
    {
        var client = await Start(FilesSource());
        Edit("product.ui.yaml", "filter: WithRegion", "filter: Nope");

        var response = await client.PostAsync("/ui/reload", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("filter 'Nope' is registered", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reload_IsNotPossibleForTheCompiledUi()
        => Assert.Equal(HttpStatusCode.Conflict, (await (await Start()).PostAsync("/ui/reload", null)).StatusCode);
}
