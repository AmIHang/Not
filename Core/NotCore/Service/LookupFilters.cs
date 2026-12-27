using Not.Core.Model;

namespace Not.Core.Service;

/// <summary>
/// Filters that lookups refer to by name (<c>filter:</c> in the UI file) to restrict their choices. A layer registers
/// them in its code (<see cref="NotLayerBuilder.LookupFilter{T}"/>); one of the same class and name in a higher layer
/// takes the place of the lower one.
/// </summary>
public sealed class LookupFilters
{
    private readonly Dictionary<(Type, string), Delegate> _filters = [];

    public void Add<T>(string name, Func<IQueryable<T>, IQueryable<T>> filter) where T : BusinessObject
        => _filters[(typeof(T), name)] = filter;

    /// <summary>The filter registered for the class or one of its base classes.</summary>
    public Delegate? Find(Type type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
            if (_filters.TryGetValue((t, name), out var filter))
                // A base class filter is typed for the base class; adapt it to queries of the derived class.
                return t == type ? filter : Adapt(type, t, filter);
        return null;
    }

    private static Delegate Adapt(Type type, Type baseType, Delegate filter)
        => (Delegate)typeof(LookupFilters).GetMethod(nameof(AdaptTo), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .MakeGenericMethod(type, baseType).Invoke(null, [filter])!;

    private static Func<IQueryable<T>, IQueryable<T>> AdaptTo<T, TBase>(Func<IQueryable<TBase>, IQueryable<TBase>> filter)
        where T : TBase
        => query => filter(query.Cast<TBase>()).Cast<T>();
}
