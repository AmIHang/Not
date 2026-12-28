using Microsoft.Extensions.DependencyInjection;
using Not.Core.Localization;
using Not.Core.Model;
using Not.Core.Persistence;

namespace Not.Core.Service;

/// <summary>
/// The layers of a model, as the generator writes them for its top layer (e.g. <c>ProductLayers</c> next to
/// <c>ProductModel</c>): every layer's registration in layer order, the lowest first, and the merged settings of the
/// layers' <c>settings:</c> files. A host takes all of it with <c>services.AddNotLayers&lt;ProductLayers&gt;()</c>.
/// </summary>
public interface INotLayers
{
    /// <summary>Calls each layer's <c>Register</c> (see <see cref="NotLayerBuilder"/>), the lowest first.</summary>
    static abstract void Register(NotLayerBuilder layers);

    /// <summary>The settings of the module services, merged over the layers: keys such as <c>Shop.Mail.MailService:Sender</c>.</summary>
    static abstract IReadOnlyDictionary<string, string?> Settings { get; }

    /// <summary>
    /// The languages the project file names, as codes, the invariant one first (see <see cref="LocalizationConfig"/>);
    /// none: it names none, and the current configuration stays.
    /// </summary>
    static virtual IReadOnlyList<string> Languages => [];
}

/// <summary>
/// What a layer brings along, registered in its code: the generator gives every layer a class <c>&lt;Layer&gt;Layer</c>
/// in the layer's namespace with a partial method to implement there, e.g. for the layer Base:
/// <code>
/// static partial class BaseLayer
/// {
///     static partial void Register(NotLayerBuilder layer) =&gt; layer
///         .Known(typeof(BaseKnown))
///         .Service&lt;DocumentService&gt;(s =&gt; s.Folder = "data/templates")
///         .LookupFilter&lt;Station&gt;("WithRegion", q =&gt; q.Where(s =&gt; s.Region != null));
/// }
/// </code>
/// Every application built on the layer has all of it, the way the layer declares it. A higher layer may register a
/// lower one's service again or a class derived from it, and that one decides what becomes of the lower one
/// (<see cref="ModuleService{TService}.Merge"/>); a lookup filter of the same name takes the place of the lower one; a
/// known object of the same key as a lower one is the same object, which the lower one creates.
/// </summary>
public sealed class NotLayerBuilder
{
    private readonly ModuleServices _services;
    private readonly LookupFilters _filters;
    // What the current layer registered, to find one registered twice in the same layer.
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    internal NotLayerBuilder(IServiceCollection services, IReadOnlyDictionary<string, string?> settings)
    {
        Services = services;
        _services = services.Instance<ModuleServices>();
        _services.Settings = settings;
        _filters = services.Instance<LookupFilters>();
    }

    /// <summary>For services that are no module services: registered as usual, the later registration wins.</summary>
    public IServiceCollection Services { get; }

    /// <summary>The layer registering now.</summary>
    public string Layer { get; private set; } = "";

    /// <summary>The generated code calls this before each layer's registration.</summary>
    public NotLayerBuilder Begin(string layer)
    {
        Layer = layer;
        _names.Clear();
        return this;
    }

    /// <summary>
    /// A module service (see <see cref="ModuleService{TService}"/>), found by its class, its base classes and as
    /// <see cref="ModuleService"/>; <paramref name="configure"/> sets its settings, e.g. <c>s =&gt; s.Folder = "data"</c>.
    /// </summary>
    public NotLayerBuilder Service<TService>(Action<TService>? configure = null) where TService : ModuleService
        => Service(typeof(TService), typeof(TService), configure == null ? null : s => configure((TService)s));

    /// <summary>
    /// A module service also found by <typeparamref name="TService"/>, e.g. an interface:
    /// <c>layer.Service&lt;IMailService, SmtpMailService&gt;()</c>.
    /// </summary>
    public NotLayerBuilder Service<TService, TImplementation>(Action<TImplementation>? configure = null)
        where TService : class
        where TImplementation : ModuleService, TService
        => Service(typeof(TService), typeof(TImplementation), configure == null ? null : s => configure((TImplementation)s));

    private NotLayerBuilder Service(Type registeredAs, Type implementation, Action<object>? configure)
    {
        var service = _services.Add(Layer, registeredAs, implementation, configure);
        Unique("service", ModuleServices.NameOf(service));
        return this;
    }

    /// <summary>Known objects; the server creates those that are missing when it starts, in layer order.</summary>
    public NotLayerBuilder Known(params Known[] known)
    {
        Services.AddKnownObjects(known);
        return this;
    }

    /// <summary>The known objects declared as static fields or properties of <paramref name="container"/>.</summary>
    public NotLayerBuilder Known(Type container)
    {
        Services.AddKnownObjects(container);
        return this;
    }

    /// <summary>A filter lookups of <typeparamref name="T"/> can name, e.g. <c>LookupFilter&lt;Person&gt;("Employees", q =&gt; q.Where(p =&gt; p.IsEmployee))</c>.</summary>
    public NotLayerBuilder LookupFilter<T>(string name, Func<IQueryable<T>, IQueryable<T>> filter) where T : BusinessObject
    {
        Unique($"lookup filter of {typeof(T).FullName}", name);
        _filters.Add(name, filter);
        return this;
    }

    private void Unique(string kind, string name)
    {
        if (!_names.Add($"{kind}\n{name}"))
            throw new InvalidOperationException($"Layer '{Layer}' registers the {kind} '{name}' twice.");
    }

    /// <summary>Registers the module services, now that every layer has put its own in place.</summary>
    internal void Complete() => _services.Register(Services);
}

public static class NotLayerExtensions
{
    /// <summary>
    /// Registers what the layers bring along (module services, known objects, lookup filters) the way they declare it:
    /// <c>services.AddNotLayers&lt;ProductLayers&gt;()</c>, with the class the generator writes for the top layer.
    /// The project's languages become the <see cref="LocalizationConfig"/>.
    /// </summary>
    public static IServiceCollection AddNotLayers<TLayers>(this IServiceCollection services) where TLayers : INotLayers
    {
        if (TLayers.Languages is { Count: > 0 } languages)
            LocalizationConfig.Current = LocalizationConfig.Of(languages);
        var builder = new NotLayerBuilder(services, TLayers.Settings);
        TLayers.Register(builder);
        builder.Complete();
        return services;
    }

    /// <summary>The one instance of <typeparamref name="T"/> in <paramref name="services"/>: the one registered, else a new one.</summary>
    public static T Instance<T>(this IServiceCollection services) where T : class, new()
    {
        if (services.Where(d => d.ServiceType == typeof(T)).Select(d => d.ImplementationInstance).OfType<T>().FirstOrDefault() is { } existing)
            return existing;
        var instance = new T();
        services.AddSingleton(instance);
        return instance;
    }
}
