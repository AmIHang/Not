using Not.Core.Persistence;

namespace Not.Core.Service;

/// <summary>
/// A service a layer brings along: <c>public class DocumentService : ModuleService&lt;DocumentService&gt;</c>, registered
/// with <see cref="NotLayerBuilder.Service{TService}"/>. <typeparamref name="TService"/> is the service: a higher layer
/// that registers it again, or a class derived from it (over any number of levels), decides in <see cref="Merge"/> what
/// becomes of the lower one. When the application starts, after the known objects exist, the module services start in
/// layer order (the lowest layer first) with a system session; when it stops, they stop in the reverse order.
/// <para>
/// Its settings are its public properties: their defaults in code, then what the layer sets when it registers the
/// service, then the layers' <c>settings:</c> files, then the configuration (<c>Not:Services:&lt;full name&gt;</c> in
/// appsettings, environment variables, user secrets), all under the full name of <typeparamref name="TService"/>, e.g.
/// <c>Shop.Base.DocumentService</c>. They are set once the service is created, not yet in its constructor.
/// </para>
/// <para>
/// Work that goes on after the start (e.g. a timer) belongs to the service itself: begin it in
/// <see cref="ModuleService.StartAsync"/>, end it in <see cref="ModuleService.StopAsync"/>, and open a session for each
/// piece of work with <see cref="ISessionFactory.CreateSystem"/>. A workflow gets the service with a <c>service:</c> step
/// and calls its methods in expressions.
/// </para>
/// </summary>
public abstract class ModuleService<TService> : ModuleService where TService : ModuleService<TService>
{
    /// <summary>
    /// Called on the service of a higher layer that registers <typeparamref name="TService"/> again or a class derived
    /// from it, before either starts and once both have their settings: what becomes of <paramref name="lower"/>. Take
    /// over what the lower one holds before answering <see cref="ModuleServiceMerge.Replace"/>, or hand over what this one
    /// holds before answering <see cref="ModuleServiceMerge.Merge"/>. By default this one takes the place of the lower one.
    /// </summary>
    protected internal virtual ModuleServiceMerge Merge(TService lower) => ModuleServiceMerge.Replace;

    internal override Type Service => typeof(TService);

    internal override ModuleServiceMerge MergeWith(ModuleService lower) => Merge((TService)lower);
}

/// <summary>What every module service is (see <see cref="ModuleService{TService}"/>, the class to derive from).</summary>
public abstract class ModuleService : IService
{
    private protected ModuleService() { }

    /// <summary>Starts the service; <paramref name="session"/> is a system session, disposed afterwards.</summary>
    public virtual Task StartAsync(ISession session, CancellationToken cancellationToken) => Task.CompletedTask;

    public virtual Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The service this one is (TService of <see cref="ModuleService{TService}"/>).</summary>
    internal abstract Type Service { get; }

    internal abstract ModuleServiceMerge MergeWith(ModuleService lower);

    /// <summary>The service a class of one is: TService of the <see cref="ModuleService{TService}"/> it derives from.</summary>
    internal static Type? ServiceOf(Type type)
    {
        for (var t = type; t != null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ModuleService<>))
                return t.GetGenericArguments()[0];
        return null;
    }
}

/// <summary>What becomes of a lower layer's module service when a higher layer registers it again (<see cref="ModuleService{TService}.Merge"/>).</summary>
public enum ModuleServiceMerge
{
    /// <summary>The higher layer's service takes the place of the lower one, also in the start order; the lower one never starts.</summary>
    Replace,
    /// <summary>The lower one stays: the higher layer's service has put what it holds into it, and is dropped.</summary>
    Merge,
    /// <summary>Both run; asking for the service gives the higher one, asking for all of them (GetServices) both.</summary>
    Parallel,
}
