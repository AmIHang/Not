using System.Linq.Dynamic.Core;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Not.Core.Localization;
using Not.Core.Model;
using Not.Core.Persistence;
using ISession = Not.Core.Persistence.ISession;

namespace Not.Web;

// Signing in: GET auth/me says who is signed in and how one signs in; POST auth/login (username and password),
// POST auth/logout, POST auth/tenant (the tenant to work in), POST auth/password (a new password) and GET auth/external/<provider> (sign in with a provider). Without AddNotSecurity, me says so and nothing else exists.
// With TokenLogin also POST auth/token (username and password) and POST auth/refresh (a refresh token): both answer with
// an access and a refresh token, and so do tenant and password when the request came with a token. An app signs in with a
// provider in the system browser: auth/external/<provider> with a challenge goes back to the app (AppReturnUrls) with a
// code instead of setting the cookie, and POST auth/external/token (code and secret) answers with the tokens.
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
        auth.MapPost("/password", ChangePassword);
        if (security.TokenLogin)
        {
            auth.MapPost("/token", TokenLogin);
            auth.MapPost("/refresh", Refresh);
            auth.MapPost("/external/token", ExternalToken);
        }
        auth.MapGet("/external/done", ExternalDone);
        auth.MapGet("/external/{provider}", (string provider, string? returnUrl, string? challenge, NotSecurityOptions options) => External(provider, returnUrl, challenge, options, prefix));
    }

    /// <summary>With security, every other UI endpoint needs a signed-in user.</summary>
    private static async ValueTask<object?> SignedIn(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        => NotSecurityExtensions.UserOidOf(context.HttpContext.User) != null ? await next(context) : Results.Problem(statusCode: 401);

    private static async Task<IResult> Me(HttpContext http, ISessionFactory sessions, IServiceProvider services, UiRepository ui)
    {
        if (services.GetService<NotSecurityOptions>() is not { } options)
            return Results.Ok(new JsonObject { ["security"] = false, ["accent"] = Accent(ui), ["languages"] = Languages() });
        if (ByToken(http, options) && NotSecurityExtensions.UserOidOf(http.User) == null)
            return Results.Problem(statusCode: 401);   // an expired token: the client refreshes it instead of showing its sign-in page
        using var session = sessions.Create();
        return Results.Ok(await MeOf(http.User, session, options, ui));
    }

    private static async Task<JsonObject> MeOf(ClaimsPrincipal principal, ISession session, NotSecurityOptions options, UiRepository ui)
    {
        var result = SignedOut(options, ui);
        if (NotSecurityExtensions.UserOidOf(principal) is not { } oid)
            return result;
        var model = new ModelAccess(session);
        if (await model.FindAsync(Class(model, SecurityKnown.UserClass), oid, []) is not { } user)
            return result;
        var tenants = Tenants(session, model, oid);
        var current = NotSecurityExtensions.TenantOidOf(principal);
        result["user"] = new JsonObject { ["oid"] = oid, ["username"] = Value<string>(user, "Username"), ["name"] = ui.GetDisplayText(user),
            ["canChangePassword"] = options.PasswordLogin && Value<string>(user, "PasswordHash") != null };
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
        if (UserOf(credentials, session) is not { } user)
            return Problem(401, ui.GetMessage(UiMessages.LoginFailed));

        var principal = Principal(user.OID, credentials.Username, Tenants(session, new ModelAccess(session), user.OID).FirstOrDefault()?.OID);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Results.Ok(await MeOf(principal, session, options, ui));
    }

    /// <summary>The active user with this username and password.</summary>
    private static BusinessObject? UserOf(Credentials credentials, ISession session)
    {
        var user = session.Query(Class(new ModelAccess(session), SecurityKnown.UserClass))
            .Where("Username == @0 && IsActive == true", credentials.Username).ToDynamicList<BusinessObject>().FirstOrDefault();
        return user != null && Passwords.Verify(Value<string>(user, "PasswordHash"), credentials.Password) ? user : null;
    }

    /// <summary>Signs in with username and password like login, but answers with tokens and sets no cookie.</summary>
    private static IResult TokenLogin(Credentials credentials, ISessionFactory sessions, NotSecurityOptions options, UiRepository ui)
    {
        if (!options.PasswordLogin)
            return Results.NotFound();
        using var session = sessions.Create();
        return UserOf(credentials, session) is { } user
            ? Tokens(user.OID, credentials.Username, Tenants(session, new ModelAccess(session), user.OID).FirstOrDefault()?.OID, PasswordStamp(user))
            : Problem(401, ui.GetMessage(UiMessages.LoginFailed));
    }

    private sealed record RefreshRequest(string? RefreshToken);

    /// <summary>New tokens for a refresh token (the same user and tenant), while the user is active and has the same password.</summary>
    private static async Task<IResult> Refresh(RefreshRequest request, ISessionFactory sessions, IOptionsMonitor<BearerTokenOptions> bearer)
    {
        var options = bearer.Get(BearerTokenDefaults.AuthenticationScheme);
        var ticket = options.RefreshTokenProtector.Unprotect(request.RefreshToken);
        if (ticket?.Properties.ExpiresUtc is not { } expires || options.TimeProvider!.GetUtcNow() >= expires
            || NotSecurityExtensions.UserOidOf(ticket.Principal) is not { } oid)
            return Results.Problem(statusCode: 401);
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (await model.FindAsync(Class(model, SecurityKnown.UserClass), oid, []) is not { } user || Value<bool?>(user, "IsActive") != true
            || ticket.Principal.FindFirstValue(NotSecurityExtensions.PasswordClaim) != PasswordStamp(user))
            return Results.Problem(statusCode: 401);
        return Results.SignIn(ticket.Principal, authenticationScheme: BearerTokenDefaults.AuthenticationScheme);
    }

    /// <summary>Answers with an access and a refresh token.</summary>
    private static IResult Tokens(int user, string username, int? tenant, string? passwordStamp)
    {
        var principal = Principal(user, username, tenant);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(NotSecurityExtensions.PasswordClaim, passwordStamp ?? ""));
        return Results.SignIn(principal, authenticationScheme: BearerTokenDefaults.AuthenticationScheme);
    }

    private static string PasswordStamp(BusinessObject user)
        => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Value<string>(user, "PasswordHash") ?? "")));

    private static bool ByToken(HttpContext http, NotSecurityOptions options) => options.TokenLogin && NotSecurityExtensions.HasToken(http);

    /// <summary>Signs out; answers like me with nobody signed in.</summary>
    private static async Task<IResult> Logout(HttpContext http, NotSecurityOptions options, UiRepository ui)
    {
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok(SignedOut(options, ui));
    }

    /// <summary>
    /// Starts signing in with a provider; it comes back to auth/external/done, which goes on to <paramref name="returnUrl"/>.
    /// With a <paramref name="challenge"/>, that is the address of an app.
    /// </summary>
    private static IResult External(string provider, string? returnUrl, string? challenge, NotSecurityOptions options, string prefix)
    {
        if (!options.Providers.ContainsKey(provider))
            return Results.NotFound();
        if (challenge != null && !IsApp(returnUrl, options))
            return Results.Problem(statusCode: 400);
        var done = challenge == null
            ? $"{prefix}/auth/external/done?returnUrl={Uri.EscapeDataString(Local(returnUrl))}"
            : $"{prefix}/auth/external/done?returnUrl={Uri.EscapeDataString(returnUrl!)}&challenge={Uri.EscapeDataString(challenge)}";
        return Results.Challenge(new AuthenticationProperties { RedirectUri = done }, [options.Providers.Keys.First(k => string.Equals(k, provider, StringComparison.OrdinalIgnoreCase))]);
    }

    /// <summary>
    /// The provider's sign-in is back (in the external cookie): signs in its user and goes on to <paramref name="returnUrl"/>,
    /// with ?signInFailed when there is no active user for it. An app (<paramref name="challenge"/>) gets a code instead of the cookie.
    /// </summary>
    private static async Task<IResult> ExternalDone(string? returnUrl, string? challenge, HttpContext http, ISessionFactory sessions, NotSecurityOptions options, SignInCodes codes)
    {
        if (options.Providers.Count == 0)
            return Results.NotFound();
        if (challenge != null && !IsApp(returnUrl, options))
            return Results.Problem(statusCode: 400);
        var back = challenge == null ? Local(returnUrl) : returnUrl!;
        var external = await http.AuthenticateAsync(NotSecurityExtensions.ExternalScheme);
        await http.SignOutAsync(NotSecurityExtensions.ExternalScheme);
        // The provider is the scheme that signed in, not something the request says.
        var name = external.Properties?.Items.TryGetValue(".AuthScheme", out var scheme) == true ? scheme : null;
        if (!external.Succeeded || name == null || !options.Providers.TryGetValue(name, out var provider))
            return Results.Redirect(Failed(back));
        using var session = sessions.Create();
        if (ExternalUsers.SignIn(session, name, provider, external.Principal) is not { } user)
            return Results.Redirect(Failed(back));
        if (challenge != null)
            return Results.Redirect(With(back, "code=" + codes.Create(user.OID, challenge)));
        var principal = Principal(user.OID, Value<string>(user, "Username")!, Tenants(session, new ModelAccess(session), user.OID).FirstOrDefault()?.OID);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Results.Redirect(back);
    }

    private sealed record CodeRequest(string? Code, string? Secret);

    /// <summary>Tokens for the code an app got from a provider's sign-in and the secret it started with.</summary>
    private static async Task<IResult> ExternalToken(CodeRequest request, ISessionFactory sessions, SignInCodes codes, UiRepository ui)
    {
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        return codes.Redeem(request.Code, request.Secret) is { } oid
            && await model.FindAsync(Class(model, SecurityKnown.UserClass), oid, []) is { } user && Value<bool?>(user, "IsActive") == true
            ? Tokens(oid, Value<string>(user, "Username")!, Tenants(session, model, oid).FirstOrDefault()?.OID, PasswordStamp(user))
            : Problem(401, ui.GetMessage(UiMessages.ExternalLoginFailed));
    }

    /// <summary>Whether a provider's sign-in may go back to this address with a code.</summary>
    private static bool IsApp(string? url, NotSecurityOptions options) => options.TokenLogin && url != null && options.AppReturnUrls.Contains(url);

    /// <summary>A path of this site, so a sign-in never sends the user elsewhere; otherwise the root.</summary>
    private static string Local(string? url) => url is ['/', not '/' and not '\\', ..] or "/" ? url : "/";

    private static string Failed(string back) => With(back, "signInFailed");

    private static string With(string back, string query)
    {
        var path = back.Split('#')[0];
        return path + (path.Contains('?') ? "&" : "?") + query;
    }

    private sealed record TenantChoice(int Tenant);

    private static async Task<IResult> SwitchTenant(TenantChoice choice, HttpContext http, ISessionFactory sessions, NotSecurityOptions options, UiRepository ui)
    {
        if (NotSecurityExtensions.UserOidOf(http.User) is not { } oid)
            return Results.Problem(statusCode: 401);
        using var session = sessions.Create();
        if (Tenants(session, new ModelAccess(session), oid).All(t => t.OID != choice.Tenant))
            return Problem(403, ui.GetMessage(UiMessages.NotPermitted));
        if (ByToken(http, options))   // with the stamp of the token: switching does not make an ended sign-in last longer
            return Tokens(oid, http.User.Identity?.Name ?? "", choice.Tenant, http.User.FindFirstValue(NotSecurityExtensions.PasswordClaim));
        var principal = Principal(oid, http.User.Identity?.Name ?? "", choice.Tenant);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Results.Ok(await MeOf(principal, session, options, ui));
    }

    private sealed record PasswordChange(string Current, string Password);

    /// <summary>Sets a new password of the signed-in user, who signs in with a password and gives the current one.</summary>
    private static async Task<IResult> ChangePassword(PasswordChange change, HttpContext http, ISessionFactory sessions, NotSecurityOptions options, UiRepository ui)
    {
        if (NotSecurityExtensions.UserOidOf(http.User) is not { } oid)
            return Results.Problem(statusCode: 401);
        using var session = sessions.Create();
        var model = new ModelAccess(session);
        if (!options.PasswordLogin || await model.FindAsync(Class(model, SecurityKnown.UserClass), oid, []) is not { } user
            || Value<string>(user, "PasswordHash") is not { } hash)
            return Results.NotFound();
        if (change.Current == null || !Passwords.Verify(hash, change.Current))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["current"] = [ui.GetMessage(UiMessages.WrongPassword)] });
        if ((change.Password ?? "").Length < options.MinPasswordLength)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = [ui.GetMessage(UiMessages.PasswordTooShort, options.MinPasswordLength)] });
        user.GetType().GetProperty("PasswordHash")!.SetValue(user, Passwords.Hash(change.Password!));
        await session.CommitAsync();
        return ByToken(http, options)
            ? Tokens(oid, http.User.Identity?.Name ?? "", NotSecurityExtensions.TenantOidOf(http.User), PasswordStamp(user))
            : Results.NoContent();
    }

    /// <summary>What me says with nobody signed in: how one signs in.</summary>
    private static JsonObject SignedOut(NotSecurityOptions options, UiRepository ui) => new()
    {
        ["security"] = true,
        ["passwordLogin"] = options.PasswordLogin,
        ["providers"] = new JsonArray([.. options.Providers.Select(p => (JsonNode)new JsonObject { ["name"] = p.Key, ["title"] = p.Value.Title ?? p.Key })]),
        ["user"] = null,
        ["accent"] = Accent(ui),
        ["languages"] = Languages(),
        ["texts"] = AuthTexts(ui),
    };

    /// <summary>The accent colour by theme ("": every other one), null if no layer sets one; here, as the sign-in page has it too.</summary>
    private static JsonNode? Accent(UiRepository ui) => System.Text.Json.JsonSerializer.SerializeToNode(ui.Source.Definition.Accent);

    /// <summary>The languages the user chooses from, by code: the invariant one first, then the others in the project's order.</summary>
    private static JsonArray Languages() => new([.. LocalizationConfig.Current.Languages.Select(l => (JsonNode)l)]);

    private static JsonObject AuthTexts(UiRepository ui) => new(new[] { UiMessages.Username, UiMessages.Password, UiMessages.SignIn, UiMessages.SignOut, UiMessages.SignInWith, UiMessages.ExternalLoginFailed,
        UiMessages.ChangePassword, UiMessages.CurrentPassword, UiMessages.NewPassword, UiMessages.PasswordChanged, UiMessages.Save }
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
