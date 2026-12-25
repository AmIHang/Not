using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Not.Core.EF.Persistence.Model;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Model.Metadata;
using Not.Core.Model.Metadata.Property;
using Not.Core.Persistence;
using MetaProperty = Not.Core.Model.Metadata.Property.PropertyInfo;

namespace Not.Web;

/// <summary>Queries and changes objects of the session's model by class and property name, driven by ClassInfo/PropertyInfo.</summary>
internal sealed class ModelAccess
{
    private readonly ISession _session;
    private readonly DbContext _context;
    private readonly Dictionary<string, ClassInfo> _byName;
    private readonly Dictionary<Type, ClassInfo> _byType;

    public ModelAccess(ISession session)
    {
        _session = session;
        _context = (DbContext)session.GetRequiredService(typeof(DatabaseContext));
        var classes = (_context as ModelDefinition
                ?? throw new InvalidOperationException($"The registered context must be a {nameof(ModelDefinition)}."))
            .ClassInfos;
        // By full name, and by plain name where only one class has it.
        _byName = classes.ToDictionary(c => c.Type.FullName!);
        foreach (var group in classes.GroupBy(c => c.ClassName).Where(g => g.Count() == 1))
            _byName.TryAdd(group.Key, group.Single());
        _byType = classes.ToDictionary(c => c.Type);
    }

    /// <summary>A class by its full name, or by its plain name while that is unique.</summary>
    public ClassInfo? FindClass(string name) => _byName.GetValueOrDefault(name);

    public ClassInfo ClassOf(BusinessObject item) => _byType[item.GetType()];

    /// <summary>Creates an object that the next commit saves.</summary>
    public BusinessObject Create(Type type) => (BusinessObject)_session.Broker.Create(type);

    /// <summary>Own and inherited properties, base class first.</summary>
    public IEnumerable<MetaProperty> PropertiesOf(Type type)
    {
        var levels = new List<ClassInfo>();
        for (var t = type; t != null && _byType.TryGetValue(t, out var ci); t = t.BaseType)
            levels.Insert(0, ci);
        return levels.SelectMany(ci => ci.Properties);
    }

    public MetaProperty Property(Type type, string name) => PropertiesOf(type).Single(p => p.PropertyName == name);

    public static bool IsReference(MetaProperty p) => p is ReferencePropertyInfo or PrincipalPropertyInfo;

    public static Type? ReferenceTarget(MetaProperty p) => p switch
    {
        ReferencePropertyInfo r => r.TargetType,
        PrincipalPropertyInfo r => r.TargetType,
        _ => null,
    };

    // ── Query ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// What to query: optional restricting filter, a text over string fields, values of filter fields (a string, the
    /// OID of a reference or a value of the property type), order, page and references to load.
    /// </summary>
    public sealed record Query(
        Delegate? Filter,
        IReadOnlyList<string> SearchFields,
        string? SearchText,
        IReadOnlyList<(string Field, object Value)> FieldFilters,
        IReadOnlyList<(string Field, bool Descending)> Order,
        IEnumerable<string> Includes,
        int Skip,
        int Take);

    /// <summary>One page of matching objects (ordered, then by OID) and the number of all matching objects.</summary>
    public Task<(List<BusinessObject> Items, int Total)> QueryAsync(Type type, Query query)
        => Invoke<(List<BusinessObject>, int)>(nameof(QueryOf), type, query);

    public Task<BusinessObject?> FindAsync(Type type, int oid, IEnumerable<string> includes)
        => Invoke<BusinessObject?>(nameof(FindOf), type, includes, oid);

    /// <summary>Whether the object passes the filter (a Func of IQueryable of the type), e.g. to check a chosen reference.</summary>
    public Task<bool> PassesAsync(Type type, int oid, Delegate filter)
        => Invoke<bool>(nameof(PassesOf), type, filter, oid);

    private Task<T> Invoke<T>(string method, Type type, params object?[] args)
        => (Task<T>)typeof(ModelAccess).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type).Invoke(null, [_session, .. args])!;

    private static async Task<(List<BusinessObject>, int)> QueryOf<T>(ISession session, Query query) where T : BusinessObject
    {
        var matching = Matching(Search(Filtered(session.Query<T>(), query.Filter), query.SearchFields, query.SearchText), query.FieldFilters);
        var total = await matching.CountAsync();
        var page = Ordered(query.Includes.Aggregate(matching, (q, path) => q.Include(path)), query.Order)
            .Skip(query.Skip).Take(query.Take);
        return ([.. await page.ToListAsync()], total);
    }

    private static async Task<BusinessObject?> FindOf<T>(ISession session, IEnumerable<string> includes, int oid)
        where T : BusinessObject
        => await includes.Aggregate(session.Query<T>(), (q, path) => q.Include(path)).FirstOrDefaultAsync(x => x.OID == oid);

    private static Task<bool> PassesOf<T>(ISession session, Delegate filter, int oid) where T : BusinessObject
        => Filtered(session.Query<T>(), filter).AnyAsync(x => x.OID == oid);

    private static IQueryable<T> Filtered<T>(IQueryable<T> query, Delegate? filter)
        => filter == null ? query : ((Func<IQueryable<T>, IQueryable<T>>)filter)(query);

    /// <summary>Objects where any of the fields contains the text, ignoring case.</summary>
    private static IQueryable<T> Search<T>(IQueryable<T> query, IReadOnlyList<string> fields, string? text)
    {
        if (string.IsNullOrEmpty(text) || fields.Count == 0)
            return query;
        var x = Expression.Parameter(typeof(T));
        var any = fields.Select(f => Contains(Expression.Property(x, f), text)).Aggregate(Expression.OrElse);
        return query.Where(Expression.Lambda<Func<T, bool>>(any, x));
    }

    // lower() on both sides behaves the same on every database, unlike LIKE/ILIKE.
    private static Expression Contains(Expression text, string part)
        => Expression.Call(Expression.Call(text, nameof(string.ToLower), null), nameof(string.Contains), null,
            Expression.Constant(part.ToLowerInvariant()));

    /// <summary>Objects matching every filter field: strings contain the value (ignoring case), references are the object with the OID, others are equal.</summary>
    private static IQueryable<T> Matching<T>(IQueryable<T> query, IReadOnlyList<(string Field, object Value)> filters)
    {
        foreach (var (field, value) in filters)
        {
            var x = Expression.Parameter(typeof(T));
            var member = Expression.Property(x, field);
            var test = value is string text && member.Type == typeof(string) ? Contains(member, text)
                : typeof(BusinessObject).IsAssignableFrom(member.Type)
                    ? Expression.Equal(Expression.Property(member, nameof(BusinessObject.OID)), Expression.Constant(value))
                : Expression.Equal(member, Expression.Constant(value, member.Type));
            query = query.Where(Expression.Lambda<Func<T, bool>>(test, x));
        }
        return query;
    }

    /// <summary>The value a filter field is compared with, from its text in a request; null if the text does not fit.</summary>
    public static object? FilterValue(MetaProperty p, string text)
    {
        if (IsReference(p))
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var oid) ? oid : null;
        var type = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        try
        {
            return type == typeof(string) ? text : TypeDescriptor.GetConverter(type).ConvertFromInvariantString(text);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static IQueryable<T> Ordered<T>(IQueryable<T> query, IReadOnlyList<(string Field, bool Descending)> order)
        where T : BusinessObject
    {
        var ordered = (IOrderedQueryable<T>?)null;
        foreach (var (field, descending) in order)
        {
            var x = Expression.Parameter(typeof(T));
            var key = Expression.Property(x, field);
            var method = (ordered == null ? "OrderBy" : "ThenBy") + (descending ? "Descending" : "");
            ordered = (IOrderedQueryable<T>)typeof(Queryable).GetMethods()
                .Single(m => m.Name == method && m.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(T), key.Type)
                .Invoke(null, [ordered ?? query, Expression.Lambda(key, x)])!;
        }
        return ordered == null ? query.OrderBy(o => o.OID) : ordered.ThenBy(o => o.OID); // stable pages
    }

    // ── Values ────────────────────────────────────────────────────────────────

    public static object? Value(BusinessObject item, MetaProperty p) => item.GetType().GetProperty(p.PropertyName)!.GetValue(item);

    public static JsonNode? ScalarToJson(object? value)
        => value is LocalizedString text ? text.Value : JsonSerializer.SerializeToNode(value);

    /// <summary>
    /// Sets a property from JSON; a reference takes the target's OID (or an object with an "oid"). Returns an error or
    /// null; <paramref name="notFound"/> is the message for a missing target ({0}: entity, {1}: OID).
    /// </summary>
    public string? SetValue(BusinessObject item, MetaProperty p, JsonNode? value, string notFound = "{0} {1} does not exist.")
    {
        var clr = item.GetType().GetProperty(p.PropertyName)!;
        try
        {
            switch (p)
            {
                case ReferencePropertyInfo reference:
                    BusinessObject? target = null;
                    var oid = value is JsonObject o ? o["oid"]?.GetValue<int>() : value?.GetValue<int>();
                    if (oid != null)
                    {
                        target = _context.Find(reference.TargetType, oid.Value) as BusinessObject;
                        if (target == null)
                            return string.Format(CultureInfo.CurrentCulture, notFound, reference.TargetType.Name, oid);
                    }
                    clr.SetValue(item, target);
                    return null;
                case PrincipalPropertyInfo or NavigationPropertyInfo:
                    return "Cannot be set here; set the reference on the other side instead.";
                default:
                    if (clr.PropertyType == typeof(LocalizedString))
                        ((LocalizedString)clr.GetValue(item)!).Value = value?.GetValue<string>() ?? "";
                    else
                        clr.SetValue(item, value?.Deserialize(clr.PropertyType));
                    return null;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return e.Message;
        }
    }
}
