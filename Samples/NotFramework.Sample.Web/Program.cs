using Not.Core.EF;
using Not.Core.Persistence;
using Not.Sqlite;
using Not.Web;
using Sample.Base;
using Sample.Product;

// Runs the sample model with its UI: the UI endpoints under /ui and the client (built into wwwroot) at /.
var builder = WebApplication.CreateBuilder(args);
var database = Path.Combine(builder.Environment.ContentRootPath, "sample.db");
builder.Services.AddNotSQLite<ProductModel>($"Data Source={database}");

// --ui-files: serve the UI from the YAML files, so POST /ui/reload shows changes without a restart.
var sample = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Tests", "NotFramework.Sample.Model"));
var ui = args.Contains("--ui-files")
    ? UiSource.FromFiles("Product", [Path.Combine(sample, "product.yaml"), Path.Combine(sample, "base.yaml")],
        [Path.Combine(sample, "base.ui.yaml"), Path.Combine(sample, "product.ui.yaml")], [Path.Combine(sample, "product.workflows.yaml")])
    : UiSource.FromJson(ProductUi.Json);
builder.Services.AddNotUi(ui)
    .AddLookupFilter<Station>("WithRegion", stations => stations.Where(s => s.Region != null))
    .AddWorkflowStep("countContacts", c => c.Session.Query<Contact>().Count());

var app = builder.Build();
Seed(app.Services);

app.UseRequestLocalization(o => o.AddSupportedUICultures("en", "de").SetDefaultCulture("en"));
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapNotUi();
app.MapFallbackToFile("index.html");
app.Run();

/// <summary>Creates the database with a few objects on the first start.</summary>
static void Seed(IServiceProvider services)
{
    using (var scope = services.CreateScope())
        if (!scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated())
            return;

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
    }
    session.Commit();
}
