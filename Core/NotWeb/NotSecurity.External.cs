using System.Collections.Concurrent;
using System.Linq.Dynamic.Core;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;
using Not.Core.Persistence;
using ISession = Not.Core.Persistence.ISession;

namespace Not.Web;

/// <summary>
/// A sign-in provider, e.g. from appsettings (Not:Security:Providers:&lt;name&gt;). Its callback, to register with the
/// provider, is /signin-&lt;name&gt;.
/// </summary>
public sealed class NotSecurityProvider
{
    /// <summary>
    /// oidc: OpenID Connect (Entra ID, Keycloak, Google, ...); github: GitHub's OAuth; scheme: an authentication scheme
    /// of this name that the application adds itself and that signs in to <see cref="NotSecurityExtensions.ExternalScheme"/>.
    /// </summary>
    public string Type { get; set; } = "oidc";
    /// <summary>What the sign-in page shows, e.g. Microsoft.</summary>
    public string? Title { get; set; }
    /// <summary>For oidc: the issuer, e.g. https://login.microsoftonline.com/&lt;tenant&gt;/v2.0 or https://accounts.google.com.</summary>
    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    /// <summary>More scopes, e.g. read:org for GitHub's organizations and teams as groups.</summary>
    public List<string> Scopes { get; set; } = [];
    /// <summary>The claim with the user's groups (matched against Role.ProviderGroups).</summary>
    public string GroupsClaim { get; set; } = "groups";
    /// <summary>Create a user at the first sign-in; otherwise only users with a sign-in of this provider (UserLogin) may.</summary>
    public bool CreateUsers { get; set; }
}

public static partial class NotSecurityExtensions
{
    /// <summary>Where a provider puts the user while the sign-in completes (a short-lived cookie).</summary>
    public const string ExternalScheme = "not.external";

    private static void AddProviders(AuthenticationBuilder auth, NotSecurityOptions options)
    {
        if (options.Providers.Count == 0)
            return;
        auth.AddCookie(ExternalScheme, cookie =>
        {
            cookie.Cookie.Name = ExternalScheme;
            cookie.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        });
        foreach (var (name, provider) in options.Providers)
            switch (provider.Type.ToLowerInvariant())
            {
                case "oidc":
                    auth.AddOpenIdConnect(name, provider.Title ?? name, o =>
                    {
                        o.SignInScheme = ExternalScheme;
                        o.Authority = provider.Authority;
                        o.ClientId = provider.ClientId;
                        o.ClientSecret = provider.ClientSecret;
                        o.CallbackPath = $"/signin-{name}";
                        o.SignedOutCallbackPath = $"/signout-callback-{name}";
                        o.RemoteSignOutPath = $"/signout-{name}";
                        o.ResponseType = "code";
                        o.UsePkce = true;
                        o.MapInboundClaims = false;   // keep sub, name, email and the groups claim as the provider names them
                        o.GetClaimsFromUserInfoEndpoint = true;
                        o.ClaimActions.MapJsonKey(provider.GroupsClaim, provider.GroupsClaim);
                        o.Scope.Add("email");
                        foreach (var scope in provider.Scopes)
                            o.Scope.Add(scope);
                    });
                    break;
                case "github":
                    auth.AddOAuth(name, provider.Title ?? name, o => GitHub(o, name, provider));
                    break;
                case "scheme":
                    break;
                default:
                    throw new InvalidOperationException($"The sign-in provider '{name}' has the type '{provider.Type}'; known are oidc, github and scheme.");
            }
    }

    /// <summary>GitHub: the user's id, login, name and email; with read:org their organizations and teams (org/team) as groups.</summary>
    private static void GitHub(OAuthOptions o, string name, NotSecurityProvider provider)
    {
        o.SignInScheme = ExternalScheme;
        o.ClientId = provider.ClientId!;
        o.ClientSecret = provider.ClientSecret!;
        o.CallbackPath = $"/signin-{name}";
        o.AuthorizationEndpoint = "https://github.com/login/oauth/authorize";
        o.TokenEndpoint = "https://github.com/login/oauth/access_token";
        o.UserInformationEndpoint = "https://api.github.com/user";
        o.Scope.Add("read:user");
        o.Scope.Add("user:email");
        foreach (var scope in provider.Scopes)
            o.Scope.Add(scope);
        o.Events.OnCreatingTicket = async context =>
        {
            async Task<JsonElement> Get(string url)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.UserAgent.ParseAdd("NotFramework");
                using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
                response.EnsureSuccessStatusCode();
                return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(context.HttpContext.RequestAborted));
            }
            string? Text(JsonElement e, string property) => e.TryGetProperty(property, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;

            var identity = context.Identity!;
            var user = await Get(o.UserInformationEndpoint);
            foreach (var (type, value) in new[] { ("sub", Text(user, "id")), ("preferred_username", Text(user, "login")), ("name", Text(user, "name")), ("email", Text(user, "email")) })
                if (value != null)
                    identity.AddClaim(new Claim(type, value));
            if (!o.Scope.Contains("read:org"))
                return;
            // shortcut: the first 100 organizations and teams, page further when users have more.
            foreach (var org in (await Get("https://api.github.com/user/orgs?per_page=100")).EnumerateArray())
                identity.AddClaim(new Claim(provider.GroupsClaim, Text(org, "login")!));
            foreach (var team in (await Get("https://api.github.com/user/teams?per_page=100")).EnumerateArray())
                identity.AddClaim(new Claim(provider.GroupsClaim, $"{Text(team.GetProperty("organization"), "login")}/{Text(team, "slug")}"));
        };
    }
}

/// <summary>
/// The codes with which a provider's sign-in goes back to an app, which redeems them for tokens: each works once, for a
/// minute, and only with the secret whose challenge (base64url of its SHA-256) the app started with.
/// </summary>
// shortcut: in the memory of this server, use a shared store when several servers answer without sticky sessions.
internal sealed class SignInCodes(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, (int User, string Challenge, DateTimeOffset Expires)> _codes = new();

    public string Create(int user, string challenge)
    {
        var now = time.GetUtcNow();
        foreach (var (old, entry) in _codes)
            if (now >= entry.Expires)
                _codes.TryRemove(old, out _);
        var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _codes[code] = (user, challenge, now.AddMinutes(1));
        return code;
    }

    /// <summary>The user the code is for, null if it does not work; a wrong secret uses it up, too.</summary>
    public int? Redeem(string? code, string? secret)
    {
        if (code == null || secret == null || !_codes.TryRemove(code, out var entry) || time.GetUtcNow() >= entry.Expires)
            return null;
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(challenge), Encoding.UTF8.GetBytes(entry.Challenge)) ? entry.User : null;
    }
}

/// <summary>The user of a sign-in with a provider: found by their sign-in (UserLogin), or created if the provider may.</summary>
internal static class ExternalUsers
{
    /// <summary>
    /// The active user of the sign-in, with the roles of their groups (assignments FromProvider, for every tenant);
    /// null if there is none.
    /// </summary>
    public static BusinessObject? SignIn(ISession session, string providerName, NotSecurityProvider provider, ClaimsPrincipal external)
    {
        if ((external.FindFirst("sub") ?? external.FindFirst(ClaimTypes.NameIdentifier))?.Value is not { Length: > 0 } subject)
            return null;
        var model = new ModelAccess(session);
        Type Class(string name) => model.FindClass(name)?.Type ?? throw new InvalidOperationException($"The model has no class '{name}'; it needs the Security layer.");

        var user = session.Query(Class(SecurityKnown.UserClass)).Where("Logins.Any(Provider == @0 && Subject == @1)", providerName, subject)
            .ToDynamicList<BusinessObject>().FirstOrDefault();
        if (user == null)
        {
            if (!provider.CreateUsers)
                return null;
            user = Create(session, Class(SecurityKnown.UserClass), providerName, subject, external);
            var login = (BusinessObject)Activator.CreateInstance(model.FindClass("Not.Modules.Security.UserLogin")!.Type)!;
            SecurityKnown.Set(login, ("Provider", providerName), ("Subject", subject), ("User", user));
            session.Broker.Add(login);
        }
        if (user.GetType().GetProperty("IsActive")!.GetValue(user) is not true)
            return null;

        var groups = external.FindAll(provider.GroupsClaim).Select(c => c.Value).ToHashSet();
        bool Gives(BusinessObject role) => ((string?)role.GetType().GetProperty("ProviderGroups")!.GetValue(role) ?? "")
            .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(g => groups.Contains(g) || g.StartsWith(providerName + ":", StringComparison.OrdinalIgnoreCase) && groups.Contains(g[(providerName.Length + 1)..]));
        var wanted = session.Query(Class(SecurityKnown.RoleClass)).Where("ProviderGroups != null && ProviderGroups != \"\"")
            .ToDynamicList<BusinessObject>().Where(Gives).ToList();
        var assigned = session.Query(Class(SecurityKnown.UserRoleClass)).Where("User.OID == @0", user.OID)
            .Select("new (it as Assignment, Role.OID as Role, FromProvider as FromProvider)").ToDynamicList();
        foreach (var a in assigned.Where(a => (bool?)a.FromProvider == true && wanted.All(r => r.OID != (int)a.Role)))
            session.Broker.Delete((BusinessObject)a.Assignment);
        foreach (var role in wanted.Where(r => assigned.All(a => (int)a.Role != r.OID)))
        {
            var assignment = (BusinessObject)Activator.CreateInstance(Class(SecurityKnown.UserRoleClass))!;
            SecurityKnown.Set(assignment, ("User", user), ("Role", role), ("FromProvider", true));
            session.Broker.Add(assignment);
        }
        session.Commit();
        return user;
    }

    /// <summary>A new user named as the provider says (preferred username, else email), or provider:subject if that name is taken.</summary>
    private static BusinessObject Create(ISession session, Type type, string providerName, string subject, ClaimsPrincipal external)
    {
        string? Claim(string name) => external.FindFirst(name)?.Value is { Length: > 0 } v ? v : null;
        var username = Claim("preferred_username") ?? Claim("email") ?? $"{providerName}:{subject}";
        if (session.Query(type).Any("Username == @0", username))
            username = $"{providerName}:{subject}";
        var user = (BusinessObject)Activator.CreateInstance(type)!;
        SecurityKnown.Set(user, ("Username", username), ("Name", Claim("name") ?? username), ("Email", Claim("email")), ("IsActive", true));
        session.Broker.Add(user);
        return user;
    }
}
