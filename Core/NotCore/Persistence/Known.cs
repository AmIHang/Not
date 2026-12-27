using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Not.Core.Model;
using Not.Core.Service;

namespace Not.Core.Persistence
{
    /// <summary>
    /// An object the application relies on, e.g. a permission or a role: found by its key and created when the server
    /// starts if it is missing (its class implements <see cref="IKnown"/>). The key is its ShortName, or values of
    /// several properties, also references to other known objects:
    /// <c>public static readonly Known&lt;Role&gt; Dispatcher = new("Sample.Dispatcher", r =&gt; r.Name = "Dispatcher");</c>
    /// <c>new Known&lt;RolePermission&gt;(s =&gt; new { Role = Dispatcher.Get(s), Permission = Manage.Get(s) });</c>
    /// A new object gets the key's values, then <c>create</c> fills in the rest; what users change later (e.g. a
    /// role's name) stays; an object is never updated. Declared in code, as static fields, and registered by their
    /// layer (NotLayerBuilder.Known) or with AddKnownObjects. Two of the same key are the same object: the one
    /// registered first (the lower layer's) creates it, and either finds it.
    /// </summary>
    public class Known
    {
        public const string ShortNameProperty = "ShortName";

        private static readonly ConcurrentDictionary<string, Type?> Types = new();
        // While known objects are ensured: the registered ones, and those being created (to stop at a circle).
        private static readonly AsyncLocal<(IReadOnlyList<Known> Registered, HashSet<Known> Creating)?> Ensuring = new();

        /// <param name="className">Full name of a model class that implements <see cref="IKnown"/>.</param>
        /// <param name="key">The key: an object whose properties name properties of the class, with their values.</param>
        public Known(string className, Func<ISession, object> key, Action<BusinessObject, ISession>? create = null)
        {
            ClassName = className;
            Key = key;
            Create = create;
        }

        /// <summary>Found by its ShortName.</summary>
        public Known(string className, string shortName, Action<BusinessObject, ISession>? create = null)
            : this(className, _ => new Dictionary<string, object?> { [ShortNameProperty] = shortName }, create)
            => ShortName = shortName;

        public string ClassName { get; }
        /// <summary>The key, if it is the ShortName.</summary>
        public string? ShortName { get; }
        private Func<ISession, object> Key { get; }
        private Action<BusinessObject, ISession>? Create { get; }

        /// <summary>
        /// The object in <paramref name="session"/>. While known objects are ensured, a missing one is created now: as
        /// the registered known object of that key declares it (so a reference may name it by class and ShortName only).
        /// </summary>
        public BusinessObject Get(ISession session)
        {
            var key = KeyOf(session);
            if (Find(session, key) is { } found)
                return found;
            if (Ensuring.Value is not var (registered, _))
                throw new InvalidOperationException($"The known object {this} does not exist; the server creates the registered ones when it starts.");
            return (registered.FirstOrDefault(Same) ?? this).Ensure(session, key);
        }

        /// <summary>The same known object: this one, or one of the same class and ShortName.</summary>
        internal bool Same(Known other)
            => ReferenceEquals(this, other) || ShortName != null && other.ClassName == ClassName && other.ShortName == ShortName;

        public override string ToString() => ShortName != null ? $"'{ShortName}' ({ClassName})" : $"of {ClassName}";

        /// <summary>Creates the known objects that are missing, in their order; one may <see cref="Get"/> another for its references.</summary>
        public static void EnsureAll(ISession session, IReadOnlyList<Known> known)
        {
            Ensuring.Value = (known, []);
            try
            {
                foreach (var k in known)
                    k.Get(session);
            }
            finally
            {
                Ensuring.Value = null;
            }
        }

        /// <summary>
        /// Creates the object: the key's values and what <c>create</c> fills in first (references to other known
        /// objects may create those), then added and saved on its own, so the next <see cref="Get"/> finds it.
        /// </summary>
        private BusinessObject Ensure(ISession session, List<(PropertyInfo Property, object? Value)> key)
        {
            if (!Ensuring.Value!.Value.Creating.Add(this))
                throw new InvalidOperationException($"The known object {this} refers to itself through other known objects.");
            var item = (BusinessObject)Activator.CreateInstance(TypeOf(ClassName))!;
            foreach (var (property, value) in key)
                property.SetValue(item, value);
            Create?.Invoke(item, session);
            session.Broker.Add(item);
            session.Commit();
            Ensuring.Value!.Value.Creating.Remove(this);
            return item;
        }

        /// <summary>The key's properties of the class, with their values.</summary>
        private List<(PropertyInfo Property, object? Value)> KeyOf(ISession session)
        {
            var type = TypeOf(ClassName);
            var values = Key(session) switch
            {
                IDictionary<string, object?> d => d.Select(p => (Name: p.Key, p.Value)),
                var o => o.GetType().GetProperties().Select(p => (p.Name, Value: p.GetValue(o))),
            };
            var key = values.Select(v => (type.GetProperty(v.Name)
                ?? throw new InvalidOperationException($"The key of the known object {this} names '{v.Name}', which {ClassName} does not have."), v.Value)).ToList();
            if (key.Count == 0)
                throw new InvalidOperationException($"The known object {this} has an empty key.");
            return key;
        }

        /// <summary>The object whose key properties have the key's values; references compare by OID.</summary>
        private BusinessObject? Find(ISession session, List<(PropertyInfo Property, object? Value)> key)
        {
            var type = TypeOf(ClassName);
            var x = Expression.Parameter(type);
            var test = key.Select(k => k.Value switch
            {
                BusinessObject bo => Expression.Equal(Expression.Property(Expression.Property(x, k.Property), nameof(BusinessObject.OID)), Expression.Constant(bo.OID)),
                null => Expression.Equal(Expression.Property(x, k.Property), Expression.Constant(null, k.Property.PropertyType)),
                var v => Expression.Equal(Expression.Property(x, k.Property), Expression.Convert(Expression.Constant(v), k.Property.PropertyType)),
            }).Aggregate(Expression.AndAlso);
            var query = session.Query(type);
            var where = Expression.Call(typeof(Queryable), nameof(Queryable.Where), [type], query.Expression, Expression.Quote(Expression.Lambda(test, x)));
            return query.Provider.CreateQuery(where).Cast<BusinessObject>().FirstOrDefault();
        }

        private static Type TypeOf(string className)
        {
            var type = Types.GetOrAdd(className, name => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null));
            if (type == null || !typeof(BusinessObject).IsAssignableFrom(type) || !typeof(IKnown).IsAssignableFrom(type))
                throw new InvalidOperationException($"'{className}' is no model class that implements {nameof(IKnown)}, so it has no known objects.");
            return type;
        }
    }

    /// <summary>A known object of a model class of this application, see <see cref="Known"/>.</summary>
    public sealed class Known<T> : Known where T : BusinessObject, IKnown
    {
        /// <summary>Found by its ShortName.</summary>
        public Known(string shortName, Action<T>? create = null)
            : base(typeof(T).FullName!, shortName, create == null ? null : (item, _) => create((T)item)) { }

        /// <summary>With the session, e.g. to refer to other known objects: <c>(p, s) =&gt; p.Group = Stations.Get(s)</c>.</summary>
        public Known(string shortName, Action<T, ISession> create)
            : base(typeof(T).FullName!, shortName, (item, session) => create((T)item, session)) { }

        /// <summary>Found by the key's values: <c>s =&gt; new { Group = Stations.Get(s), ShortName = "Manage" }</c>.</summary>
        public Known(Func<ISession, object> key, Action<T>? create = null)
            : base(typeof(T).FullName!, key, create == null ? null : (item, _) => create((T)item)) { }

        public Known(Func<ISession, object> key, Action<T, ISession> create)
            : base(typeof(T).FullName!, key, (item, session) => create((T)item, session)) { }

        public new T Get(ISession session) => (T)base.Get(session);
    }

    /// <summary>The known objects of the application, in the order they were registered.</summary>
    public sealed class KnownObjects
    {
        private readonly List<Known> _all = [];

        public IReadOnlyList<Known> All => _all;

        public void Add(IEnumerable<Known> known)
        {
            foreach (var k in known)
                if (!_all.Any(k.Same))
                    _all.Add(k);
        }

        /// <summary>Creates the known objects that are missing.</summary>
        public void Ensure(ISessionFactory sessions)
        {
            if (_all.Count == 0)
                return;
            using var session = sessions.CreateSystem();
            Known.EnsureAll(session, _all);
        }
    }

    public static class KnownObjectsExtensions
    {
        /// <summary>Registers known objects; the server creates those that are missing when it starts.</summary>
        public static IServiceCollection AddKnownObjects(this IServiceCollection services, params Known[] known)
        {
            var registry = services.Where(d => d.ServiceType == typeof(KnownObjects)).Select(d => d.ImplementationInstance).OfType<KnownObjects>().FirstOrDefault();
            if (registry == null)
                services.AddSingleton(registry = new KnownObjects());
            registry.Add(known);
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NotStartup>());
            return services;
        }

        /// <summary>Registers the known objects declared as static fields or properties of <paramref name="container"/>.</summary>
        public static IServiceCollection AddKnownObjects(this IServiceCollection services, Type container)
            => services.AddKnownObjects([.. container.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Select(m => m switch { FieldInfo f => f.GetValue(null), PropertyInfo p when p.GetIndexParameters().Length == 0 => p.GetValue(null), _ => null })
                .OfType<Known>()]);
    }
}
