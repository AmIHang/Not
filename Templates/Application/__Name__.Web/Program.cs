using Not.Core.Service;
using Not.Modules.Security;
using Not.Web;
using __DbNamespace__;
using __Namespace__;

// The __Name__ application: the UI endpoints under /ui and the client (built into wwwroot) at /.
var builder = WebApplication.CreateBuilder(args);
builder.Services.__DbSetup__;
// What the layers bring along (this project's and those it builds on): module services, known objects, lookup
// filters and workflow steps.
builder.Services.AddNotLayers<__Name__Layers>();
// While developing, the UI comes from its files and is read again when they change (e.g. when the designer saves);
// a release uses the UI compiled into the model.
builder.Services.AddNotUi(builder.Environment.IsDevelopment()
    ? UiSource.FromProject(__Name__Ui.ProjectFile, __Name__Ui.Modules, watch: true)
    : UiSource.FromJson(__Name__Ui.Json));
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
// The designer runs the app with a command for the update scripts (what a next one would change, writing it): no start then.
if (app.RunNotSchemaCommand(args, __Name__Ui.ProjectFile))
    return;
// The database runs the update scripts (SchemaUpdates, built into the model) it has not run yet; while developing the
// app also warns about changes of the model no script covers yet.
app.UpdateNotSchema(app.Environment.IsDevelopment() ? __Name__Ui.ProjectFile : null);

app.UseRequestLocalization(o => o.AddSupportedUICultures("en", "de").SetDefaultCulture("en"));
app.UseNotSecurity();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapNotUi();
app.MapFallbackToFile("index.html");
app.Run();
