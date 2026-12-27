using Not.Core.Persistence;
using Not.Modules.Security;

namespace Sample.Product;

/// <summary>
/// Known objects of the sample: the server creates them when it starts if they are missing (registered by ProductLayer).
/// A permission the UI asks for, a dispatcher role that has it, and two tenants.
/// </summary>
public static class SampleKnown
{
    public static readonly Known<Permission> ManageStations = new("Sample.Stations.Manage", p => p.Name = "Manage stations");

    public static readonly Known<Role> Dispatcher = new("Sample.Dispatcher", r => r.Name = "Dispatcher");

    // Found by its role and permission.
    public static readonly Known<RolePermission> DispatcherManagesStations = new(s => new { Role = Dispatcher.Get(s), Permission = ManageStations.Get(s) });

    public static readonly Known<Tenant> South = new("S", t => t.Name = "Süd");

    public static readonly Known<Tenant> West = new("W", t => t.Name = "West");
}
