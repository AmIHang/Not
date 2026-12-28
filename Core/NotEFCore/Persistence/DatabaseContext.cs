using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Not.Core.EF.Persistence.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Not.Core.Persistence
{
    public class DatabaseContext : DbContext
    {
        private bool _trackerSubscribed = false;

        public DatabaseContext(DbContextOptions options)
            : base(options)
        {
            // NOTE: Do NOT access ChangeTracker here.
            // Accessing ChangeTracker → IStateManager → IModel triggers model building
            // before derived constructors have run.
        }

        // ── Lazy tracker subscription ─────────────────────────────────────────

        /// <summary>
        /// Subscribes to ChangeTracker.Tracked the first time it is safe to do so
        /// (after the model has been built and the full constructor chain completed).
        /// Called from Set&lt;T&gt;() and SaveChanges() which are always invoked post-construction.
        /// </summary>
        internal void EnsureTrackerSubscribed()
        {
            if (_trackerSubscribed) return;
            _trackerSubscribed = true;
            ChangeTracker.Tracked += OnEntityTracked;
        }

        /// <summary>
        /// After an entity is loaded from the database, copy shadow property values
        /// into the LocalizedString CLR properties.
        /// </summary>
        private void OnEntityTracked(object? sender, EntityTrackedEventArgs e)
        {
            if (e.FromQuery)
                LocalizedStringSync.SyncFromShadow(e.Entry);
            else if (e.Entry.State == Microsoft.EntityFrameworkCore.EntityState.Added && !Restoring)
                AssignTenant(e.Entry);
        }

        /// <summary>A <see cref="SuspendedSession"/> comes back: its new objects are complete, nothing is assigned to them again.</summary>
        internal bool Restoring { get; set; }

        // ── Tenants ─────────────────────────────────────────────────────────────

        internal Func<int?>? TenantSource { get; set; }

        /// <summary>
        /// The tenant whose objects (<see cref="Not.Core.Model.ITenantObject"/>) queries return and new ones get; null: all,
        /// and new ones get none. Read by the query filters at each query.
        /// </summary>
        public int? CurrentTenant => TenantSource?.Invoke();

        /// <summary>Gives a new tenant object the current tenant; also one not added (yet), e.g. shown in an empty form.</summary>
        public void AssignTenant(object entity) => AssignTenant(Entry(entity));

        private void AssignTenant(EntityEntry entry)
        {
            if (entry.Entity is not Not.Core.Model.ITenantObject || CurrentTenant is not { } tenant)
                return;
            var reference = entry.Reference(Not.Core.Model.ITenantObject.TenantReference);
            if (reference.CurrentValue == null)
                reference.CurrentValue = Find(reference.Metadata.TargetEntityType.ClrType, tenant);
        }

        // ── DbSet access ──────────────────────────────────────────────────────

        public override DbSet<TEntity> Set<TEntity>()
        {
            EnsureTrackerSubscribed();
            return base.Set<TEntity>();
        }

        public override DbSet<TEntity> Set<TEntity>(string name)
        {
            EnsureTrackerSubscribed();
            return base.Set<TEntity>(name);
        }

        // ── SaveChanges overrides ─────────────────────────────────────────────

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            EnsureTrackerSubscribed();
            SyncLocalizedStringsToShadow();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            EnsureTrackerSubscribed();
            SyncLocalizedStringsToShadow();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void SyncLocalizedStringsToShadow()
        {
            foreach (var entry in ChangeTracker.Entries()
                .Where(e => e.State is Microsoft.EntityFrameworkCore.EntityState.Added
                                    or Microsoft.EntityFrameworkCore.EntityState.Modified))
            {
                LocalizedStringSync.SyncToShadow(entry);
            }
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            // EF only logs this and leaves the navigation empty, which reads like "no data"; fail instead.
            optionsBuilder.ConfigureWarnings(w => w.Throw(CoreEventId.LazyLoadOnDisposedContextWarning));
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
        }
    }
}
