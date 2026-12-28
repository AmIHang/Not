using Not.Core.Model;

namespace Not.Core.Persistence
{
    /// <summary>An object a commit saves, adds or deletes; <see cref="Changed"/>: the properties and references that changed.</summary>
    public sealed record CommitChange(BusinessObject Object, EntityState State, IReadOnlySet<string> Changed);

    /// <summary>
    /// Runs before a session commits, with what it saves (e.g. events and rules, registered as services, in that order).
    /// It may change objects, which the commit then saves too, or stop the commit by throwing, e.g. a
    /// <see cref="RuleException"/>.
    /// </summary>
    public interface ICommitInterceptor
    {
        /// <summary><paramref name="changes"/> gives what the commit saves now, also after the interceptor changed objects.</summary>
        void Committing(ISession session, Func<IReadOnlyList<CommitChange>> changes);

        /// <summary>
        /// Every interceptor's <see cref="Committing"/> ran: what the commit saves is settled, e.g. to record it. Objects added
        /// here are saved too, without another <see cref="Committing"/> for them. Saving may still fail and the session commit again.
        /// </summary>
        void Settled(ISession session) { }

        /// <summary>A new object came into the session (it is not filled in yet).</summary>
        void Created(ISession session, BusinessObject item) { }
    }

    /// <summary>A rule an object breaks; <see cref="Features"/>: where a form shows it (none: for the object as a whole).</summary>
    public sealed record RuleViolation(BusinessObject Object, string Rule, string Message, IReadOnlyList<string> Features, bool IsWarning);

    /// <summary>
    /// A commit stopped by rules: errors, or only warnings while the session does not accept them
    /// (<see cref="ISession.AcceptWarnings"/>).
    /// </summary>
    public sealed class RuleException(IReadOnlyList<RuleViolation> violations)
        : Exception(string.Join(" ", violations.Select(v => v.Message)))
    {
        public IReadOnlyList<RuleViolation> Violations { get; } = violations;
        public bool OnlyWarnings => Violations.All(v => v.IsWarning);
    }
}
