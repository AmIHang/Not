using System.Linq.Dynamic.Core;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;
using Not.Core.Persistence;
using ISession = Not.Core.Persistence.ISession;

namespace Not.Web;

// Signing in: GET auth/me says who is signed in and how one signs in; POST auth/login (username and password),
// POST auth/logout and POST auth/tenant (the tenant to work in). Without AddNotSecurity, me says so and nothing else exists.
public static partial class NotUi
{
    private static void MapAuth(IEndpointRouteBuilder app, string prefix, NotSecurityOptions? security)
    {
        var auth = app.MapGroup($"{prefix}/auth");
        auth.MapGet("/me", Me);
        if (security == null)
            return;
        auth.MapPost("/login", Login);
        auth.MapPost("/logout", Logout);
        auth.MapPost("/tenant", SwitchTenant);
    }

    /// <summary>With security, every other UI endpoint needs a signed-in user.</summary>
    private static async ValueTask<object?> SignedIn(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        => NotSecurityExtensions.UserOidOf(context.HttpContext.User) != null ? await next(context) : Results.Problem(statusCode: 401);

    private static async Task<IResult> Me(HttpContext http, ISessionFactory sessions, IServiceProvider services, UiRepository ui)
    {
        if (services.GetService<NotSecurityOptions>() is not { } options)
            return Results.Ok(new JsonObject { ["security"] = false });
        using var session = sessions.Create();
        return Results.Ok(await MeOf(http.User, session, options, ui));
    }

    private static async Task<JsonObject> MeOf(ClaimsPrincipal principal, ISession session, NotSecurityOptions options, UiRepository ui)
    {
        var result = new JsonObject { ["security"] = true, ["passwordLogin"] = options.PasswordLogin, ["user"] = null, ["texts"] = AuthTexts(ui) };
        if (NotSecurityExtensions.UserOidOf(principal) is not { } oid)
            return result;
        var model = new ModelAccess(session);
        if (await model.FindAsync(Class(model, SecurityKnown.UserClass), oid, []) is not { } user)
            return result;
        var tenants = Tenants(session, model, oid);
        var current = NotSecurityExtensions.TenantOidOf(principal);
        result["user"] = new JsonObject { ["oid"] = oid, ["username"] = Value<string>(user, "Username"), ["name"] = ui.GetDisplayText(user) };
        result["tenants"] = new JsonArray([.. tenants.Select(t => (JsonNode)new JsonObject { ["oid"] = t.OID, ["name"] = ui.GetDisplayText(t) })]);
        result["tenant"] = tenants.FirstOrDefault(t => t.OID == current) is { } tenant ? new JsonObject { ["oid"] = tenant.OID, ["name"] = ui.GetDisplayText(tenant) } : null;
        return result;
    }

    private sealed record Credentials(string Username, string Password);

    private static async Task<IResult> Login(Credentials credentials, HttpContext http, ISessionFactory sessions, NotSecurityOptions options, UiRepository ui)
    {
        if (!options.PasswordLogin)
            return Results.NotFound();
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        var user = session.Query(Class(model, SecurityKnown.UserClass))
            .Where("Username == @0 && IsActive == true", credentials.Username).ToDynamicList<BusinessObject>().FirstOrDefault();
        if (user == null || !Passwords.Verify(Value<string>(user, "PasswordHash"), credentials.Password))
            return Problem(401, ui.GetMessage(UiMessages.LoginFailed));

        var principal = Principal(user.OID, credentials.Username, Tenants(session, model, user.OID).FirstOrDefault()?.OID);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Results.Ok(await MeOf(principal, session, options, ui));
    }

    /// <summary>Signs out; answers like me with nobody signed in.</summary>
    private static async Task<IResult> Logout(HttpContext http, NotSecurityOptions options, UiRepository ui)
    {
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok(new JsonObject { ["security"] = true, ["passwordLogin"] = options.PasswordLogin, ["user"] = null, ["texts"] = AuthTexts(ui) });
    }

    private sealed record TenantChoice(int Tenant);

    private static async Task<IResult> SwitchTenant(TenantChoice choice, HttpContext http, ISessionFactory sessions, NotSecurityOptions options, UiRepository ui)
    {
        if (NotSecurityExtensions.UserOidOf(http.User) is not { } oid)
            return Results.Problem(statusCode: 401);
        using var session = sessions.Create();
        if (Tenants(session, new ModelAccess(session), oid).All(t => t.OID != choice.Tenant))
            return Problem(403, ui.GetMessage(UiMessages.NotPermitted));
        var principal = Principal(oid, http.User.Identity?.Name ?? "", choice.Tenant);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Results.Ok(await MeOf(principal, session, options, ui));
    }

    private static JsonObject AuthTexts(UiRepository ui) => new(new[] { UiMessages.Username, UiMessages.Password, UiMessages.SignIn, UiMessages.SignOut }
        .Select(n => KeyValuePair.Create(char.ToLowerInvariant(n[0]) + n[1..], (JsonNode?)ui.GetMessage(n))));

    private static ClaimsPrincipal Principal(int user, string username, int? tenant)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString(System.Globalization.CultureInfo.InvariantCulture)), new(ClaimTypes.Name, username) };
        if (tenant != null)
            claims.Add(new Claim(NotSecurityExtensions.TenantClaim, tenant.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>
    /// The tenants a user may work in: those where a role of theirs has a permission (or every permission), so those of
    /// such role assignments, or all of them with such an assignment for every tenant.
    /// </summary>
    private static List<BusinessObject> Tenants(ISession session, ModelAccess model, int user)
    {
        var everywhere = session.Query(Class(model, SecurityKnown.UserRoleClass)).Any("User.OID == @0 && !Tenants.Any() && (Role.AllPermissions == true || Role.Permissions.Any())", user);
        return session.Query(Class(model, SecurityKnown.TenantClass))
            .Where("@1 || Assignments.Any(UserRole.User.OID == @0 && (UserRole.Role.AllPermissions == true || UserRole.Role.Permissions.Any()))", user, everywhere).OrderBy("Name").ToDynamicList<BusinessObject>();
    }

    private static Type Class(ModelAccess model, string name)
        => model.FindClass(name)?.Type ?? throw new InvalidOperationException($"The model has no class '{name}'; it needs the Security layer.");

    private static T? Value<T>(object item, string property) => (T?)item.GetType().GetProperty(property)?.GetValue(item);
}
