using Microsoft.EntityFrameworkCore;
using Not.Core.Tests.Fixtures;
using Xunit;

namespace Not.Core.Tests;

public class ModelDefinitionTests
{
    // ── ClassInfos aggregation ────────────────────────────────────────────────

    [Fact]
    public void ClassInfos_ContainsAllRegisteredClassInfos()
    {
        using var ctx = TestModelDefinition.CreateInMemory();

        var classInfos = ctx.ClassInfos.ToList();

        Assert.Contains(classInfos, ci => ci.Type == typeof(Person));
        Assert.Contains(classInfos, ci => ci.Type == typeof(Employee));
    }

    [Fact]
    public void ClassInfos_CountMatchesRegisteredEntities()
    {
        using var ctx = TestModelDefinition.CreateInMemory();

        Assert.Equal(2, ctx.ClassInfos.Count);
    }

    // ── Model building / EF Core integration ─────────────────────────────────

    [Fact]
    public void OnModelCreating_RegistersEntitiesForQuerying()
    {
        using var ctx = TestModelDefinition.CreateInMemory();
        ctx.Database.EnsureCreated();

        // If the model was built correctly we can query without exceptions
        var people = ctx.Set<Person>().ToList();
        var employees = ctx.Set<Employee>().ToList();

        Assert.Empty(people);
        Assert.Empty(employees);
    }

    [Fact]
    public void OnModelCreating_Throws_WhenClassInfoHasUnknownMappingStrategy()
    {
        var options = new DbContextOptionsBuilder<BadStrategyModelDefinition>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        using var ctx = new BadStrategyModelDefinition(options);

        // EnsureCreated triggers OnModelCreating
        var e = Assert.Throws<InvalidOperationException>(() => ctx.Database.EnsureCreated());
        Assert.Equal("Class 'BadEntity' uses unknown mapping strategy 'UNKNOWN_STRATEGY'.", e.Message);
    }
}

// ── Additional fixtures used only within ModelDefinitionTests ────────────────

/// <summary>Model with a ClassInfo that returns an unknown mapping strategy.</summary>
public class BadStrategyModelDefinition : Not.Core.EF.Persistence.Model.ModelDefinition
{
    public BadStrategyModelDefinition(DbContextOptions options) : base(options) { }

    protected override IEnumerable<Not.Core.Model.Metadata.ClassInfo> GetClassInfos()
    {
        yield return BadEntity.ClassInfo;
    }
}

public class BadEntity : Not.Core.Model.BusinessObject
{
    public static readonly BadEntityClassInfo ClassInfo = new();
}

public class BadEntityClassInfo : Not.Core.Model.Metadata.ClassInfo<BadEntity>
{
    public override int CID => 999;
    public override string TableMappingStrategy => "UNKNOWN_STRATEGY";
}
