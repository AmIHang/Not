using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Persistence;
using State = Microsoft.EntityFrameworkCore.EntityState;

namespace Not.Modules.Security;

/// <summary>
/// Records who created an <see cref="IAudit"/> object and when, and each later change of it as <see cref="AuditEntry"/>
/// objects, in the commit that saves it; not the changes of a system user (<see cref="User.IsSystem"/>). Changes past the session (SQL, cascades in the database) are not seen.
/// </summary>
internal sealed class AuditTrail : ICommitInterceptor
{
    public void Committing(ISession session, Func<IReadOnlyList<CommitChange>> changes) { }

    public void Settled(ISession session)
    {
        var context = (DatabaseContext)session.GetRequiredService(typeof(DatabaseContext));
        // Left from a commit that failed: this one records again.
        foreach (var left in context.ChangeTracker.Entries<AuditEntry>().Where(e => e.State == State.Added).ToList())
            left.State = State.Detached;
        var audited = context.ChangeTracker.Entries<IAudit>().Where(e => e.State is State.Added or State.Modified or State.Deleted).ToList();
        if (audited.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var user = session.Auth.UserOid is { } oid ? context.Find<User>(oid) : null;
        foreach (var entry in audited)
        {
            if (entry.State == State.Added)
                (entry.Entity.CreatedAt, entry.Entity.CreatedBy) = (now, user);
            else if (user?.IsSystem == true)
                continue;   // of a system user only what it creates is recorded
            else if (entry.State == State.Deleted)
                Record(null, null, null);
            else
                // A property set back to what it was still counts as modified.
                foreach (var (property, before, after) in entry.Properties
                    .Where(p => p.IsModified && !p.Metadata.GetValueComparer().Equals(p.OriginalValue, p.CurrentValue)).SelectMany(Changes).ToList())
                    Record(property, before, after);

            void Record(string? property, string? before, string? after)
            {
                var item = (BusinessObject)entry.Entity;
                var record = session.Broker.Create<AuditEntry>();
                (record.EntityName, record.ObjectOid) = (item.GetType().FullName!, item.OID);
                (record.Property, record.OldValue, record.NewValue) = (property, before, after);
                (record.CreatedAt, record.CreatedBy) = (now, user);
                // Not the current tenant, which a new object gets: who may see the object may see its history.
                record.Tenant = item is ITenantObject ? (Tenant?)item.GetType().GetProperty(ITenantObject.TenantReference)!.GetValue(item) : null;
            }
        }
    }

    private static IEnumerable<(string Property, string? Before, string? After)> Changes(PropertyEntry p)
    {
        var name = p.Metadata.Name;
        if (p.Metadata.IsForeignKey())
            // shortcut: an object added by the same commit has no OID yet, so it is only "new"; record after saving once that is needed.
            return [(p.Metadata.GetContainingForeignKeys().First().DependentToPrincipal!.Name, Text(p.OriginalValue), p.IsTemporary ? "new" : Text(p.CurrentValue))];
        if (p.Metadata.IsShadowProperty())
            return [];   // the version, and the languages of a localized text (below)
        if (p.CurrentValue is LocalizedString after)
        {
            var before = p.OriginalValue as LocalizedString ?? new LocalizedString();
            return before.Translations.Keys.Union(after.Translations.Keys, StringComparer.OrdinalIgnoreCase).Where(code => before[code] != after[code])
                .Select(code => (code == "" ? name : $"{name}:{code}", (string?)before[code], (string?)after[code]));
        }
        // That a password changed is recorded, its hash never.
        return p.EntityEntry.Entity is User && name == nameof(User.PasswordHash) ? [(name, null, null)]
            : [(name, Text(p.OriginalValue), Text(p.CurrentValue))];
    }

    private static string? Text(object? value) => value switch
    {
        null => null,
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };
}
