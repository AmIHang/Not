using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Modules.Security;
using Not.Sqlite.Persistence;
using Not.Web;
using Sample.Product;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Signing in, known objects, and what roles in tenants permit, over the sample model.</summary>
public sealed class SecurityTests : IAsyncLifetime
{
    private readonly SqliteMemoryDatabase _db = new();
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddNotFramework<ProductModel>(o => _db.Configure(o));
        builder.Services.AddNotSecurity(o =>
        {
            o.PasswordLogin = true;
            o.Users.Add(new NotSecurityUser("admin", "secret", SecurityKnown.SystemAdministrator));
            o.Users.Add(new NotSecurityUser("anna", "anna"));
            o.Users.Add(new NotSecurityUser("otto", "otto", SampleKnown.Dispatcher.ShortName!));   // a role registered later
        });
        builder.Services.AddKnownObjects(typeof(SampleKnown));
        builder.Services.AddNotUi(UiSource.FromJson(ProductUi.Json))
            .AddLookupFilter<Station>("WithRegion", stations => stations.Where(s => s.Region != null))
            .AddWorkflowStep("countContacts", c => c.Session.Query<Sample.Base.Contact>().Count());
        _app = builder.Build();
        using (var scope = _app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();
        _app.UseRequestLocalization(o => o.AddSupportedUICultures("en", "de").SetDefaultCulture("en"));
        _app.UseNotSecurity();
        _app.MapNotUi();
        await _app.StartAsync();     // creates the known objects

        // Anna dispatches in the south only, and may look at the south and the west.
        using var session = _app.Services.GetRequiredService<ISessionFactory>().Create();
        var anna = session.Query<User>().Single(u => u.Username == "anna");
        var (south, west) = (SampleKnown.South.Get(session), SampleKnown.West.Get(session));
        var dispatcher = session.Broker.Create<UserRole>();
        (dispatcher.User, dispatcher.Role) = (anna, SampleKnown.Dispatcher.Get(session));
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
            Assert.Equal("Dispatcher", SampleKnown.Dispatcher.Get(session).Name);
            Assert.Same(SampleKnown.ManageStations.Get(session), SampleKnown.DispatcherManagesStations.Get(session).Permission);
            var otto = session.Query<UserRole>().Single(ur => ur.User!.Username == "otto");
            Assert.Same(SampleKnown.Dispatcher.Get(session), otto.Role);                             // as SampleKnown declares it
            SampleKnown.Dispatcher.Get(session).Name = "Disponent";
            session.Commit();
        }

        _app.Services.GetRequiredService<KnownObjects>().Ensure(_app.Services.GetRequiredService<ISessionFactory>());

        using (var session = _app.Services.GetRequiredService<ISessionFactory>().Create())
        {
            Assert.Equal("Disponent", SampleKnown.Dispatcher.Get(session).Name);                          // renamed, not reset
            Assert.Single(session.Query<Role>().Where(r => r.ShortName == SampleKnown.Dispatcher.ShortName));   // not created twice
            Assert.Single(session.Query<RolePermission>().Where(rp => rp.Role!.ShortName == SampleKnown.Dispatcher.ShortName));   // found by role and permission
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
