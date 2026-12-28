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
    private readonly DatabaseContext _context;
    private readonly Dictionary<string, ClassInfo> _byName;
    private readonly Dictionary<Type, ClassInfo> _byType;
    private readonly IReadOnlyList<Type> _viewModels;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, IReadOnlyList<MetaProperty>> ViewModelProperties = new();

    public ISession Session => _session;

    public ModelAccess(ISession session)
    {
        _session = session;
        _context = (DatabaseContext)session.GetRequiredService(typeof(DatabaseContext));
        var definition = _context as ModelDefinition
            ?? throw new InvalidOperationException($"The registered context must be a {nameof(ModelDefinition)}.");
        var classes = definition.ClassInfos;
        _viewModels = definition.ViewModels;
        // By full name, and by plain name where only one class has it.
        _byName = classes.ToDictionary(c => c.Type.FullName!);
        foreach (var group in classes.GroupBy(c => c.ClassName).Where(g => g.Count() == 1))
            _byName.TryAdd(group.Key, group.Single());
        _byType = classes.ToDictionary(c => c.Type);
    }

    /// <summary>A class by its full name, or by its plain name while that is unique.</summary>
    public ClassInfo? FindClass(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The type of a class (see <see cref="FindClass"/>) or, by its full name, of a view model.</summary>
    public Type? TypeOf(string name) => FindClass(name)?.Type ?? _viewModels.FirstOrDefault(t => t.FullName == name);

    public ClassInfo ClassOf(BusinessObject item) => _byType[item.GetType()];

    /// <summary>The classes and view models of the model.</summary>
    public IEnumerable<Type> Types => _byType.Keys.Concat(_viewModels);

    /// <summary>The version of a saved object, as the session read or last saved it.</summary>
    public int VersionOf(BusinessObject item) => _context.VersionOf(item);

    /// <summary>
    /// Whether the object still has the version the client showed (null: the client does not say, anything goes); if so, a
    /// commit fails should someone else save it before.
    /// </summary>
    public bool Expect(BusinessObject item, int? version) => version is not { } expected || _context.ExpectVersion(item, expected);

    /// <summary>Creates an object that the next commit saves.</summary>
    public BusinessObject Create(Type type) => (BusinessObject)_session.Broker.Create(type);

    /// <summary>
    /// An object to show in an empty form: not added to the session, but with what a new object gets (its tenant, what
    /// its created events set).
    /// </summary>
    public BusinessObject New(Type type)
    {
        var item = (BusinessObject)Activator.CreateInstance(type)!;
        _session.GetService<DatabaseContext>()?.AssignTenant(item);
        foreach (var interceptor in _session.GetService<IEnumerable<ICommitInterceptor>>() ?? [])
            interceptor.Created(_session, item);
        return item;
    }

    private static readonly MethodInfo IgnoreQueryFilters = typeof(EntityFrameworkQueryableExtensions).GetMethods()
        .Single(m => m.Name == nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters) && m.GetParameters().Length == 1);

    /// <summary>The objects of <paramref name="type"/> in every tenant, e.g. for checks that must see all of them.</summary>
    public IQueryable QueryAllTenants(Type type) => (IQueryable)IgnoreQueryFilters.MakeGenericMethod(type).Invoke(null, [_session.Query(type)])!;

    /// <summary>Own and inherited properties, base class first.</summary>
    public IEnumerable<MetaProperty> PropertiesOf(Type type)
    {
        if (typeof(IViewModel).IsAssignableFrom(type))
            return ViewModelProperties.GetOrAdd(type, ClassInfo.PropertiesOf);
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
        int Take)
    {
        /// <summary>A filter expression (an Expression of Func of the type and bool), run in the database.</summary>
        public LambdaExpression? Condition { get; init; }

        /// <summary>Custom features computed in the database: shown with each object, and fields to filter and order by.</summary>
        public Computed? Computed { get; init; }
    }

    /// <summary>Values computed on <see cref="It"/> (the queried object), by name.</summary>
    public sealed record Computed(ParameterExpression It, IReadOnlyDictionary<string, Expression> Values);

    /// <summary>An object a query found, with the values of the query's computed features.</summary>
    public sealed record Found(BusinessObject Item, IReadOnlyDictionary<string, object?> Values);

    private static readonly IReadOnlyDictionary<string, object?> NoValues = new Dictionary<string, object?>();

    /// <summary>One page of matching objects (ordered, then by OID) and the number of all matching objects.</summary>
    public Task<(List<Found> Items, int Total)> QueryAsync(Type type, Query query)
        => Invoke<(List<Found>, int)>(nameof(QueryOf), type, query);

    public Task<BusinessObject?> FindAsync(Type type, int oid, IEnumerable<string> includes)
        => Invoke<BusinessObject?>(nameof(FindOf), type, includes, oid);

    /// <summary>Whether the object passes the filter (a Func of IQueryable of the type) and the condition, e.g. to check a chosen reference.</summary>
    public Task<bool> PassesAsync(Type type, int oid, Delegate? filter, LambdaExpression? condition = null)
        => Invoke<bool>(nameof(PassesOf), type, filter, condition, oid);

    private Task<T> Invoke<T>(string method, Type type, params object?[] args)
        => (Task<T>)typeof(ModelAccess).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type).Invoke(null, [_session, .. args])!;

    private static async Task<(List<Found>, int)> QueryOf<T>(ISession session, Query query) where T : BusinessObject
    {
        var x = query.Computed?.It ?? Expression.Parameter(typeof(T));
        var matching = Matching(Search(Restricted(Filtered(session.Query<T>(), query.Filter), query.Condition),
            query.SearchFields, query.SearchText, x, query.Computed), query.FieldFilters, x, query.Computed);
        var total = await matching.CountAsync();
        var page = Ordered(query.Includes.Aggregate(matching, (q, path) => q.Include(path)), query.Order, x, query.Computed)
            .Skip(query.Skip).Take(query.Take);
        if (query.Computed is not { Values.Count: > 0 } computed)
            return ([.. (await page.ToListAsync()).Select(item => new Found(item, NoValues))], total);

        // One query for the objects and their computed values: nothing is loaded per row for what the values use.
        var names = computed.Values.Keys.ToList();
        var row = Expression.NewArrayInit(typeof(object), [x, .. names.Select(n => Expression.Convert(computed.Values[n], typeof(object)))]);
        var rows = await page.Select(Expression.Lambda<Func<T, object?[]>>(row, x)).ToListAsync();
        return ([.. rows.Select(r => new Found((BusinessObject)r[0]!, names.Select((n, i) => (n, r[i + 1])).ToDictionary()))], total);
    }

    /// <summary>A field of the object for a query: the computed value of that name, else the property.</summary>
    private static Expression Member(ParameterExpression x, string field, Computed? computed)
        => computed != null && computed.Values.TryGetValue(field, out var value) ? value : Expression.Property(x, field);

    private static async Task<BusinessObject?> FindOf<T>(ISession session, IEnumerable<string> includes, int oid)
        where T : BusinessObject
        => await includes.Aggregate(session.Query<T>(), (q, path) => q.Include(path)).FirstOrDefaultAsync(x => x.OID == oid);

    private static Task<bool> PassesOf<T>(ISession session, Delegate? filter, LambdaExpression? condition, int oid) where T : BusinessObject
        => Restricted(Filtered(session.Query<T>(), filter), condition).AnyAsync(x => x.OID == oid);

    private static IQueryable<T> Restricted<T>(IQueryable<T> query, LambdaExpression? condition)
        => condition == null ? query : query.Where((Expression<Func<T, bool>>)condition);

    private static IQueryable<T> Filtered<T>(IQueryable<T> query, Delegate? filter)
        => filter == null ? query : ((Func<IQueryable<T>, IQueryable<T>>)filter)(query);

    /// <summary>Objects where any of the fields contains the text, ignoring case.</summary>
    private static IQueryable<T> Search<T>(IQueryable<T> query, IReadOnlyList<string> fields, string? text, ParameterExpression x,
        Computed? computed)
    {
        if (string.IsNullOrEmpty(text) || fields.Count == 0)
            return query;
        var any = fields.Select(f => Contains(Member(x, f, computed), text)).Aggregate(Expression.OrElse);
        return query.Where(Expression.Lambda<Func<T, bool>>(any, x));
    }

    // lower() on both sides behaves the same on every database, unlike LIKE/ILIKE.
    private static Expression Contains(Expression text, string part)
        => Expression.Call(Expression.Call(text, nameof(string.ToLower), null), nameof(string.Contains), null,
            Expression.Constant(part.ToLowerInvariant()));

    /// <summary>Objects matching every filter field: strings contain the value (ignoring case), references are the object with the OID, others are equal.</summary>
    private static IQueryable<T> Matching<T>(IQueryable<T> query, IReadOnlyList<(string Field, object Value)> filters, ParameterExpression x,
        Computed? computed)
    {
        foreach (var (field, value) in filters)
        {
            var member = Member(x, field, computed);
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
        => IsReference(p) ? (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var oid) ? oid : null)
            : FilterValue(p.PropertyType, text);

    /// <summary>A filter value of a (possibly nullable) value type or string, from its text; null if the text does not fit.</summary>
    public static object? FilterValue(Type valueType, string text)
    {
        var type = Nullable.GetUnderlyingType(valueType) ?? valueType;
        try
        {
            return type == typeof(string) ? text : TypeDescriptor.GetConverter(type).ConvertFromInvariantString(text);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static IQueryable<T> Ordered<T>(IQueryable<T> query, IReadOnlyList<(string Field, bool Descending)> order, ParameterExpression x,
        Computed? computed) where T : BusinessObject
    {
        var ordered = (IOrderedQueryable<T>?)null;
        foreach (var (field, descending) in order)
        {
            var key = Member(x, field, computed);
            var method = (ordered == null ? "OrderBy" : "ThenBy") + (descending ? "Descending" : "");
            ordered = (IOrderedQueryable<T>)typeof(Queryable).GetMethods()
                .Single(m => m.Name == method && m.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(T), key.Type)
                .Invoke(null, [ordered ?? query, Expression.Lambda(key, x)])!;
        }
        if (typeof(T).IsAssignableTo(typeof(IOrdered)))
        {
            // Those without a position last: databases differ in where they sort null.
            Expression<Func<T, int>> position = o => ((IOrdered)o).Position ?? int.MaxValue;
            ordered = ordered == null ? query.OrderBy(position) : ordered.ThenBy(position);
        }
        return ordered == null ? query.OrderBy(o => o.OID) : ordered.ThenBy(o => o.OID); // stable pages
    }

    // ── Values ────────────────────────────────────────────────────────────────

    public static object? Value(object item, MetaProperty p) => item.GetType().GetProperty(p.PropertyName)!.GetValue(item);

    public static JsonNode? ScalarToJson(object? value)
        => value is LocalizedString text ? text.Value : JsonSerializer.SerializeToNode(value);

    /// <summary>
    /// Sets a property from JSON; a reference takes the target's OID (or an object with an "oid"). Returns an error or
    /// null; <paramref name="notFound"/> is the message for a missing target ({0}: entity, {1}: OID).
    /// </summary>
    public string? SetValue(object item, MetaProperty p, JsonNode? value, string notFound = "{0} {1} does not exist.")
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
                        SetText((LocalizedString)clr.GetValue(item)!, value);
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

    /// <summary>A localized text: an object sets the languages it names (of those kept), a string the current one.</summary>
    private static void SetText(LocalizedString text, JsonNode? value)
    {
        if (value is not JsonObject translations)
        {
            UiLanguages.Set(text, value?.GetValue<string>());
            return;
        }
        var codes = UiLanguages.Codes;
        foreach (var (code, translation) in translations)
            if (codes.Contains(code.ToLowerInvariant()))
                text[code] = translation?.GetValue<string>() ?? "";
    }
}
