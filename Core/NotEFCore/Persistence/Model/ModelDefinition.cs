using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Not.Core.Model;
using Not.Core.Model.Metadata;
using Not.Core.Persistence;

namespace Not.Core.EF.Persistence.Model
{
    /// <summary>
    /// The database model of an application: all classes of its top layer and every layer below.
    /// The class set is fixed per type, which matches how EF Core caches the built model.
    /// </summary>
    public abstract class ModelDefinition : DatabaseContext
    {
        protected ModelDefinition(DbContextOptions options)
            : base(options)
        {
        }

        public IReadOnlyList<ClassInfo> ClassInfos => [.. GetClassInfos()];

        protected abstract IEnumerable<ClassInfo> GetClassInfos();

        /// <summary>The view models (<see cref="IViewModel"/>) of the layers; they are no part of the database.</summary>
        public IReadOnlyList<Type> ViewModels => [.. GetViewModels()];

        protected virtual IEnumerable<Type> GetViewModels() => [];

        protected virtual Dictionary<string, IEntityTableMappingStrategy> GetEntityMappingStrategies()
        {
            var tph = new TphEntityTableMappingStrategy();
            var tpt = new TptEntityTablingMappingStrategy();
            return new Dictionary<string, IEntityTableMappingStrategy>()
            {
                { tph.ShortName, tph },
                { tpt.ShortName, tpt },
            };
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            var mappingStrategies = GetEntityMappingStrategies();

            foreach (var ci in ClassInfos)
            {
                if (!mappingStrategies.TryGetValue(ci.TableMappingStrategy, out var strat))
                    throw new InvalidOperationException(
                        $"Class '{ci.ClassName}' uses unknown mapping strategy '{ci.TableMappingStrategy}'.");
                strat.Register(modelBuilder, ci);
            }

            foreach (var ci in ClassInfos.Where(ci => ci.Type.IsAssignableTo(typeof(ITenantObject)) && !ci.Type.BaseType!.IsAssignableTo(typeof(ITenantObject))))
                FilterByTenant(modelBuilder, ci.Type);
        }

        /// <summary>
        /// it => CurrentTenant == null || it.TenantOID == null || it.TenantOID == CurrentTenant: an object without a tenant
        /// belongs to every tenant. EF reads CurrentTenant of the context at each query.
        /// </summary>
        private void FilterByTenant(ModelBuilder modelBuilder, Type type)
        {
            if (type.BaseType != typeof(BusinessObject))
                throw new InvalidOperationException($"Class '{type.FullName}' is a tenant object, but only root classes may be (its base class is not).");
            var entity = modelBuilder.Entity(type).Metadata;
            var key = (entity.FindNavigation(ITenantObject.TenantReference)
                ?? throw new InvalidOperationException($"Tenant object '{type.FullName}' has no reference '{ITenantObject.TenantReference}'; it needs the Security layer."))
                .ForeignKey.Properties.Single();

            var it = Expression.Parameter(type, "it");
            var current = Expression.Property(Expression.Constant(this), nameof(CurrentTenant));
            var column = Expression.Convert(
                Expression.Call(typeof(Microsoft.EntityFrameworkCore.EF), nameof(Microsoft.EntityFrameworkCore.EF.Property), [key.ClrType], it, Expression.Constant(key.Name)), typeof(int?));
            var none = Expression.Constant(null, typeof(int?));
            modelBuilder.Entity(type).HasQueryFilter(Expression.Lambda(Expression.OrElse(Expression.OrElse(
                Expression.Equal(current, none), Expression.Equal(column, none)), Expression.Equal(column, current)), it));
        }
    }
}
