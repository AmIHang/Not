using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Not.Core.Service;

/// <summary>
/// The module services the layers registered, in layer order. A service is the class or interface it was first
/// registered as (<see cref="ModuleServiceRegistration.Service"/>): a later registration of it, of a class derived from
/// it or of another implementation of the interface is the same service, and when the application starts each higher
/// one decides in <see cref="ModuleService.Merge"/> what becomes of the lower one.
/// </summary>
public sealed class ModuleServices
{
    private readonly List<ModuleServiceRegistration> _all = [];
    // The classes and interfaces the services were first registered as.
    private readonly List<Type> _services = [];

    public IReadOnlyList<ModuleServiceRegistration> All => _all;

    /// <summary>The layers' merged settings (see <see cref="INotLayers.Settings"/>).</summary>
    public IReadOnlyDictionary<string, string?> Settings { get; internal set; } = new Dictionary<string, string?>();

    /// <summary>The registrations of the service first registered as <paramref name="service"/>, in layer order.</summary>
    public IEnumerable<ModuleServiceRegistration> Of(Type service) => _all.Where(r => r.Service == service);

    /// <summary>The service whose settings are under <paramref name="name"/> (its full name, see <see cref="NameOf"/>).</summary>
    internal Type? Find(string name) => _services.FirstOrDefault(s => string.Equals(NameOf(s), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The full name of a class or interface, with its namespace (and the classes a nested one is in): what its settings
    /// are under, e.g. <c>Shop.Mail.IMailService</c>.
    /// </summary>
    public static string NameOf(Type type)
    {
        static string Plain(Type t) => t.Name.Split('`')[0];
        var name = Plain(type);
        for (var outer = type.DeclaringType; outer != null; outer = outer.DeclaringType)
            name = $"{Plain(outer)}.{name}";
        return type.Namespace is { Length: > 0 } ns ? $"{ns}.{name}" : name;
    }

    /// <summary>Adds a registration to the service it is, or a new service; gives that service.</summary>
    internal Type Add(string layer, Type registeredAs, Type implementation)
    {
        var services = _services.Where(s => s.IsAssignableFrom(implementation)).ToList();
        if (services.Count > 1)
            throw new InvalidOperationException($"Layer '{layer}' registers {implementation.FullName}, which is more than one service: {string.Join(", ", services.Select(s => s.FullName))}.");
        var service = services.SingleOrDefault();
        if (service == null)
            _services.Add(service = registeredAs);
        _all.Add(new ModuleServiceRegistration(service, layer, registeredAs, implementation));
        return service;
    }

    /// <summary>
    /// Registers every class a module service is found by: the class it was registered as, its implementation and
    /// that one's base classes. Asking for one gives the highest layer's service of it, asking for all (GetServices)
    /// every one of it in start order.
    /// </summary>
    internal void Register(IServiceCollection services)
    {
        var types = _all.SelectMany(r => BaseClasses(r.ImplementationType).Prepend(r.RegisteredAs)).Append(typeof(ModuleService)).Distinct();
        foreach (var type in types)
        {
            services.AddSingleton(type, provider => provider.GetRequiredService<ModuleServiceSet>().Latest(type));
            services.AddSingleton(typeof(IEnumerable<>).MakeGenericType(type), provider => provider.GetRequiredService<ModuleServiceSet>().All(type));
        }
        services.AddSingleton(provider => new ModuleServiceSet(provider, this));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NotStartup>());
    }

    /// <summary>A class and its base classes down to (not including) ModuleService and ModuleService&lt;TSettings&gt;.</summary>
    private static IEnumerable<Type> BaseClasses(Type type)
    {
        for (var t = type; t != null && t != typeof(ModuleService) && !(t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ModuleService<>)); t = t.BaseType)
            yield return t;
    }
}

/// <summary>
/// A registration of a module service: the service (the class or interface it was first registered as), the layer, the
/// class or interface this registration is found by, and its implementation.
/// </summary>
public sealed record ModuleServiceRegistration(Type Service, string Layer, Type RegisteredAs, Type ImplementationType);

/// <summary>
/// The module services that run: created in layer order with their settings, each higher one of a family merged with
/// the lower one (<see cref="ModuleService.Merge"/>). Created once, at the start (or when one is first asked for).
/// </summary>
internal sealed class ModuleServiceSet : IDisposable
{
    private sealed record Running(ModuleServiceRegistration Registration, ModuleService Service, int Order, int Index);

    private readonly List<Running> _running = [];

    public ModuleServiceSet(IServiceProvider provider, ModuleServices registry)
    {
        ModuleServiceSettings.Check(provider, registry);
        for (var i = 0; i < registry.All.Count; i++)
        {
            var registration = registry.All[i];
            var service = Create(provider, registry, registration);
            var family = _running.Where(r => r.Registration.Service == registration.Service).ToList();
            // The lower one: the latest this one derives from, else the latest of the family (e.g. of its interface).
            var lower = family.LastOrDefault(r => r.Service.GetType().IsAssignableFrom(registration.ImplementationType)) ?? family.LastOrDefault();
            if (lower == null)
            {
                _running.Add(new Running(registration, service, i, i));
                continue;
            }
            ModuleServiceMerge merge;
            try
            {
                merge = service.Merge(lower.Service);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"{Describe(registration)} could not merge with layer '{lower.Registration.Layer}''s: {e.Message}", e);
            }
            switch (merge)
            {
                case ModuleServiceMerge.Replace:
                    _running[_running.IndexOf(lower)] = new Running(registration, service, lower.Order, i);
                    (lower.Service as IDisposable)?.Dispose();
                    break;
                case ModuleServiceMerge.Merge:
                    (service as IDisposable)?.Dispose();
                    break;
                case ModuleServiceMerge.Parallel:
                    _running.Add(new Running(registration, service, i, i));
                    break;
                default:
                    throw new InvalidOperationException($"{Describe(registration)} answered {merge} to Merge, which is no {nameof(ModuleServiceMerge)}.");
            }
        }
        _running.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>The services that run, in start order, with the registration that made each.</summary>
    public IEnumerable<(ModuleServiceRegistration Registration, ModuleService Service)> InStartOrder
        => _running.Select(r => (r.Registration, r.Service));

    /// <summary>The highest layer's running service of <paramref name="type"/>.</summary>
    public object Latest(Type type)
        => _running.Where(r => type.IsInstanceOfType(r.Service)).MaxBy(r => r.Index)?.Service
            ?? throw new InvalidOperationException($"No module service of {type.FullName} runs: a higher layer's merged into another one.");

    /// <summary>Every running service of <paramref name="type"/>, in start order, as an array of it.</summary>
    public Array All(Type type)
    {
        var services = _running.Select(r => r.Service).Where(type.IsInstanceOfType).ToArray();
        var array = Array.CreateInstance(type, services.Length);
        Array.Copy(services, array, services.Length);
        return array;
    }

    private static ModuleService Create(IServiceProvider provider, ModuleServices registry, ModuleServiceRegistration registration)
    {
        try
        {
            var service = (ModuleService)ActivatorUtilities.CreateInstance(provider, registration.ImplementationType);
            service.Initialize(ModuleServiceSettings.Bind(provider, registry, ModuleServices.NameOf(registration.Service), service.SettingsType));
            return service;
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException)
        {
            throw new InvalidOperationException($"{Describe(registration)} cannot be created: {e.Message}", e);
        }
    }

    private static string Describe(ModuleServiceRegistration registration)
        => $"The service {registration.ImplementationType.Name} of layer '{registration.Layer}'";

    public void Dispose()
    {
        for (var i = _running.Count - 1; i >= 0; i--)
            (_running[i].Service as IDisposable)?.Dispose();
        _running.Clear();
    }
}
