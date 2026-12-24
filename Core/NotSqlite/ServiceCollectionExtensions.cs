using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.EF;
using Not.Core.Persistence;

namespace Not.Sqlite;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers a SQLite-backed <typeparamref name="TContext"/> and the NotFramework session infrastructure.</summary>
    public static IServiceCollection AddNotSQLite<TContext>(
        this IServiceCollection services,
        string connectionString)
        where TContext : DatabaseContext
        => services.AddNotFramework<TContext>(options => options.UseSqlite(connectionString));
}
