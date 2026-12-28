using Microsoft.Extensions.DependencyInjection;
using Not.Core.Persistence;
using Not.Core.Service;

namespace Not.Modules.Security;

/// <summary>
/// What the Security layer brings along: the permissions the framework asks for and the system administrator role,
/// which has every permission. Their ShortNames are those of SecurityKnown in the web layer, which asks for them.
/// And the audit trail of the IAudit objects.
/// </summary>
static partial class SecurityLayer
{
    private static readonly Known<Permission> Manage = new("Not.Security.Manage", p => p.Name = "Manage users, roles and tenants");

    private static readonly Known<Permission> ReloadUi = new("Not.Ui.Reload", p => p.Name = "Reload the UI files");

    private static readonly Known<Role> SystemAdministrator = new("Not.SystemAdministrator", r =>
        (r.Name, r.IsSystem, r.AllPermissions) = ("System administrator", true, true));

    static partial void Register(NotLayerBuilder layer)
        => layer.Known(Manage, ReloadUi, SystemAdministrator).Services.AddSingleton<ICommitInterceptor, AuditTrail>();
}
