namespace Not.Core.Model
{
    /// <summary>
    /// A class whose objects belong to one tenant. Model classes take it on with
    /// <c>interfaces: [Not.Core.Model.ITenantObject]</c>; the Security layer declares it with the reference
    /// <see cref="TenantReference"/>. A session of a user sees only the objects of the user's current tenant, and a new
    /// object gets that tenant; an object without a tenant belongs to every tenant. Only root classes may take it on:
    /// their derived classes are tenant objects too.
    /// </summary>
    public interface ITenantObject
    {
        public const string TenantReference = "Tenant";
    }
}
