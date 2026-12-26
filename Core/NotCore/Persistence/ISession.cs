using Not.Core.Model;
using Not.Core.Service;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Not.Core.Persistence
{
    public interface ISession : IDisposable
    {
        public IEntityBroker Broker { get; }

        /// <summary>Who works with the session and what they may do; see <see cref="IAuthorization"/>.</summary>
        public IAuthorization Auth { get; }

        public object? GetService(Type type);
        public T? GetService<T>()
            where T : class
           => GetService(typeof(T)) as T;

       public IEnumerable<object> GetServices(Type type);
       public IEnumerable<T> GetServices<T>()
            where T: class, IService
            => (IEnumerable<T>)GetServices(typeof(T));

        public object GetRequiredService(Type type);
        public T GetRequiredService<T>()
            where T : class, IService
            => (T)GetRequiredService(typeof(T));

        public IQueryable Query(Type type);
        public IQueryable<BO> Query<BO>()
            where BO : BusinessObject;

        /// <summary>
        /// Queries rows into a plain class that is not part of the model (a pseudo entity), e.g. for a few columns
        /// or joins that are cheaper in SQL. Columns map to properties by name; values in <paramref name="sql"/>
        /// become parameters. The result can be composed further with LINQ.
        /// </summary>
        public IQueryable<T> SqlQuery<T>(FormattableString sql);

        /// <summary>A commit goes on despite rule warnings (the user confirmed them); errors stop it still.</summary>
        public bool AcceptWarnings { get; set; }

        /// <summary>Saves what changed; the <see cref="ICommitInterceptor"/>s run first and may stop it (<see cref="RuleException"/>).</summary>
        public void Commit();
        public Task CommitAsync(CancellationToken cancellationToken = default);

    }
}
