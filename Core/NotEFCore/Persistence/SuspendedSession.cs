using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Not.Core.Model;
using Not.Core.Model.Localization;
using EFState = Microsoft.EntityFrameworkCore.EntityState;

namespace Not.Core.Persistence
{
    /// <summary>
    /// What a session holds that is not saved yet, and values that refer to its objects, without the session: plain data
    /// that keeps no connection, no lock and no loaded objects while nobody works with it. Restored into another session it
    /// applies only what was changed to the objects as they are then, so what others saved in the meantime stays.
    /// </summary>
    public sealed class SuspendedSession
    {
        private sealed record SavedObject(Type Type, int Oid);
        private sealed record NewObject(int Index);
        private sealed record Translations(Dictionary<string, string> Texts);
        /// <summary>A view model without its entities; those are values of their own, at these places.</summary>
        private sealed record ViewModel(IViewModel Copy, List<(System.Reflection.FieldInfo Field, int Index)> References);
        private sealed record Change(Type Type, int Oid, bool Deleted, List<(string Property, object? Value)> Values);

        private readonly List<Change> _new = [];
        private readonly List<Change> _changed = [];
        private readonly object?[] _values;
        /// <summary>How many of <see cref="_values"/> were given; the others are what view models refer to.</summary>
        private readonly int _count;

        /// <summary>
        /// <paramref name="values"/>: objects of the session, view models that refer to such, and plain values; an object the
        /// session does not track stays as it is.
        /// </summary>
        public SuspendedSession(DatabaseContext context, IReadOnlyCollection<object?> values)
        {
            var entries = context.ChangeTracker.Entries()
                .Where(e => e.Entity is BusinessObject && e.State is EFState.Added or EFState.Modified or EFState.Deleted).ToList();
            var added = entries.Where(e => e.State == EFState.Added).ToList();
            // A new object has a temporary key until it is saved; others refer to it by that.
            var byKey = added.Select((e, i) => (Key: (Root(e.Metadata), Key(e).CurrentValue), Index: i)).ToDictionary(x => x.Key, x => x.Index);

            object? ValueOf(PropertyEntry p) => p switch
            {
                { IsTemporary: true } => new NewObject(byKey[(Root(p.Metadata.GetContainingForeignKeys().First().PrincipalEntityType), p.CurrentValue)]),
                { CurrentValue: LocalizedString text } => new Translations(Changed(text,
                    p.EntityEntry.State == EFState.Added ? null : p.OriginalValue as LocalizedString)),
                _ => p.CurrentValue,
            };
            foreach (var entry in entries)
            {
                var isNew = entry.State == EFState.Added;
                var properties = entry.State == EFState.Deleted ? [] : entry.Properties
                    // Other shadow properties follow from these when the session saves.
                    .Where(p => !p.Metadata.IsPrimaryKey() && (p.Metadata.IsForeignKey() || !p.Metadata.IsShadowProperty()))
                    .Where(p => isNew ? !p.Metadata.IsForeignKey() || p.CurrentValue is not (null or 0) : p.IsModified);
                (isNew ? _new : _changed).Add(new Change(entry.Entity.GetType(), Key(entry).IsTemporary ? 0 : ((BusinessObject)entry.Entity).OID,
                    entry.State == EFState.Deleted, [.. properties.Select(p => (p.Metadata.Name, ValueOf(p)))]));
            }
            var all = values.ToList();
            var viewModels = new Dictionary<object, ViewModel>(ReferenceEqualityComparer.Instance);
            for (var i = all.Count - 1; i >= 0; i--)
                if (all[i] is IViewModel item)
                    all[i] = viewModels.TryGetValue(item, out var known) ? known : viewModels[item] = Split(item, all);
            _count = values.Count;
            _values = [.. all.Select(value => value is not BusinessObject item ? value
                : context.Entry(item) is var entry && entry.State == EFState.Detached ? item
                : entry.State == EFState.Added ? new NewObject(added.FindIndex(e => ReferenceEquals(e.Entity, item)))
                : new SavedObject(item.GetType(), item.OID))];
        }

        /// <summary>
        /// Brings the changes into a session that has none and gives the values with its objects; null if one of them was
        /// deleted in the meantime. New objects run no created events again.
        /// </summary>
        public async Task<object?[]?> RestoreAsync(DatabaseContext context)
        {
            context.EnsureTrackerSubscribed();
            context.Restoring = true;
            try
            {
                var found = new Dictionary<SavedObject, BusinessObject>();
                var needed = _values.OfType<SavedObject>().ToHashSet();
                needed.UnionWith(_changed.Where(c => !c.Deleted).Select(c => new SavedObject(c.Type, c.Oid)));
                // One query per class, not one per object.
                foreach (var group in needed.Concat(_changed.Select(c => new SavedObject(c.Type, c.Oid))).Distinct().GroupBy(o => o.Type))
                    foreach (var item in await (Task<List<BusinessObject>>)Load.MakeGenericMethod(group.Key).Invoke(null, [context, group.Select(o => o.Oid).ToArray()])!)
                        found[new SavedObject(group.Key, item.OID)] = item;
                if (!needed.All(found.ContainsKey))
                    return null;

                var created = _new.Select(change =>
                {
                    var item = (BusinessObject)Activator.CreateInstance(change.Type)!;
                    item.OID = change.Oid;
                    context.Add(item);
                    return item;
                }).ToList();
                for (var i = 0; i < _new.Count; i++)
                    Apply(context, created[i], _new[i], created);
                foreach (var change in _changed.Where(c => !c.Deleted))
                    Apply(context, found[new SavedObject(change.Type, change.Oid)], change, created);
                foreach (var change in _changed.Where(c => c.Deleted))
                    if (found.TryGetValue(new SavedObject(change.Type, change.Oid), out var item))
                        context.Remove(item);
                object? Restored(object? value) => value switch
                {
                    SavedObject saved => found[saved],
                    NewObject created1 => created[created1.Index],
                    _ => value,
                };
                // A copy again: the kept one stays as it is, should the session go away without an answer.
                var viewModels = _values.OfType<ViewModel>().Distinct().ToDictionary(v => v, v =>
                {
                    var item = Copy(v.Copy);
                    foreach (var (field, index) in v.References)
                        field.SetValue(item, Restored(_values[index]));
                    return item;
                });
                return [.. _values.Take(_count).Select(value => value is ViewModel v ? viewModels[v] : Restored(value))];
            }
            finally
            {
                context.Restoring = false;
            }
        }

        /// <summary>Takes the entities out of a copy of the view model and adds them to <paramref name="values"/>.</summary>
        private static ViewModel Split(IViewModel item, List<object?> values)
        {
            var result = new ViewModel(Copy(item), []);
            foreach (var field in Fields(item.GetType()))
            {
                if (field.GetValue(item) is not BusinessObject target)
                    continue;
                result.References.Add((field, values.Count));
                values.Add(target);
                field.SetValue(result.Copy, null);
            }
            return result;
        }

        private static IViewModel Copy(IViewModel item)
        {
            var copy = (IViewModel)Clone.Invoke(item, null)!;
            foreach (var field in Fields(item.GetType()))
                if (field.GetValue(item) is LocalizedString text)
                    field.SetValue(copy, new LocalizedString(new Dictionary<string, string>(text.Translations)));
            return copy;
        }

        /// <summary>Everything an object of the type holds: also what only its own code or constructor sets, and what its base classes hold.</summary>
        public static IEnumerable<System.Reflection.FieldInfo> Fields(Type type)
        {
            for (var t = type; t != null; t = t.BaseType)
                foreach (var field in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    yield return field;
        }

        private static readonly System.Reflection.MethodInfo Clone =
            typeof(object).GetMethod(nameof(MemberwiseClone), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        private static void Apply(DatabaseContext context, BusinessObject item, Change change, List<BusinessObject> created)
        {
            var entry = context.Entry(item);
            foreach (var (name, value) in change.Values)
            {
                var property = entry.Property(name);
                switch (value)
                {
                    case NewObject reference:
                        var key = Key(context.Entry(created[reference.Index]));
                        property.CurrentValue = key.CurrentValue;
                        property.IsTemporary = key.IsTemporary;
                        break;
                    case Translations translations:
                        if (property.CurrentValue is not LocalizedString text)
                            property.CurrentValue = text = new LocalizedString();
                        foreach (var (culture, translation) in translations.Texts)
                            text[culture] = translation;
                        break;
                    default:
                        property.CurrentValue = value;
                        break;
                }
                // Another object now: read it when it is asked for, unless the session has it already.
                foreach (var reference in property.Metadata.GetContainingForeignKeys().Select(k => k.DependentToPrincipal).OfType<Microsoft.EntityFrameworkCore.Metadata.INavigation>())
                    entry.Reference(reference.Name).IsLoaded = entry.Reference(reference.Name).CurrentValue != null;
            }
        }

        private static readonly System.Reflection.MethodInfo Load =
            typeof(SuspendedSession).GetMethod(nameof(LoadOf), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        // In every tenant: the session had these objects already, whatever way it got them.
        private static async Task<List<BusinessObject>> LoadOf<T>(DatabaseContext context, int[] oids) where T : BusinessObject
            => [.. await context.Set<T>().IgnoreQueryFilters().Where(x => oids.Contains(x.OID)).ToListAsync()];

        private static Dictionary<string, string> Changed(LocalizedString now, LocalizedString? before)
            => now.Translations.Keys.Concat(before?.Translations.Keys ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(culture => before == null || now[culture] != before[culture]).ToDictionary(culture => culture, culture => now[culture]);

        private static PropertyEntry Key(EntityEntry entry) => entry.Property(nameof(BusinessObject.OID));

        private static Type Root(Microsoft.EntityFrameworkCore.Metadata.IReadOnlyEntityType type) => type.GetRootType().ClrType;
    }
}
