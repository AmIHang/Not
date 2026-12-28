using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Model;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using EFState = Microsoft.EntityFrameworkCore.EntityState;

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

        /// <summary>
        /// As the session was created with (a system session), else from the registered IAuthorizationSource (e.g. the
        /// signed-in user of the request), else the system.
        /// </summary>
        public IAuthorization Auth
            => _auth ??= _scope.ServiceProvider.GetService<IAuthorizationSource>()?.For(this) ?? Authorization.System;

        internal Session(IServiceScope scope, IAuthorization? auth = null)
        {
            _scope = scope;
            _auth = auth;
            _dbc = _scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            _broker = new EntityBroker(_dbc);
            _dbc.TenantSource = () => Auth.TenantOid;
            _dbc.EnsureTrackerSubscribed();   // new objects get their tenant also before the first query
            _dbc.ChangeTracker.Tracked += OnTracked;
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

        public bool AcceptWarnings { get; set; }

        public void Commit()
        {
            Intercept();
            _dbc.SaveChanges();
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Intercept();
            return _dbc.SaveChangesAsync(cancellationToken);
        }

        /// <summary>Gives the registered interceptors what the commit saves; for a changed object also what changed in it.</summary>
        private void Intercept()
        {
            foreach (var interceptor in Interceptors)
                interceptor.Committing(this, Changes);
            AssignPositions();
            foreach (var interceptor in Interceptors)
                interceptor.Settled(this);
        }

        /// <summary>New <see cref="IOrdered"/> objects without a position come after the last one of their class (with its derived ones).</summary>
        // shortcut: two commits at the same time can give the same position, then the OID decides; lock if it must be unique.
        private void AssignPositions()
        {
            var ordered = _dbc.ChangeTracker.Entries<IOrdered>().ToList();
            foreach (var added in ordered.Where(e => e.State == EFState.Added && e.Entity.Position == null).GroupBy(e => Root(e.Entity.GetType())))
            {
                var last = Math.Max(((IQueryable<IOrdered>)Query(added.Key)).Max(o => o.Position) ?? 0,
                    ordered.Where(e => added.Key.IsInstanceOfType(e.Entity)).Max(e => e.Entity.Position) ?? 0);
                foreach (var entry in added)
                    entry.Entity.Position = ++last;
            }

            static Type Root(Type type) => type.BaseType!.IsAssignableTo(typeof(IOrdered)) ? Root(type.BaseType!) : type;
        }

        private List<ICommitInterceptor>? _interceptors;
        private List<ICommitInterceptor> Interceptors => _interceptors ??= [.. _scope.ServiceProvider.GetServices<ICommitInterceptor>()];

        private List<CommitChange> Changes()
        {
            _dbc.ChangeTracker.DetectChanges();
            return [.. _dbc.ChangeTracker.Entries()
                .Where(e => e.Entity is BusinessObject && e.State is EFState.Added or EFState.Modified or EFState.Deleted)
                .Select(e => new CommitChange((BusinessObject)e.Entity,
                    e.State switch { EFState.Added => EntityState.Added, EFState.Deleted => EntityState.Deleted, _ => EntityState.Modified },
                    e.State == EFState.Modified
                        ? e.Properties.Where(p => p.IsModified && !p.Metadata.IsForeignKey()).Select(p => p.Metadata.Name)
                            .Concat(e.References.Where(r => r.IsModified).Select(r => r.Metadata.Name)).ToHashSet()
                        : []))];
        }

        /// <summary>A new object came into the session: after its tenant (DatabaseContext), the interceptors' created events.</summary>
        private void OnTracked(object? sender, EntityTrackedEventArgs e)
        {
            if (!e.FromQuery && !_dbc.Restoring && e.Entry.State == EFState.Added && e.Entry.Entity is BusinessObject item)
                foreach (var interceptor in Interceptors)
                    interceptor.Created(this, item);
        }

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
