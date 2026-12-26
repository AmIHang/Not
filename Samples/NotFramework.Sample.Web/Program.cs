using Microsoft.EntityFrameworkCore;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Sqlite;
using Not.Web;
using Sample.Base;
using Not.Modules.Security;
using Sample.Product;

// Runs the sample model with its UI: the UI endpoints under /ui and the client (built into wwwroot) at /.
var builder = WebApplication.CreateBuilder(args);
var database = Path.Combine(builder.Environment.ContentRootPath, "sample.db");
builder.Services.AddNotSQLite<ProductModel>($"Data Source={database}");

// --ui-files: serve the UI from the YAML files, so POST /ui/reload shows changes without a restart.
var sample = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Tests", "NotFramework.Sample.Model"));
var modules = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Core", "Modules"));
var ui = args.Contains("--ui-files")
    ? UiSource.FromFiles("Product",
        [Path.Combine(sample, "product.yaml"), Path.Combine(sample, "base.yaml"), Path.Combine(modules, "Security", "security.yaml"), Path.Combine(modules, "System", "system.yaml")],
        [Path.Combine(modules, "Security", "security.ui.yaml"), Path.Combine(sample, "base.ui.yaml"), Path.Combine(sample, "product.ui.yaml")],
        [Path.Combine(sample, "product.workflows.yaml")],
        [Path.Combine(modules, "Security", "security.rules.yaml"), Path.Combine(sample, "product.rules.yaml")],
        [Path.Combine(sample, "product.events.yaml")])
    : UiSource.FromJson(ProductUi.Json);
builder.Services.AddNotUi(ui)
    .AddLookupFilter<Station>("WithRegion", stations => stations.Where(s => s.Region != null))
    .AddWorkflowStep("countContacts", c => c.Session.Query<Contact>().Count());

// Signing in with a password, for development: admin may do everything, anna dispatches (SampleKnown).
// Sign-in providers come from the configuration (secrets e.g. with dotnet user-secrets), each with the callback
// /signin-<name> registered at the provider:
//   "Not": { "Security": { "Providers": {
//     "entra":    { "Title": "Microsoft", "Authority": "https://login.microsoftonline.com/<tenant>/v2.0", "ClientId": "...", "ClientSecret": "..." },
//     "keycloak": { "Title": "Keycloak", "Authority": "https://<host>/realms/<realm>", "ClientId": "...", "ClientSecret": "...", "CreateUsers": true },
//     "google":   { "Title": "Google", "Authority": "https://accounts.google.com", "ClientId": "...", "ClientSecret": "..." },
//     "github":   { "Type": "github", "Title": "GitHub", "ClientId": "...", "ClientSecret": "...", "Scopes": [ "read:org" ] } } } }
builder.Services.AddNotSecurity(o =>
{
    builder.Configuration.GetSection("Not:Security").Bind(o);
    o.PasswordLogin = true;
    o.Users.Add(new NotSecurityUser("admin", "admin", SecurityKnown.SystemAdministrator));
    o.Users.Add(new NotSecurityUser("anna", "anna", SampleKnown.Dispatcher.ShortName!));
});
builder.Services.AddKnownObjects(typeof(SampleKnown));

var app = builder.Build();
if (CreateDatabase(app.Services, database))
    app.Lifetime.ApplicationStarted.Register(() => Seed(app.Services));   // after the known objects (the tenants) exist

app.UseRequestLocalization(o => o.AddSupportedUICultures("en", "de").SetDefaultCulture("en"));
app.UseNotSecurity();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapNotUi();
app.MapFallbackToFile("index.html");
app.Run();

/// <summary>
/// Creates the database; true if it is new. There are no migrations: a database of an older model
/// (its create script, kept in sample.db.schema, differs) is kept as sample.db.&lt;time&gt;.old and a new one is created.
/// </summary>
static bool CreateDatabase(IServiceProvider services, string database)
{
    using var scope = services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
    var (schema, script) = (database + ".schema", db.Database.GenerateCreateScript());
    if (File.Exists(database) && (!File.Exists(schema) || File.ReadAllText(schema) != script))
    {
        var old = $"{database}.{DateTime.Now:yyyyMMddHHmmss}.old";
        foreach (var suffix in new[] { "", "-wal", "-shm" }.Where(s => File.Exists(database + s)))
            File.Move(database + suffix, old + suffix);
    }
    var created = db.Database.EnsureCreated();
    File.WriteAllText(schema, script);
    return created;
}

/// <summary>A few objects for a new database.</summary>
static void Seed(IServiceProvider services)
{
    using var session = services.GetRequiredService<ISessionFactory>().Create();
    var north = session.Broker.Create<Region>();
    north.Name = "North";
    var south = session.Broker.Create<Region>();
    south.Name = "South";
    var stations = new List<Station>();
    foreach (var (code, region) in new[] { ("HH", north), ("HB", north), ("M", south), ("S", south), ("X1", (Region?)null) })
    {
        var station = session.Broker.Create<Station>();
        (station.Code, station.Region) = (code, region);
        stations.Add(station);
    }
    var names = new[] { "Ada Lovelace", "Alan Turing", "Grace Hopper", "Edsger Dijkstra", "Barbara Liskov", "Donald Knuth", "Margaret Hamilton", "Ken Thompson" };
    for (var i = 0; i < names.Length; i++)
    {
        var contact = session.Broker.Create<Contact>();
        contact.Name = names[i];
        contact.Phone = $"0{i + 1}{i + 2}{i + 3} {1000 + i * 37}";
        contact.Birthday = new DateTime(1900 + i * 9, i % 12 + 1, i * 3 % 28 + 1);
        contact.Active = i % 3 != 0;
        contact.HomeStation = i % 4 == 3 ? null : stations[i % 4];
        contact.Tenant = (i % 2 == 0 ? SampleKnown.South : SampleKnown.West).Get(session);
    }
    session.Commit();
}
