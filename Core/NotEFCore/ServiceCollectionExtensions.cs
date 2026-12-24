using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Not.Core.Persistence;

namespace Not.Core.EF;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <typeparamref name="TContext"/> with the given database provider and the session
    /// infrastructure (<see cref="ISessionFactory"/>, <see cref="DatabaseContext"/>). Database packages
    /// wrap this with their provider, e.g. AddNotSQLite or AddNotPgSql.
    /// </summary>
    public static IServiceCollection AddNotFramework<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> useProvider)
        where TContext : DatabaseContext
    {
        services.AddDbContext<TContext>(useProvider);
        services.AddScoped<DatabaseContext>(sp => sp.GetRequiredService<TContext>());
        services.AddSingleton<ISessionFactory, SessionFactory>();
        return services;
    }
}
