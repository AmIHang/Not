using Microsoft.EntityFrameworkCore.ChangeTracking;
using Not.Core.Model.Localization;

namespace Not.Core.EF.Persistence.Model
{
    /// <summary>
    /// Lets EF Core see a change in any language of a LocalizedString: the object is changed in place, so without this
    /// EF compares it with itself and saves nothing. Two are the same when every language has the same text (a missing
    /// one counts as empty); the snapshot is a copy.
    /// </summary>
    internal sealed class LocalizedStringComparer : ValueComparer<LocalizedString>
    {
        public LocalizedStringComparer() : base(
            (a, b) => Same(a, b),
            ls => Hash(ls),
            ls => Copy(ls))
        { }

        internal static LocalizedString Copy(LocalizedString ls)
            => new(ls.Translations.ToDictionary(t => t.Key, t => t.Value));

        private static bool Same(LocalizedString? a, LocalizedString? b)
            => a is null || b is null ? a is null && b is null
                : a.Translations.Keys.Concat(b.Translations.Keys).All(code => a[code] == b[code]);

        private static int Hash(LocalizedString ls)
            => ls.Translations.Where(t => t.Value != "").Aggregate(0, (hash, t) => hash ^ HashCode.Combine(t.Key.ToLowerInvariant(), t.Value));
    }
}
