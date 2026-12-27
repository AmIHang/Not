namespace Not.Core.Persistence
{
    public interface ISessionFactory
    {
        /// <summary>A session for whoever works now: the signed-in user of the request, outside a request the system.</summary>
        ISession Create();

        /// <summary>
        /// A session of the system, which may do everything, also within a request: for work a service does on its
        /// own behalf (e.g. at startup, a timer, an import), not for what a user asked for.
        /// </summary>
        ISession CreateSystem();
    }
}
