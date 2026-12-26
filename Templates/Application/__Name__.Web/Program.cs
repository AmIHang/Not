using Not.Core.Persistence;
using Not.Modules.Security;
using Not.Web;
using __DbNamespace__;
using __Namespace__;

// The __Name__ application: the UI endpoints under /ui and the client (built into wwwroot) at /.
var builder = WebApplication.CreateBuilder(args);
builder.Services.__DbSetup__;
builder.Services.AddNotUi(UiSource.FromJson(__Name__Ui.Json));
builder.Services.AddNotSecurity(o =>
{
    // Sign-in providers (Entra, Keycloak, Google, GitHub) come from the configuration, see Not:Security in appsettings.
    builder.Configuration.GetSection("Not:Security").Bind(o);
    if (builder.Environment.IsDevelopment())
    {
        o.PasswordLogin = true;
        o.Users.Add(new NotSecurityUser("admin", "admin", SecurityKnown.SystemAdministrator));
    }
});

var app = builder.Build();
// shortcut: creates the database once; there are no migrations yet.
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();

app.UseRequestLocalization(o => o.AddSupportedUICultures("en", "de").SetDefaultCulture("en"));
app.UseNotSecurity();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapNotUi();
app.MapFallbackToFile("index.html");
app.Run();
