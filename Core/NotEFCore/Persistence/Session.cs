using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;

namespace Not.Core.Persistence
{
    public class Session : ISession
    {
        private static readonly AsyncLocal<Session?> _current = new();
        public static Session? Current
        {
            get => _current.Value;
            internal set => _current.Value = value;
        }

        private readonly IServiceScope _scope;
        public readonly DatabaseContext _dbc;
        private readonly IEntityBroker _broker;

        public IEntityBroker Broker
            => _broker;

        private IAuthorization? _auth;

        /// <summary>From the registered IAuthorizationSource (e.g. the signed-in user of the request), else the system.</summary>
        public IAuthorization Auth
            => _auth ??= _scope.ServiceProvider.GetService<IAuthorizationSource>()?.For(this) ?? Authorization.System;

        internal Session(IServiceScope scope)
        {
            _scope = scope;
            _dbc = _scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            _broker = new EntityBroker(_dbc);
            _dbc.TenantSource = () => Auth.TenantOid;
            _dbc.EnsureTrackerSubscribed();   // new objects get their tenant also before the first query
            Current = this;
        }

        public IQueryable Query(Type type)
        {
            if (!type.IsAssignableTo(typeof(BusinessObject)))
                throw new ArgumentException($"Type must be derived of {typeof(BusinessObject).FullName}", nameof(type));

            var method = _dbc.GetType()
                .GetMethod(nameof(DatabaseContext.Set), Type.EmptyTypes)!;

            var generic = method.MakeGenericMethod(type);
            return (IQueryable)generic.Invoke(_dbc, null)!;
        }

        public IQueryable<BO> Query<BO>()
            where BO : BusinessObject
        {
            return _dbc.Set<BO>();
        }

        public IQueryable<T> SqlQuery<T>(FormattableString sql)
            => _dbc.Database.SqlQuery<T>(sql);

        public void Commit()
        {
            _dbc.SaveChanges();
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
            => _dbc.SaveChangesAsync(cancellationToken);

        public object? GetService(Type type)
            => _scope.ServiceProvider.GetService(type);

        // The provider returns a T[] typed as IEnumerable<object?>; ISession.GetServices<T> relies on that array type.
        public IEnumerable<object> GetServices(Type type)
            => _scope.ServiceProvider.GetServices(type)!;

        public object GetRequiredService(Type type)
            => _scope.ServiceProvider.GetRequiredService(type);

        public void Dispose()
        {
            _dbc.Dispose();
            _scope.Dispose();
            Current = null;
        }
    }
}
