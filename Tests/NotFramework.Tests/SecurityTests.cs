using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Modules.Security;
using Not.Sqlite.Persistence;
using Not.Web;
using Sample.Product;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Signing in, known objects, and what roles in tenants permit, over the sample model.</summary>
public sealed class SecurityTests : IAsyncLifetime
{
    private const string AppUrl = "org.notframework.sample://signin";

    private readonly SqliteMemoryDatabase _db = new();
    private readonly Clock _clock = new();
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddNotFramework<ProductModel>(o => _db.Configure(o));
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.Services.AddNotSecurity(o =>
        {
            o.PasswordLogin = true;
            o.TokenLogin = true;
            o.CorsOrigins.Add("https://localhost");
            o.AppReturnUrls.Add(AppUrl);
            o.Users.Add(new NotSecurityUser("admin", "secret", SecurityKnown.SystemAdministrator));
            o.Users.Add(new NotSecurityUser("anna", "anna"));
            o.Users.Add(new NotSecurityUser("otto", "otto", ProductLayer.Dispatcher.ShortName!));   // a role registered later
            o.Providers["test"] = new() { Type = "scheme", Title = "Test", CreateUsers = true };
            o.Providers["closed"] = new() { Type = "scheme", Title = "Closed" };
        });
        builder.Services.AddNotLayers<ProductLayers>();   // the roles and permissions of Security, the sample's known objects
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, FakeProvider>("test", null).AddScheme<AuthenticationSchemeOptions, FakeProvider>("closed", null);
        builder.Services.AddNotUi(UiSource.FromJson(ProductUi.Json));
        _app = builder.Build();
        using (var scope = _app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();
        _app.UseNotLanguages();
        _app.UseNotSecurity();
        _app.MapNotUi();
        await _app.StartAsync();     // creates the known objects

        // Anna dispatches in the south only, and may look at the south and the west.
        using var session = _app.Services.GetRequiredService<ISessionFactory>().Create();
        var anna = session.Query<User>().Single(u => u.Username == "anna");
        var (south, west) = (ProductLayer.South.Get(session), ProductLayer.West.Get(session));
        var dispatcher = session.Broker.Create<UserRole>();
        (dispatcher.User, dispatcher.Role) = (anna, ProductLayer.Dispatcher.Get(session));
        session.Broker.Create<UserRoleTenant>().Set(t => (t.UserRole, t.Tenant) = (dispatcher, south));
        var viewer = session.Broker.Create<Role>();
        viewer.Name = "Viewer";
        var looking = session.Broker.Create<UserRole>();
        (looking.User, looking.Role) = (anna, viewer);
        session.Broker.Create<UserRoleTenant>().Set(t => (t.UserRole, t.Tenant) = (looking, south));
        session.Broker.Create<UserRoleTenant>().Set(t => (t.UserRole, t.Tenant) = (looking, west));
        var look = session.Broker.Create<Permission>();
        (look.ShortName, look.Name) = ("Test.Look", "Look");
        session.Broker.Create<RolePermission>().Set(rp => (rp.Role, rp.Permission) = (viewer, look));
        // In the north she has a role without permissions: she may not work there.
        var north = session.Broker.Create<Tenant>();
        (north.ShortName, north.Name) = ("N", "Nord");
        var nothing = session.Broker.Create<Role>();
        nothing.Name = "Nothing";
        var idle = session.Broker.Create<UserRole>();
        (idle.User, idle.Role) = (anna, nothing);
        session.Broker.Create<UserRoleTenant>().Set(t => (t.UserRole, t.Tenant) = (idle, north));
        session.Commit();
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        _db.Dispose();
    }

    /// <summary>A client that keeps the authentication cookie of its sign-in.</summary>
    private HttpClient Client() => new(new CookieContainerHandler(_app.GetTestServer().CreateHandler())) { BaseAddress = new Uri("http://localhost") };

    private async Task<(HttpClient Client, JsonNode Me)> SignIn(string username, string password)
    {
        var client = Client();
        var response = await client.PostAsJsonAsync("/ui/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (client, (await response.Content.ReadFromJsonAsync<JsonNode>())!);
    }

    private static async Task<JsonNode> Get(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonNode>())!;
    }

    /// <summary>The form item of a feature, at any depth of sections, tiles and tabs.</summary>
    private static JsonNode? Feature(JsonNode? node, string name) => node switch
    {
        JsonObject o when (string?)o["name"] == name && o.ContainsKey("value") => o,
        JsonObject o => o.Select(p => Feature(p.Value, name)).FirstOrDefault(f => f != null),
        JsonArray a => a.Select(i => Feature(i, name)).FirstOrDefault(f => f != null),
        _ => null,
    };

    private static List<string?> Titles(JsonNode menu) => [.. menu["items"]!.AsArray().Select(i => (string?)i!["title"])];

    private static List<string?> Commands(JsonNode menu)
        => [.. menu["items"]!.AsArray().SelectMany(i => i!["kind"]!.GetValue<string>() == "group" ? i["items"]!.AsArray() : [i]).Select(c => (string?)c!["name"])];

    [Fact]
    public async Task UiEndpoints_NeedASignedInUser()
    {
        var client = Client();

        var me = await Get(client, "/ui/auth/me");

        Assert.Equal((true, true), ((bool)me["security"]!, (bool)me["passwordLogin"]!));
        Assert.Null(me["user"]);
        Assert.Equal(["en", "de"], me["languages"]!.AsArray().Select(l => (string?)l));   // those of the project file
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ui/menu/main")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ui/list/Contact")).StatusCode);
    }

    [Fact]
    public async Task SignIn_ChecksThePassword_AndSignOutEndsIt()
    {
        var wrong = await Client().PostAsJsonAsync("/ui/auth/login", new { username = "admin", password = "nope" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("Wrong username or password.", (string?)(await wrong.Content.ReadFromJsonAsync<JsonNode>())!["detail"]);

        var (client, me) = await SignIn("admin", "secret");
        Assert.Equal(("admin", "admin"), ((string?)me["user"]!["username"], (string?)me["user"]!["name"]));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/ui/list/Contact")).StatusCode);

        var logout = await client.PostAsync("/ui/auth/logout", null);
        Assert.Null((await logout.Content.ReadFromJsonAsync<JsonNode>())!["user"]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ui/list/Contact")).StatusCode);
    }

    [Fact]
    public async Task KnownObjects_AreCreatedAtStartup_AndKeptWhenUsersChangeThem()
    {
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            Assert.Equal("System administrator", session.Query<Role>().Single(r => r.ShortName == SecurityKnown.SystemAdministrator).Name);
            Assert.Equal("Dispatcher", ProductLayer.Dispatcher.Get(session).Name);
            Assert.Same(ProductLayer.ManageStations.Get(session), session.Query<RolePermission>().Single(rp => rp.Role!.ShortName == ProductLayer.Dispatcher.ShortName).Permission);   // a "#"
            var otto = session.Query<UserRole>().Single(ur => ur.User!.Username == "otto");
            Assert.Same(ProductLayer.Dispatcher.Get(session), otto.Role);                             // as ProductLayer declares it
            ProductLayer.Dispatcher.Get(session).Name = "Disponent";
            session.Commit();
        }

        _app.Services.GetRequiredService<KnownObjects>().Ensure(_app.Services.GetRequiredService<ISessionFactory>());

        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            Assert.Equal("Disponent", ProductLayer.Dispatcher.Get(session).Name);                          // renamed, not reset
            Assert.Single(session.Query<Role>().Where(r => r.ShortName == ProductLayer.Dispatcher.ShortName));   // not created twice
            Assert.Single(session.Query<RolePermission>().Where(rp => rp.Role!.ShortName == ProductLayer.Dispatcher.ShortName));   // found by role and permission
            Assert.Single(session.Query<UserRole>().Where(ur => ur.User!.Username == "otto"));
            Assert.Single(session.Query<User>().Where(u => u.Username == "admin"));                // found by username
        }
    }

    [Fact]
    public async Task Roles_PermitInTheirTenants_AndTheUserSwitchesTenants()
    {
        var (admin, _) = await SignIn("admin", "secret");
        var (anna, me) = await SignIn("anna", "anna");

        Assert.Equal(["Süd", "West"], me["tenants"]!.AsArray().Select(t => (string?)t!["name"]));   // not the north: no permission there
        Assert.Equal("Süd", (string?)me["tenant"]!["name"]);                                       // the first one
        Assert.Contains("stations", Commands(await Get(anna, "/ui/menu/main")));                 // the dispatcher may in the south
        Assert.DoesNotContain("users", Commands(await Get(anna, "/ui/menu/main")));                   // no security group for her

        var west = (int)me["tenants"]![1]!["oid"]!;
        var switched = await anna.PostAsJsonAsync("/ui/auth/tenant", new { tenant = west });
        Assert.Equal("West", (string?)(await switched.Content.ReadFromJsonAsync<JsonNode>())!["tenant"]!["name"]);
        Assert.DoesNotContain("stations", Commands(await Get(anna, "/ui/menu/main")));          // not in the west
        Assert.Equal(HttpStatusCode.Forbidden, (await anna.PostAsJsonAsync("/ui/auth/tenant", new { tenant = 999 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna.PostAsync("/ui/reload", null)).StatusCode);
    }

    [Fact]
    public async Task AdministratorsMayDoEverything_InEveryTenant()
    {
        var (admin, me) = await SignIn("admin", "secret");

        Assert.Equal(["Nord", "Süd", "West"], me["tenants"]!.AsArray().Select(t => (string?)t!["name"]));   // an assignment for every tenant
        var main = await Get(admin, "/ui/menu/main");
        Assert.Contains("stations", Commands(main));
        Assert.Contains("users", Commands(main));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/ui/reload", null)).StatusCode);   // permitted; the compiled UI cannot reload
    }

    [Fact]
    public async Task Users_ChangeTheirPassword_WithTheCurrentOne()
    {
        var (anna, me) = await SignIn("anna", "anna");
        async Task<HttpResponseMessage> Change(string current, string password) => await anna.PostAsJsonAsync("/ui/auth/password", new { current, password });

        Assert.True((bool)me["user"]!["canChangePassword"]!);
        var wrong = await Change("nope", "a long password");
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("current", (await wrong.Content.ReadFromJsonAsync<JsonNode>())!["errors"]!.AsObject().Select(e => e.Key));
        var tooShort = await Change("anna", "short");
        Assert.Contains("At least 8 characters.", await tooShort.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await Change("anna", "a long password")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().PostAsJsonAsync("/ui/auth/login", new { username = "anna", password = "anna" })).StatusCode);
        await SignIn("anna", "a long password");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().PostAsJsonAsync("/ui/auth/password", new { current = "x", password = "yyyyyyyyy" })).StatusCode);
    }

    [Fact]
    public async Task TenantObjects_AreSeenAndAddedInTheCurrentTenant()
    {
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            foreach (var (name, tenant) in new[] { ("Everywhere", (Tenant?)null), ("South", ProductLayer.South.Get(session)), ("West", ProductLayer.West.Get(session)) })
                session.Broker.Create<Sample.Base.Contact>().Set(c => (c.Name, c.Tenant) = (name, tenant));
            session.Commit();
        }
        var (admin, me) = await SignIn("admin", "secret");
        async Task<List<string?>> Contacts() => [.. (await Get(admin, "/ui/list/Contact"))["rows"]!.AsArray().Select(r => (string?)r!["text"])];
        async Task SwitchTo(string tenant)
            => await admin.PostAsJsonAsync("/ui/auth/tenant", new { tenant = (int)me["tenants"]!.AsArray().Single(t => (string?)t!["name"] == tenant)!["oid"]! });

        Assert.Equal(["Everywhere"], await Contacts());   // in the north: only what belongs to every tenant
        await SwitchTo("Süd");
        Assert.Equal(["Everywhere", "South"], await Contacts());
        var empty = await Get(admin, "/ui/form/Contact/new");   // shows the tenant it will get
        Assert.Equal("Süd", (string?)Feature(empty, "Tenant")!["value"]!["text"]);
        var added = await admin.PostAsJsonAsync("/ui/form/Contact/new", new { Name = "New" });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var oid = (int)(await added.Content.ReadFromJsonAsync<JsonNode>())!["oid"]!;

        await SwitchTo("West");
        Assert.Equal(["Everywhere", "West"], await Contacts());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/ui/form/Contact/{oid}")).StatusCode);   // of the south

        using var system = _app.Services.GetRequiredService<ISessionFactory>().Create();   // sees every tenant
        Assert.Equal([("Everywhere", null), ("New", "S"), ("South", "S"), ("West", "W")],
            system.Query<Sample.Base.Contact>().OrderBy(c => c.Name).Select(c => new { c.Name, Tenant = c.Tenant == null ? null : c.Tenant.ShortName })
                .AsEnumerable().Select(c => (c.Name, c.Tenant)));
    }

    [Fact]
    public async Task AuditedObjects_KnowWhoCreatedAndChangedThem()
    {
        var started = DateTime.UtcNow;
        var (admin, me) = await SignIn("admin", "secret");
        await admin.PostAsJsonAsync("/ui/auth/tenant", new { tenant = (int)me["tenants"]!.AsArray().Single(t => (string?)t!["name"] == "Süd")!["oid"]! });
        var added = await admin.PostAsJsonAsync("/ui/form/Contact/new", new { Name = "Ada" });
        var oid = (int)(await added.Content.ReadFromJsonAsync<JsonNode>())!["oid"]!;

        using var session = _app.Services.GetRequiredService<ISessionFactory>().Create();
        Assert.Empty(session.Query<AuditEntry>());   // creating is recorded on the object
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/ui/form/Contact/{oid}", new { Name = "Ada L." })).StatusCode);

        var contact = session.Query<Sample.Base.Contact>().Single();
        Assert.Equal("admin", contact.CreatedBy!.Username);
        Assert.InRange(contact.CreatedAt!.Value, started, DateTime.UtcNow);
        var entry = session.Query<AuditEntry>().Single();
        Assert.Equal(("Sample.Base.Contact", oid, "Name", "Ada", "Ada L."), (entry.EntityName, entry.ObjectOid, entry.Property, entry.OldValue, entry.NewValue));
        Assert.Equal(("admin", "S"), (entry.CreatedBy!.Username, entry.Tenant!.ShortName));
        Assert.InRange(entry.CreatedAt!.Value, contact.CreatedAt.Value, DateTime.UtcNow);
    }

    [Fact]
    public async Task OfASystemUser_OnlyCreatingIsRecorded()
    {
        using var session = _app.Services.GetRequiredService<ISessionFactory>().Create();
        session.Query<User>().Single(u => u.Username == "admin").IsSystem = true;
        session.Commit();
        var (admin, _) = await SignIn("admin", "secret");

        var added = await admin.PostAsJsonAsync("/ui/form/Contact/new", new { Name = "Ada" });
        var oid = (int)(await added.Content.ReadFromJsonAsync<JsonNode>())!["oid"]!;
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/ui/form/Contact/{oid}", new { Name = "Ada L." })).StatusCode);
        var contact = session.Query<Sample.Base.Contact>().Single();
        Assert.Equal(("Ada L.", "admin"), (contact.Name, contact.CreatedBy!.Username));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/ui/form/Contact/{oid}")).StatusCode);

        Assert.Empty(session.Query<AuditEntry>());
    }

    [Fact]
    public void AuditEntries_HaveWhatEventsLanguagesAndDeletesChange()
    {
        using var session = _app.Services.GetRequiredService<ISessionFactory>().Create();
        var station = session.Broker.Create<Station>().Set(s => s.Code = "S1");
        var contact = session.Broker.Create<Sample.Base.Contact>().Set(c => (c.Name, c.Active, c.HomeStation) = ("Ada", true, station));
        var region = session.Broker.Create<Region>().Set(r => r.Name = "North");
        region.Description[""] = "Sea";
        session.Commit();
        Assert.Null(contact.CreatedBy);   // the system

        contact.Active = false;           // the event NoStationWhenInactive also takes the station
        region.Description["de"] = "Meer";
        session.Commit();
        session.Broker.Delete(region);
        contact.HomeStation = session.Broker.Create<Station>().Set(s => s.Code = "S2");
        session.Commit();

        Assert.Equal(
            [("Contact", "Active", "True", "False"), ("Contact", "HomeStation", $"{station.OID}", null), ("Contact", "HomeStation", null, "new"),
             ("Region", "Description:de", "", "Meer"), ("Region", null, null, null)],
            session.Query<AuditEntry>().AsEnumerable().OrderBy(e => e.EntityName).ThenBy(e => e.OID)
                .Select(e => (e.EntityName.Split('.')[^1], e.Property, e.OldValue, e.NewValue)));
    }

    [Fact]
    public void ACommitTriedAgain_RecordsAChangeOnce()
    {
        using var session = _app.Services.GetRequiredService<ISessionFactory>().Create();
        var contact = session.Broker.Create<Sample.Base.Contact>().Set(c => c.Name = "Ada");
        session.Commit();

        (contact.Name, contact.Phone) = (null!, "123");
        Assert.ThrowsAny<Exception>(session.Commit);
        contact.Name = "Ada";
        session.Commit();

        var entry = session.Query<AuditEntry>().Single();
        Assert.Equal(("Phone", null, "123"), (entry.Property, entry.OldValue, entry.NewValue));
    }

    [Fact]
    public async Task AWorkflow_GoesOnOnlyForTheUserWhoStartedIt()
    {
        var (admin, _) = await SignIn("admin", "secret");
        var (anna, _) = await SignIn("anna", "anna");

        var started = await (await admin.PostAsync("/ui/workflow/System.Object/countContacts", null)).Content.ReadFromJsonAsync<JsonNode>();
        var run = (string?)started!["run"];

        Assert.Equal(HttpStatusCode.NotFound, (await anna.PostAsJsonAsync($"/ui/workflow/run/{run}", new { answer = (object?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/ui/workflow/run/{run}", new { answer = (object?)null })).StatusCode);
    }

    [Fact]
    public async Task InactiveUsers_CannotSignIn()
    {
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            session.Query<User>().Single(u => u.Username == "anna").IsActive = false;
            session.Commit();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().PostAsJsonAsync("/ui/auth/login", new { username = "anna", password = "anna" })).StatusCode);
    }

    /// <summary>A client without cookies that signs in with a token, as an app does; the refresh token is returned.</summary>
    private async Task<(HttpClient Client, string Refresh)> TokenSignIn(string username, string password)
    {
        var client = _app.GetTestClient();
        return (client, await UseTokens(client, await client.PostAsJsonAsync("/ui/auth/token", new { username, password })));
    }

    /// <summary>Uses the access token of an answer from now on and returns the refresh token.</summary>
    private static async Task<string> UseTokens(HttpClient client, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var tokens = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", (string?)tokens["accessToken"]);
        return (string)tokens["refreshToken"]!;
    }

    private static Task<HttpResponseMessage> Refresh(HttpClient client, string refreshToken) => client.PostAsJsonAsync("/ui/auth/refresh", new { refreshToken });

    [Fact]
    public async Task ATokenSignsIn_WithoutACookie()
    {
        var wrong = await _app.GetTestClient().PostAsJsonAsync("/ui/auth/token", new { username = "anna", password = "wrong" });
        var (client, _) = await TokenSignIn("anna", "anna");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("anna", (string?)(await Get(client, "/ui/auth/me"))["user"]!["username"]);
        await Get(client, "/ui/list/Contact");
        client.DefaultRequestHeaders.Authorization = new("Bearer", "nonsense");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ui/list/Contact")).StatusCode);
    }

    [Fact]
    public async Task AnExpiredToken_IsRefreshed_UntilTheRefreshTokenExpires()
    {
        var (client, refresh) = await TokenSignIn("anna", "anna");

        _clock.Now += TimeSpan.FromHours(2);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ui/list/Contact")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/ui/auth/me")).StatusCode);   // not "nobody is signed in"

        refresh = await UseTokens(client, await Refresh(client, refresh));
        await Get(client, "/ui/list/Contact");
        // An access token is no refresh token.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, client.DefaultRequestHeaders.Authorization!.Parameter!)).StatusCode);

        _clock.Now += TimeSpan.FromDays(15);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, refresh)).StatusCode);
    }

    [Fact]
    public async Task SwitchingTheTenant_WithAToken_AnswersWithNewTokens()
    {
        var (client, _) = await TokenSignIn("anna", "anna");
        var me = await Get(client, "/ui/auth/me");
        var other = (int)me["tenants"]!.AsArray().Single(t => (int)t!["oid"]! != (int)me["tenant"]!["oid"]!)!["oid"]!;

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/ui/auth/tenant", new { tenant = 9999 })).StatusCode);
        var refresh = await UseTokens(client, await client.PostAsJsonAsync("/ui/auth/tenant", new { tenant = other }));

        Assert.Equal(other, (int)(await Get(client, "/ui/auth/me"))["tenant"]!["oid"]!);
        await UseTokens(client, await Refresh(client, refresh));
        Assert.Equal(other, (int)(await Get(client, "/ui/auth/me"))["tenant"]!["oid"]!);   // the refreshed one keeps it
    }

    [Fact]
    public async Task ANewPassword_EndsTheOldRefreshTokens()
    {
        var (client, old) = await TokenSignIn("anna", "anna");
        var (stolen, _) = await TokenSignIn("anna", "anna");

        var refresh = await UseTokens(client, await client.PostAsJsonAsync("/ui/auth/password", new { current = "anna", password = "a new password" }));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, old)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(client, refresh)).StatusCode);
        // Switching the tenant with an access token from before does not get around it.
        var me = await Get(stolen, "/ui/auth/me");
        var switched = await UseTokens(stolen, await stolen.PostAsJsonAsync("/ui/auth/tenant", new { tenant = (int)me["tenant"]!["oid"]! }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(stolen, switched)).StatusCode);
    }

    [Fact]
    public async Task InactiveUsers_CannotRefresh()
    {
        var (client, refresh) = await TokenSignIn("anna", "anna");
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            session.Query<User>().Single(u => u.Username == "anna").IsActive = false;
            session.Commit();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(client, refresh)).StatusCode);
    }

    [Theory]
    [InlineData("https://localhost", true)]
    [InlineData("https://elsewhere.example", false)]
    public async Task OnlyConfiguredOrigins_MayCall(string origin, bool allowed)
    {
        var preflight = new HttpRequestMessage(HttpMethod.Options, "/ui/list/Contact");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");

        var response = await _app.GetTestClient().SendAsync(preflight);

        Assert.Equal(allowed, response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins) && origins.Single() == origin);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));   // never with the cookie
    }

    [Fact]
    public async Task WithoutTheOptions_ThereAreNoTokensAndNoOtherOrigins()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddNotFramework<ProductModel>(o => _db.Configure(o));
        builder.Services.AddNotSecurity(o => o.PasswordLogin = true);
        builder.Services.AddNotLayers<ProductLayers>();
        builder.Services.AddNotUi(UiSource.FromJson(ProductUi.Json));
        await using var app = builder.Build();
        app.UseNotSecurity();
        app.MapNotUi();
        await app.StartAsync();
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("Origin", "https://localhost");

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/ui/auth/token", new { username = "anna", password = "anna" })).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Redeem(client, "code", "secret")).StatusCode);   // only GET auth/external/<provider>
        Assert.False((await client.GetAsync("/ui/auth/me")).Headers.Contains("Access-Control-Allow-Origin"));
    }

    /// <summary>Signs in with a provider (the test passes who signs in in the query) and follows to its callback.</summary>
    private async Task<(HttpClient Client, Uri? Back)> SignInWith(string provider, string who, string returnUrl = "/#/form/x")
    {
        var client = Client();
        var challenge = await client.GetAsync($"/ui/auth/external/{provider}?returnUrl={Uri.EscapeDataString(returnUrl)}&{who}");
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var done = await client.GetAsync(challenge.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        return (client, done.Headers.Location);
    }

    [Fact]
    public async Task Providers_SignInUsers_WithTheRolesOfTheirGroups()
    {
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            ProductLayer.Dispatcher.Get(session).ProviderGroups = "dispatchers\nclosed:viewers";
            session.Broker.Create<Role>().Set(r => (r.Name, r.ProviderGroups) = ("Closed viewer", "closed:viewers"));
            session.Commit();
        }
        Assert.Equal(["Test", "Closed"], (await Get(Client(), "/ui/auth/me"))["providers"]!.AsArray().Select(p => (string?)p!["title"]));

        var (eve, back) = await SignInWith("test", "sub=42&preferred_username=eve&name=Eve&groups=dispatchers&groups=viewers");

        Assert.Equal("/#/form/x", back!.OriginalString);
        var me = await Get(eve, "/ui/auth/me");
        Assert.Equal("eve", (string?)me["user"]!["username"]);
        Assert.Contains("stations", Commands(await Get(eve, "/ui/menu/main")));                 // the dispatchers group
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            var roles = session.Query<UserRole>().Where(ur => ur.User!.Username == "eve").Select(ur => new { ur.Role!.Name, ur.FromProvider }).ToList();
            Assert.Equal([("Dispatcher", (bool?)true)], roles.Select(r => (r.Name, r.FromProvider)));   // not the closed provider's viewers
            Assert.Single(session.Query<UserLogin>().Where(l => l.Provider == "test" && l.Subject == "42"));
            // Given by hand: stays when the groups change.
            var eveUser = session.Query<User>().Single(u => u.Username == "eve");
            Assert.Equal(("Eve", true), (eveUser.Name, eveUser.IsActive));
            session.Broker.Create<UserRole>().Set(ur => (ur.User, ur.Role) = (eveUser, session.Query<Role>().Single(r => r.Name == "Closed viewer")));
            session.Commit();
        }

        (eve, _) = await SignInWith("test", "sub=42&preferred_username=renamed");

        Assert.Equal("eve", (string?)(await Get(eve, "/ui/auth/me"))["user"]!["username"]);        // the same user
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
            Assert.Equal(["Closed viewer"], session.Query<UserRole>().Where(ur => ur.User!.Username == "eve").Select(ur => ur.Role!.Name));
    }

    [Fact]
    public async Task Providers_WithoutCreatingUsers_SignInOnlyTheirUsers_AndOnlyBackToThisSite()
    {
        var (client, back) = await SignInWith("closed", "sub=7&preferred_username=mallory");

        Assert.Equal("/?signInFailed", back!.OriginalString);
        Assert.Null((await Get(client, "/ui/auth/me"))["user"]);
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            Assert.Empty(session.Query<User>().Where(u => u.Username == "mallory"));
            // Anna's sign-in with the closed provider, and an inactive user's with the test provider.
            var anna = session.Query<User>().Single(u => u.Username == "anna");
            session.Broker.Create<UserLogin>().Set(l => (l.User, l.Provider, l.Subject) = (anna, "closed", "8"));
            var otto = session.Query<User>().Single(u => u.Username == "otto");
            otto.IsActive = false;
            session.Broker.Create<UserLogin>().Set(l => (l.User, l.Provider, l.Subject) = (otto, "test", "9"));
            session.Commit();
        }

        (client, back) = await SignInWith("closed", "sub=8", "https://elsewhere.example/");
        Assert.Equal("/", back!.OriginalString);
        Assert.Equal("anna", (string?)(await Get(client, "/ui/auth/me"))["user"]!["username"]);
        Assert.Equal("/", (await SignInWith("closed", "sub=8", "//elsewhere.example")).Back!.OriginalString);
        Assert.Equal("/?signInFailed", (await SignInWith("test", "sub=9")).Back!.OriginalString);   // inactive
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/ui/auth/external/nobody")).StatusCode);
    }

    private static string Challenge(string secret) => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>Signs in with a provider as an app does, in a browser of its own, and returns the code it goes back with.</summary>
    private async Task<string> AppSignIn(string secret, string who = "sub=42&preferred_username=eve")
    {
        var (browser, back) = await SignInWith("test", $"{who}&challenge={Challenge(secret)}", AppUrl);
        Assert.StartsWith(AppUrl + "?code=", back!.OriginalString);
        Assert.Null((await Get(browser, "/ui/auth/me"))["user"]);   // no cookie: the browser is not signed in
        return back.OriginalString[(AppUrl + "?code=").Length..];
    }

    private static Task<HttpResponseMessage> Redeem(HttpClient client, string? code, string? secret)
        => client.PostAsJsonAsync("/ui/auth/external/token", new { code, secret });

    [Fact]
    public async Task AnApp_SignsInWithAProvider_WithACodeAndItsSecret()
    {
        var client = _app.GetTestClient();

        var refresh = await UseTokens(client, await Redeem(client, await AppSignIn("secret"), "secret"));

        Assert.Equal("eve", (string?)(await Get(client, "/ui/auth/me"))["user"]!["username"]);
        await UseTokens(client, await Refresh(client, refresh));   // as with a password
        await Get(client, "/ui/list/Contact");
    }

    [Fact]
    public async Task ACode_WorksOnce_WithItsSecret_ForAMinute()
    {
        var client = _app.GetTestClient();
        async Task Refused(string? code, string? secret) => Assert.Equal(HttpStatusCode.Unauthorized, (await Redeem(client, code, secret)).StatusCode);

        var used = await AppSignIn("secret");
        Assert.Equal(HttpStatusCode.OK, (await Redeem(client, used, "secret")).StatusCode);
        await Refused(used, "secret");

        var guessed = await AppSignIn("secret");
        await Refused(guessed, "another");
        await Refused(guessed, "secret");   // a wrong secret uses it up

        var late = await AppSignIn("secret");
        _clock.Now += TimeSpan.FromSeconds(61);
        await Refused(late, "secret");

        await Refused("nonsense", "secret");
        await Refused(null, null);
    }

    [Fact]
    public async Task ACode_DoesNotWork_ForAUserDeactivatedSince()
    {
        var code = await AppSignIn("secret");
        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            session.Query<User>().Single(u => u.Username == "eve").IsActive = false;
            session.Commit();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Redeem(_app.GetTestClient(), code, "secret")).StatusCode);
        // Signing in again fails at the provider's sign-in already; the app hears about it.
        Assert.Equal(AppUrl + "?signInFailed", (await SignInWith("test", $"sub=42&challenge={Challenge("secret")}", AppUrl)).Back!.OriginalString);
    }

    [Theory]
    [InlineData("org.elsewhere.app://signin")]
    [InlineData(AppUrl + "/more")]
    [InlineData("/")]
    [InlineData(null)]
    public async Task ACode_GoesOnlyToConfiguredAddresses(string? returnUrl)
    {
        var query = $"challenge={Challenge("secret")}" + (returnUrl == null ? "" : $"&returnUrl={Uri.EscapeDataString(returnUrl)}");

        Assert.Equal(HttpStatusCode.BadRequest, (await Client().GetAsync($"/ui/auth/external/test?sub=42&{query}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client().GetAsync($"/ui/auth/external/done?{query}")).StatusCode);
    }

    /// <summary>A sign-in provider for tests: signs in whom the query names (sub, preferred_username, name, groups).</summary>
    private sealed class FakeProvider(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());

        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            var claims = new[] { "sub", "preferred_username", "name", "groups" }
                .SelectMany(type => Request.Query[type].Select(value => new Claim(type, value!))).ToList();
            properties.Items[".AuthScheme"] = Scheme.Name;     // as remote providers record it
            await Context.SignInAsync(NotSecurityExtensions.ExternalScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), properties);
            Response.Redirect(properties.RedirectUri!);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Keeps cookies between requests, as a browser does.</summary>
    private sealed class CookieContainerHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly CookieContainer _cookies = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (_cookies.GetCookieHeader(uri) is { Length: > 0 } header)
                request.Headers.Add("Cookie", header);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
                foreach (var cookie in set)
                    _cookies.SetCookies(uri, cookie);
            return response;
        }
    }
}

internal static class Setting
{
    /// <summary>Sets values on a new object in one expression.</summary>
    public static T Set<T>(this T item, Action<T> set)
    {
        set(item);
        return item;
    }
}
