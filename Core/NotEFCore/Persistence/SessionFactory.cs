using Microsoft.Extensions.DependencyInjection;

namespace Not.Core.Persistence
{
    public class SessionFactory : ISessionFactory
    {
        private readonly IServiceScopeFactory _factory;
        public SessionFactory(IServiceScopeFactory factory)
        {
            _factory = factory;
        }

        public ISession Create()
            => new Session(_factory.CreateScope());

        public ISession CreateSystem()
            => new Session(_factory.CreateScope(), Authorization.System);
    }
}
