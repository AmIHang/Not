using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Not.Core.Persistence;

namespace Not.Core.Service;

/// <summary>
/// What runs when the application starts: the module services are created and merged (so wrong settings stop it before
/// anything else), the missing known objects are created in layer order, then the module services start in layer
/// order, each with a system session. When it stops, the services stop in the reverse order.
/// </summary>
internal sealed class NotStartup(IServiceProvider services) : IHostedService
{
    private readonly List<ModuleService> _started = [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var running = services.GetService<ModuleServiceSet>()?.InStartOrder.ToList() ?? [];

        if (services.GetService<KnownObjects>() is { } known)
            known.Ensure(Sessions);

        foreach (var (registration, service) in running)
        {
            try
            {
                using var session = Sessions.CreateSystem();
                await service.StartAsync(session, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new InvalidOperationException($"The service {service.GetType().Name} of layer '{registration.Layer}' did not start: {e.Message}", e);
            }
            _started.Add(service);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        for (var i = _started.Count - 1; i >= 0; i--)
            await _started[i].StopAsync(cancellationToken);
        _started.Clear();
    }

    private ISessionFactory Sessions => services.GetRequiredService<ISessionFactory>();
}

/// <summary>
/// A module service's settings, its public properties: after its defaults and what the layer set when registering it,
/// the layers' settings files, then the configuration, each under the service's full name.
/// </summary>
internal static class ModuleServiceSettings
{
    /// <summary>Where the configuration (appsettings and the like) holds the settings of the module services.</summary>
    public const string Section = "Not:Services";

    public static void Bind(IServiceProvider provider, ModuleServices registry, string name, ModuleService service)
    {
        Action<BinderOptions> strict = o => o.ErrorOnUnknownConfiguration = true;
        try
        {
            new ConfigurationBuilder().AddInMemoryCollection(registry.Settings).Build().GetSection(name).Bind(service, strict);
            provider.GetService<IConfiguration>()?.GetSection($"{Section}:{name}").Bind(service, strict);
        }
        catch (InvalidOperationException e)
        {
            throw new InvalidDataException($"its settings ({name}) do not fit {service.GetType().FullName}: {e.Message}", e);
        }
    }

    /// <summary>Every service the settings name (by its full name) is registered: a name written wrong stops the start.</summary>
    public static void Check(IServiceProvider provider, ModuleServices registry)
    {
        var layers = registry.Settings.Keys.Select(k => k.Split(':')[0]).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in layers)
            Require(registry, name, "The layers' settings");
        if (provider.GetService<IConfiguration>() is { } configuration)
            foreach (var section in configuration.GetSection(Section).GetChildren())
                Require(registry, section.Key, $"The configuration's {Section}");
    }

    private static void Require(ModuleServices registry, string name, string where)
    {
        if (registry.FindService(name) == null)
            throw new InvalidOperationException($"{where} name the service '{name}', which no layer registers.");
    }
}
