using System.Linq.Dynamic.Core;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;
using Not.Core.Persistence;
using ISession = Not.Core.Persistence.ISession;

namespace Not.Web;

/// <summary>How users sign in and which users the server creates (e.g. for development).</summary>
public sealed class NotSecurityOptions
{
    /// <summary>Sign in with username and password (users with a password hash): meant for development.</summary>
    public bool PasswordLogin { get; set; }

    /// <summary>
    /// Also sign in with a token instead of the cookie (POST auth/token, auth/refresh), for apps that do not come from
    /// this server. How long the tokens last is set with Configure&lt;BearerTokenOptions&gt;(BearerTokenDefaults.AuthenticationScheme, ...).
    /// </summary>
    public bool TokenLogin { get; set; }

    /// <summary>Other origins whose pages may call this server, e.g. https://localhost for a Capacitor app on Android; none by default. They sign in with a token: the cookie is never sent for them.</summary>
    public List<string> CorsOrigins { get; } = [];

    /// <summary>
    /// With TokenLogin: addresses of apps that a sign-in with a provider may go back to, each compared as a whole, e.g.
    /// https://app.example.com/signin (a verified app link) or org.example.app://signin; none by default.
    /// </summary>
    public List<string> AppReturnUrls { get; } = [];

    /// <summary>The fewest characters a new password needs when a user changes theirs.</summary>
    public int MinPasswordLength { get; set; } = 8;

    /// <summary>Users created when the server starts, if they are missing, with their password and roles (ShortNames of known roles).</summary>
    public List<NotSecurityUser> Users { get; } = [];

    /// <summary>Sign-in providers by name (OpenID Connect, GitHub), e.g. bound from appsettings.</summary>
    public Dictionary<string, NotSecurityProvider> Providers { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record NotSecurityUser(string Username, string Password, params string[] Roles);

/// <summary>
/// The known objects of the framework's security: permissions it asks for and the system administrator role,
/// which has every permission. The classes are those of the Security layer (Core/Modules/Security/security.yaml),
/// which creates these objects (Core/Modules/Security/Logic/SecurityLayer.cs).
/// </summary>
public static class SecurityKnown
{
    public const string UserClass = "Not.Modules.Security.User";
    public const string RoleClass = "Not.Modules.Security.Role";
    public const string PermissionClass = "Not.Modules.Security.Permission";
    public const string UserRoleClass = "Not.Modules.Security.UserRole";
    public const string RolePermissionClass = "Not.Modules.Security.RolePermission";
    public const string TenantClass = "Not.Modules.Security.Tenant";

    /// <summary>Manage users, roles, permissions and tenants.</summary>
    public const string Manage = "Not.Security.Manage";
    /// <summary>Reload the UI files (POST ui/reload).</summary>
    public const string ReloadUi = "Not.Ui.Reload";
    /// <summary>The role with every permission.</summary>
    public const string SystemAdministrator = "Not.SystemAdministrator";

    internal static void Set(object item, params (string Property, object? Value)[] values)
    {
        foreach (var (property, value) in values)
            item.GetType().GetProperty(property)!.SetValue(item, value);
    }
}

public static partial class NotSecurityExtensions
{
    internal const string TenantClaim = "not:tenant";
    /// <summary>In tokens only: a hash of the user's password hash, so a new password ends their refresh tokens.</summary>
    internal const string PasswordClaim = "not:password";
    private const string CookieOrTokenScheme = "not.cookieOrToken";
    private const string CorsPolicy = "not.cors";

    /// <summary>
    /// Requires users to sign in to the UI endpoints and gives sessions of a request the signed-in user
    /// (<c>session.Auth</c>). The model must contain the Security layer, whose roles and permissions come with the
    /// layers (AddNotLayers); the configured users are created here. Call UseNotSecurity on the app.
    /// </summary>
    public static IServiceCollection AddNotSecurity(this IServiceCollection services, Action<NotSecurityOptions>? configure = null)
    {
        var options = new NotSecurityOptions();
        configure?.Invoke(options);
        services.AddSingleton(options).AddHttpContextAccessor().AddSingleton<IAuthorizationSource, RequestAuthorization>().AddSingleton<SignInCodes>();
        var auth = services.AddAuthentication(options.TokenLogin ? CookieOrTokenScheme : CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(cookie =>
        {
            cookie.Cookie.Name = "not.auth";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.SlidingExpiration = true;
            // An API: answer 401/403 instead of redirecting to a login page.
            cookie.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            cookie.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
        });
        if (options.TokenLogin)
            auth.AddBearerToken().AddPolicyScheme(CookieOrTokenScheme, null, o => o.ForwardDefaultSelector =
                http => HasToken(http) ? BearerTokenDefaults.AuthenticationScheme : CookieAuthenticationDefaults.AuthenticationScheme);
        if (options.CorsOrigins.Count > 0)
            services.AddCors(o => o.AddPolicy(CorsPolicy, p => p.WithOrigins([.. options.CorsOrigins]).AllowAnyHeader().AllowAnyMethod()));
        AddProviders(auth, options);
        foreach (var user in options.Users)
            services.AddKnownObjects(UserKnowns(user));
        return services;
    }

    /// <summary>Reads the signed-in user of each request (the authentication cookie or a token) and lets the configured origins call.</summary>
    public static IApplicationBuilder UseNotSecurity(this IApplicationBuilder app)
    {
        if (app.ApplicationServices.GetRequiredService<NotSecurityOptions>().CorsOrigins.Count > 0)
            app.UseCors(CorsPolicy);
        return app.UseAuthentication();
    }

    /// <summary>Whether the request signs in with a token, valid or not; the cookie does not count then.</summary>
    internal static bool HasToken(HttpContext http) => http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.Ordinal);

    /// <summary>A configured user (found by username) and their role assignments (valid in every tenant) as known objects.</summary>
    private static Known[] UserKnowns(NotSecurityUser user)
    {
        var userKnown = new Known(SecurityKnown.UserClass, _ => new { user.Username }, (u, _) =>
            SecurityKnown.Set(u, ("Name", user.Username), ("IsActive", true), ("PasswordHash", Passwords.Hash(user.Password))));
        return [userKnown, .. user.Roles.Select(role =>
            new Known(SecurityKnown.UserRoleClass, s => new { User = userKnown.Get(s), Role = new Known(SecurityKnown.RoleClass, role).Get(s) }))];
    }

    internal static int? UserOidOf(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var oid) ? oid : null;

    internal static int? TenantOidOf(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(TenantClaim), out var oid) ? oid : null;
}

/// <summary>Passwords as salted PBKDF2 hashes: "pbkdf2$iterations$salt$hash".</summary>
internal static class Passwords
{
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string? stored, string password)
    {
        if (stored?.Split('$') is not ["pbkdf2", var iterations, var salt, var hash] || !int.TryParse(iterations, out var count))
            return false;
        var expected = Convert.FromBase64String(hash);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), count, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

/// <summary>The signed-in user of the current request; outside a request (startup, jobs) the system.</summary>
internal sealed class RequestAuthorization(IHttpContextAccessor http) : IAuthorizationSource
{
    public IAuthorization For(ISession session)
    {
        if (http.HttpContext is not { } context)
            return Authorization.System;
        return NotSecurityExtensions.UserOidOf(context.User) is { } user
            ? new UserAuthorization(session, user, context.User.Identity?.Name, NotSecurityExtensions.TenantOidOf(context.User))
            : Authorization.Anonymous;
    }
}

/// <summary>
/// What a signed-in user may do in their current tenant: the roles of their assignments that hold there (an
/// assignment without tenants holds everywhere) and those roles' permissions; a cross-tenant permission holds with
/// an assignment in any tenant. Read once per session, when first asked.
/// </summary>
internal sealed class UserAuthorization(ISession session, int user, string? name, int? tenant) : IAuthorization
{
    private (bool All, HashSet<string> Permissions, HashSet<string> Roles)? _rights;

    public bool IsAuthenticated => true;
    public int? UserOid => user;
    public string? UserName => name;
    public int? TenantOid => tenant;

    public bool IsPermitted(string permission) => Rights.All || Rights.Permissions.Contains(permission);

    public bool IsInRole(string role) => Rights.Roles.Contains(role);

    private (bool All, HashSet<string> Permissions, HashSet<string> Roles) Rights => _rights ??= Load();

    private (bool, HashSet<string>, HashSet<string>) Load()
    {
        var model = new ModelAccess(session);
        Type TypeOf(string name) => model.FindClass(name)?.Type ?? throw new InvalidOperationException($"The model has no class '{name}'; it needs the Security layer.");
        var here = tenant ?? -1;
        // Inactive users may do nothing.
        var roles = session.Query(TypeOf(SecurityKnown.UserRoleClass))
            .Where("User.OID == @0 && User.IsActive == true && (!Tenants.Any() || Tenants.Any(Tenant.OID == @1))", user, here)
            .Select("new (Role.ShortName as ShortName, Role.Name as Name, Role.AllPermissions as All)").ToDynamicList();
        var permissions = session.Query(TypeOf(SecurityKnown.RolePermissionClass))
            .Where("Permission.IsCrossTenant == true ? Role.Users.Any(User.OID == @0 && User.IsActive == true) "
                + ": Role.Users.Any(User.OID == @0 && User.IsActive == true && (!Tenants.Any() || Tenants.Any(Tenant.OID == @1)))", user, here)
            .Select("Permission.ShortName").ToDynamicList<string?>();
        return (roles.Any(r => (bool?)r.All == true), [.. permissions.OfType<string>()],
            [.. roles.SelectMany(r => new[] { (string?)r.ShortName, (string?)r.Name }).OfType<string>()]);
    }
}
