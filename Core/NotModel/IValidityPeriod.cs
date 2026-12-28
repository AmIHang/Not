namespace Not.Core.Model
{
    /// <summary>
    /// A class whose objects are valid for a time. Model classes take it on with
    /// <c>interfaces: [Not.Core.Model.IValidityPeriod]</c> (the System layer declares it). Queries return the objects that are
    /// not valid too, unless they ask with <see cref="ValidityPeriod.ValidAt{T}"/>.
    /// </summary>
    public interface IValidityPeriod
    {
        /// <summary>The first moment it is valid; null: always was.</summary>
        DateTime? ValidFrom { get; set; }

        /// <summary>The first moment it is not valid any more, so the next period can start there; null: no end.</summary>
        DateTime? ValidTo { get; set; }
    }

    public static class ValidityPeriod
    {
        public static bool IsValidAt(this IValidityPeriod item, DateTime time)
            => (item.ValidFrom == null || item.ValidFrom <= time) && (item.ValidTo == null || item.ValidTo > time);

        /// <summary>The objects valid at <paramref name="time"/>, as <see cref="IsValidAt"/>, in the database.</summary>
        public static IQueryable<T> ValidAt<T>(this IQueryable<T> query, DateTime time) where T : class, IValidityPeriod
            => query.Where(x => (x.ValidFrom == null || x.ValidFrom <= time) && (x.ValidTo == null || x.ValidTo > time));
    }
}
