using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;

namespace Not.Web;

/// <summary>Filters that lookups refer to by name (<c>filter:</c> in the UI file) to restrict their choices.</summary>
public sealed class UiLookupFilters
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
        => (Delegate)typeof(UiLookupFilters).GetMethod(nameof(AdaptTo), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .MakeGenericMethod(type, baseType).Invoke(null, [filter])!;

    private static Func<IQueryable<T>, IQueryable<T>> AdaptTo<T, TBase>(Func<IQueryable<TBase>, IQueryable<TBase>> filter)
        where T : TBase
        => query => filter(query.Cast<TBase>()).Cast<T>();
}

/// <summary>Returned by AddNotUi to register what the UI file refers to by name.</summary>
public sealed class NotUiBuilder(IServiceCollection services, UiLookupFilters filters, UiWorkflowSteps steps)
{
    public IServiceCollection Services { get; } = services;

    /// <summary>A filter lookups of <typeparamref name="T"/> can name, e.g. <c>AddLookupFilter&lt;Person&gt;("Employees", q =&gt; q.Where(p =&gt; p.IsEmployee))</c>.</summary>
    public NotUiBuilder AddLookupFilter<T>(string name, Func<IQueryable<T>, IQueryable<T>> filter) where T : BusinessObject
    {
        filters.Add(name, filter);
        return this;
    }

    /// <summary>
    /// A workflow step written in code, run by name (<c>run: { name: ..., variable: ... }</c>); what it returns goes to
    /// the variable, e.g. <c>AddWorkflowStep("countContacts", c =&gt; c.Session.Query&lt;Contact&gt;().Count())</c>.
    /// </summary>
    public NotUiBuilder AddWorkflowStep(string name, Func<UiWorkflowContext, object?> step)
    {
        steps.Add(name, context => Task.FromResult(step(context)));
        return this;
    }

    /// <summary>An asynchronous workflow step written in code; see the other overload.</summary>
    public NotUiBuilder AddWorkflowStep(string name, Func<UiWorkflowContext, Task<object?>> step)
    {
        steps.Add(name, step);
        return this;
    }
}
