using Not.Core.Persistence;

namespace Not.Core.Service;

/// <summary>
/// A service a layer brings along (<see cref="NotLayerBuilder.Service{TService}"/>), known by its class. When a higher
/// layer registers the same class or one derived from it (over any number of levels), the higher layer's service
/// decides in <see cref="Merge"/> what becomes of the lower one: it takes its place, it goes into it, or both run.
/// When the application starts, after the known objects exist, the module services start in layer order (the lowest
/// layer first) with a system session; when it stops, they stop in the reverse order.
/// <para>
/// Work that goes on after the start (e.g. a timer) belongs to the service itself: begin it in <see cref="StartAsync"/>,
/// end it in <see cref="StopAsync"/>, and open a session for each piece of work with
/// <see cref="ISessionFactory.CreateSystem"/>.
/// </para>
/// </summary>
public abstract class ModuleService : IService
{
    /// <summary>Starts the service; <paramref name="session"/> is a system session, disposed afterwards.</summary>
    public virtual Task StartAsync(ISession session, CancellationToken cancellationToken) => Task.CompletedTask;

    public virtual Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Called on the service of a higher layer that registers the class of <paramref name="lower"/> or one derived
    /// from it, before either starts: what becomes of them. Take over what the lower one holds before answering
    /// <see cref="ModuleServiceMerge.Replace"/>, or hand over what this one holds before answering
    /// <see cref="ModuleServiceMerge.Merge"/>. By default this one takes the place of the lower one.
    /// </summary>
    protected internal virtual ModuleServiceMerge Merge(ModuleService lower) => ModuleServiceMerge.Replace;

    /// <summary>The class of the service's settings, if it has any (<see cref="ModuleService{TSettings}"/>).</summary>
    internal virtual Type? SettingsType => null;

    internal virtual void Initialize(object? settings) { }
}

/// <summary>What becomes of a lower layer's module service when a higher layer registers it again (<see cref="ModuleService.Merge"/>).</summary>
public enum ModuleServiceMerge
{
    /// <summary>The higher layer's service takes the place of the lower one, also in the start order; the lower one never starts.</summary>
    Replace,
    /// <summary>The lower one stays: the higher layer's service has put what it holds into it, and is dropped.</summary>
    Merge,
    /// <summary>Both run; asking for the class gives the higher one, asking for all of them (GetServices) both.</summary>
    Parallel,
}

/// <summary>
/// A module service with settings: <typeparamref name="TSettings"/>'s defaults (property initializers), overlaid by
/// the <c>settings:</c> files of the layers in their order, then by the configuration (<c>Not:Services:&lt;full name&gt;</c>
/// in appsettings, environment variables, user secrets), for what depends on where the application runs. They are
/// under the full name of the class or interface the service was first registered as, e.g. Shop.Mail.IMailService.
/// <see cref="Settings"/> is there once the service is created, not yet in its constructor.
/// </summary>
public abstract class ModuleService<TSettings> : ModuleService where TSettings : class, new()
{
    public TSettings Settings { get; private set; } = null!;

    internal override Type? SettingsType => typeof(TSettings);

    internal override void Initialize(object? settings) => Settings = (TSettings)settings!;
}
