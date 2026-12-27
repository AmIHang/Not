using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;
using Not.Core.Service;

namespace Not.Web;

/// <summary>
/// Returned by AddNotUi to register, in the host, what the UI file refers to by name. What a layer brings along it
/// registers in its own code (NotLayerBuilder, AddNotLayers); one registered here takes the place of a layer's.
/// </summary>
public sealed class NotUiBuilder(IServiceCollection services, LookupFilters filters)
{
    public IServiceCollection Services { get; } = services;

    /// <summary>A filter lookups of <typeparamref name="T"/> can name, e.g. <c>AddLookupFilter&lt;Person&gt;("Employees", q =&gt; q.Where(p =&gt; p.IsEmployee))</c>.</summary>
    public NotUiBuilder AddLookupFilter<T>(string name, Func<IQueryable<T>, IQueryable<T>> filter) where T : BusinessObject
    {
        filters.Add(name, filter);
        return this;
    }
}
