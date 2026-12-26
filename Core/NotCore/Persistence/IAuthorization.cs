namespace Not.Core.Persistence
{
    /// <summary>
    /// Who works with a session and what they may do: <c>session.Auth</c>, in code and in the expressions of UI and
    /// workflow files, e.g. <c>session.Auth.IsPermitted("Sample.Stations.Manage")</c>. A user may do only what one of
    /// their roles permits in the current tenant.
    /// </summary>
    public interface IAuthorization
    {
        /// <summary>A signed-in user (or code that runs as the system).</summary>
        bool IsAuthenticated { get; }

        /// <summary>The OID of the signed-in user; null for the system and for anonymous requests.</summary>
        int? UserOid { get; }

        string? UserName { get; }

        /// <summary>The tenant the user works in; null where there are no tenants.</summary>
        int? TenantOid { get; }

        /// <summary>Whether a role of the user permits <paramref name="permission"/> (a permission's ShortName) in the current tenant.</summary>
        bool IsPermitted(string permission);

        /// <summary>Whether the user has the role with this ShortName or name in the current tenant.</summary>
        bool IsInRole(string role);
    }

    /// <summary>Gives a session its <see cref="ISession.Auth"/>, e.g. from the signed-in user of the current request.</summary>
    public interface IAuthorizationSource
    {
        IAuthorization For(ISession session);
    }

    public static class Authorization
    {
        /// <summary>Code that runs on its own, without a user (startup, jobs, a host without security): may do everything.</summary>
        public static IAuthorization System { get; } = new Fixed(true, "system");

        /// <summary>A request nobody signed in for: may do nothing.</summary>
        public static IAuthorization Anonymous { get; } = new Fixed(false, null);

        private sealed class Fixed(bool all, string? name) : IAuthorization
        {
            public bool IsAuthenticated => all;
            public int? UserOid => null;
            public string? UserName => name;
            public int? TenantOid => null;
            public bool IsPermitted(string permission) => all;
            public bool IsInRole(string role) => all;
        }
    }
}
