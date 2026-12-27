using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Not.Core.Service;

/// <summary>
/// The module services the layers registered, in layer order. A registration is of the service TService of the
/// <see cref="ModuleService{TService}"/> its class derives from (<see cref="ModuleServiceRegistration.Service"/>); when
/// the application starts, each higher registration of a service decides in its Merge what becomes of the lower one.
/// </summary>
public sealed class ModuleServices
{
    private readonly List<ModuleServiceRegistration> _all = [];

    public IReadOnlyList<ModuleServiceRegistration> All => _all;

    /// <summary>The layers' merged settings (see <see cref="INotLayers.Settings"/>).</summary>
    public IReadOnlyDictionary<string, string?> Settings { get; internal set; } = new Dictionary<string, string?>();

    /// <summary>The registrations of <paramref name="service"/> (a TService), in layer order.</summary>
    public IEnumerable<ModuleServiceRegistration> Of(Type service) => _all.Where(r => r.Service == service);

    /// <summary>
    /// Every class and interface a module service is found by: the one it was registered as, its class and that one's
    /// base classes down to its service.
    /// </summary>
    public IEnumerable<Type> Types
        => _all.SelectMany(r => BaseClasses(r.ImplementationType).Prepend(r.RegisteredAs)).Distinct();

    /// <summary>The class or interface a module service is found by, by its full name (see <see cref="NameOf"/>), e.g. for a workflow's service step.</summary>
    public Type? FindType(string name) => Types.FirstOrDefault(t => string.Equals(NameOf(t), name, StringComparison.Ordinal));

    /// <summary>The service whose settings are under <paramref name="name"/>, its full name.</summary>
    internal Type? FindService(string name)
        => _all.Select(r => r.Service).FirstOrDefault(s => string.Equals(NameOf(s), name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The full name of a class or interface, with its namespace (and the classes a nested one is in): what a service's
    /// settings are under and what a workflow names it by, e.g. <c>Shop.Mail.MailService</c>.
    /// </summary>
    public static string NameOf(Type type)
    {
        static string Plain(Type t) => t.Name.Split('`')[0];
        var name = Plain(type);
        for (var outer = type.DeclaringType; outer != null; outer = outer.DeclaringType)
            name = $"{Plain(outer)}.{name}";
        return type.Namespace is { Length: > 0 } ns ? $"{ns}.{name}" : name;
    }

    /// <summary>Adds a registration of the service its class is; gives that service.</summary>
    internal Type Add(string layer, Type registeredAs, Type implementation, Action<object>? configure)
    {
        if (implementation.IsAbstract)
            throw new InvalidOperationException($"Layer '{layer}' registers {implementation.FullName}, which is abstract.");
        var service = ModuleService.ServiceOf(implementation)!;
        if (!service.IsAssignableFrom(implementation))
            throw new InvalidOperationException($"Layer '{layer}' registers {implementation.FullName} as a ModuleService<{service.Name}>, " +
                $"but it is no {service.FullName}: derive it from {service.Name}, or name itself (ModuleService<{implementation.Name}>).");
        _all.Add(new ModuleServiceRegistration(service, layer, registeredAs, implementation) { Configure = configure });
        return service;
    }

    /// <summary>
    /// Registers every class a module service is found by (see <see cref="Types"/>): asking for one gives the highest
    /// layer's running service of it, asking for all (GetServices) every running one of it in start order.
    /// </summary>
    internal void Register(IServiceCollection services)
    {
        foreach (var type in Types.Append(typeof(ModuleService)).Distinct())
        {
            services.AddSingleton(type, provider => provider.GetRequiredService<ModuleServiceSet>().Latest(type));
            services.AddSingleton(typeof(IEnumerable<>).MakeGenericType(type), provider => provider.GetRequiredService<ModuleServiceSet>().All(type));
        }
        services.TryAddSingleton(provider => new ModuleServiceSet(provider, this));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NotStartup>());
    }

    /// <summary>A class and its base classes down to (not including) ModuleService&lt;TService&gt;.</summary>
    private static IEnumerable<Type> BaseClasses(Type type)
    {
        for (var t = type; t != null && !(t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ModuleService<>)); t = t.BaseType)
            yield return t;
    }
}

/// <summary>
/// A registration of a module service: the service (TService), the layer, the class or interface this registration is
/// found by, and its class.
/// </summary>
public sealed record ModuleServiceRegistration(Type Service, string Layer, Type RegisteredAs, Type ImplementationType)
{
    /// <summary>What the layer sets when it registers the service.</summary>
    internal Action<object>? Configure { get; init; }
}

/// <summary>
/// The module services that run: created in layer order with their settings, each higher registration of a service
/// merged with the lower one (ModuleService&lt;TService&gt;.Merge). Created once, at the start (or when one is first
/// asked for).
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
            var same = _running.Where(r => r.Registration.Service == registration.Service).ToList();
            // The lower one: the latest this one derives from, else the latest of the service.
            var lower = same.LastOrDefault(r => r.Service.GetType().IsAssignableFrom(registration.ImplementationType)) ?? same.LastOrDefault();
            if (lower == null)
            {
                _running.Add(new Running(registration, service, i, i));
                continue;
            }
            ModuleServiceMerge merge;
            try
            {
                merge = service.MergeWith(lower.Service);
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

    /// <summary>The service with its settings: what the layer set when registering it, then the layers' files, then the configuration.</summary>
    private static ModuleService Create(IServiceProvider provider, ModuleServices registry, ModuleServiceRegistration registration)
    {
        try
        {
            var service = (ModuleService)ActivatorUtilities.CreateInstance(provider, registration.ImplementationType);
            registration.Configure?.Invoke(service);
            ModuleServiceSettings.Bind(provider, registry, ModuleServices.NameOf(registration.Service), service);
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
