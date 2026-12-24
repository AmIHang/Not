using Microsoft.EntityFrameworkCore;
using Not.Sqlite.Persistence;
using Sample.Base;
using Sample.Product;
using Xunit;

namespace Not.Core.Tests;

/// <summary>Uses the model that NotFramework.Sample.Model generates from YAML during its build.</summary>
public class SampleModelTests
{
    [Fact]
    public void ModelGeneratedDuringBuild_IsUsableAsRegularCode()
    {
        using var db = new SqliteMemoryDatabase();
        var options = db.Configure(new DbContextOptionsBuilder()).Options;

        using (var ctx = new ProductModel(options))
        {
            ctx.Database.EnsureCreated();
            var station = new Station { Code = "S1" };
            ctx.Add(new Contact { Name = "Ada", Phone = "123", HomeStation = station });
            ctx.SaveChanges();
        }

        using (var ctx = new ProductModel(options))
        {
            var station = ctx.Set<Station>().Include(s => s.Residents).Single();
            var contact = Assert.Single(station.Residents);
            Assert.Equal(("Ada", "123"), (contact.Name, contact.Phone));
        }
    }
}
