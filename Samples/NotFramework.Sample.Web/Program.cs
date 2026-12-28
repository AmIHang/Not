using Microsoft.EntityFrameworkCore;
using Not.Core.EF;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Sqlite;
using Not.Web;
using Sample.Base;
using Not.Modules.Security;
using Sample.Product;

// Runs the sample model with its UI: the UI endpoints under /ui and the client (built into wwwroot) at /.
var builder = WebApplication.CreateBuilder(args);
var database = Path.Combine(builder.Environment.ContentRootPath, "sample.db");
builder.Services.AddNotSQLite<ProductModel>($"Data Source={database}");
// What the layers bring along: module services, known objects, lookup filters and workflow steps.
builder.Services.AddNotLayers<ProductLayers>();

// --ui-files: serve the UI from the YAML files, so POST /ui/reload shows changes without a restart.
var ui = args.Contains("--ui-files")
    ? UiSource.FromProject(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Tests", "NotFramework.Sample.Model", "sample.notproject"))
    : UiSource.FromJson(ProductUi.Json);
builder.Services.AddNotUi(ui);

// Signing in with a password, for development: admin may do everything, anna dispatches (ProductLayer).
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
    // For the Android app (ClientApp/android): it signs in with a token, its pages come from https://localhost, and a
    // provider's sign-in in the system browser goes back to it with its own scheme.
    o.TokenLogin = true;
    o.CorsOrigins.Add("https://localhost");
    o.AppReturnUrls.Add("org.notframework.sample://signin");
    o.Users.Add(new NotSecurityUser("admin", "admin", SecurityKnown.SystemAdministrator));
    o.Users.Add(new NotSecurityUser("anna", "anna", ProductLayer.Dispatcher.ShortName!));
});

var app = builder.Build();
// The designer's commands for the update scripts; then the database runs those it has not run yet.
if (app.RunNotSchemaCommand(args, ProductUi.ProjectFile))
    return;
app.UpdateNotSchema(ProductUi.ProjectFile);
app.Lifetime.ApplicationStarted.Register(() => Seed(app.Services));   // after the known objects (the tenants) exist

app.UseNotLanguages();   // those of the project file
app.UseNotSecurity();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapNotUi();
app.MapFallbackToFile("index.html");
app.Run();

/// <summary>A few objects for a new database (one without regions).</summary>
static void Seed(IServiceProvider services)
{
    using var session = services.GetRequiredService<ISessionFactory>().Create();
    if (session.Query<Region>().Any())
        return;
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
        contact.Tenant = (i % 2 == 0 ? ProductLayer.South : ProductLayer.West).Get(session);
    }
    session.Commit();
}
