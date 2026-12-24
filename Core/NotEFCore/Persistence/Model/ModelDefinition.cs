using Microsoft.EntityFrameworkCore;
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
        }
    }
}
