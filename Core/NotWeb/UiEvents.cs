using System.Linq.Dynamic.Core;
using System.Reflection;
using Not.Core.Model;
using Not.Core.Model.Metadata.Property;
using Not.Core.Persistence;
using Not.Schema;
using EntityState = Not.Core.Persistence.EntityState;
using ISession = Not.Core.Persistence.ISession;

namespace Not.Web;

/// <summary>
/// Runs the events of the event files in the session that creates, saves or deletes an object: created when it comes
/// into the session, saving and deleting when the session commits. What events change is saved by the same commit, and
/// the events of objects they add, change or delete run as well. Registered before the rules, which check the result.
/// </summary>
internal sealed class UiEvents(UiRepository ui) : ICommitInterceptor
{
    /// <summary>Rounds of events whose steps change further objects; more means events that keep changing each other.</summary>
    private const int MaxRounds = 10;

    public void Created(ISession session, BusinessObject item) => Run(session, item, "created", null);

    public void Committing(ISession session, Func<IReadOnlyList<CommitChange>> current)
    {
        var done = new HashSet<(BusinessObject, EntityState)>();
        for (var round = 0; ; round++)
        {
            var due = current().Where(c => done.Add((c.Object, c.State))).ToList();
            if (due.Count == 0)
                return;
            if (round == MaxRounds)
                throw new InvalidOperationException($"Events still change objects after {MaxRounds} rounds; do some change each other?");
            foreach (var change in due)
                Run(session, change.Object, change.State == EntityState.Deleted ? "deleting" : "saving", change);
        }
    }

    private void Run(ISession session, BusinessObject item, string on, CommitChange? change)
    {
        if (ui.FindEntity(item.GetType()) is not { } view)
            return;
        var model = new ModelAccess(session);
        foreach (var e in view.Events.Where(e => e.Enabled != false && (e.On ?? (e.CascadeDelete != null ? "deleting" : null)) == on))
        {
            if (change is { State: EntityState.Modified } && e.Properties != null && !e.Properties.Any(change.Changed.Contains))
                continue;
            try
            {
                if (e.CascadeDelete != null)
                {
                    if (UiExpressions.Holds(item, e.Condition, session, view.CustomFeatures))
                        Cascade(session, model, item, e.CascadeDelete);
                    continue;
                }
                var program = UiWorkflows.Program(ui.Source.Definition, view, e, name => model.FindClass(name)?.Type,
                    name => model.FindClass(name)?.Type, ui.WorkflowSteps);
                if (!program.IsAvailable(item, session))
                    continue;
                var run = new WorkflowRun(program, session, item);   // not disposed: the session is the caller's
                for (var position = 0; position < program.Ops.Count;)
                    position = UiWorkflows.RunAsync(run, program.Ops[position], position).GetAwaiter().GetResult();
            }
            catch (Exception x) when (x is not RuleException)
            {
                var cause = x is TargetInvocationException { InnerException: { } inner } ? inner : x;
                throw new InvalidOperationException($"Event '{e.Name}' of '{view.FullName}' failed: {cause.Message}", cause);
            }
        }
    }

    /// <summary>Deletes the objects of the collection, in every tenant; their deleting events and rules run in the next round.</summary>
    private static void Cascade(ISession session, ModelAccess model, BusinessObject item, string collection)
    {
        if (model.Property(item.GetType(), collection) is not NavigationPropertyInfo { InverseNavigation: { } inverse } navigation)
            return;
        foreach (var child in model.QueryAllTenants(navigation.TargetType).Where($"{inverse}.OID == @0", item.OID).ToDynamicList<BusinessObject>())
            session.Broker.Delete(child);
    }
}
