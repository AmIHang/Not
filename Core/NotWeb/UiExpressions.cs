using System.Collections.Concurrent;
using System.Linq.Dynamic.Core;
using System.Linq.Dynamic.Core.CustomTypeProviders;
using System.Linq.Dynamic.Core.Exceptions;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Not.Core.Persistence;
using Not.Schema;

namespace Not.Web;

/// <summary>
/// Expressions of the UI files, in System.Linq.Dynamic.Core syntax: members of the object by name, <c>np(...)</c> for
/// null propagation, text in double quotes, lambdas such as <c>Residents.Any(r => r.Active)</c>. <c>session</c> is the
/// session of the request. Custom features of the entity can be used by name: their expression takes the place of the
/// name when compiling, so they cost nothing extra and work in the database too. Conditions and custom features are
/// evaluated on the object in memory; filter expressions become part of the database query, with <c>context</c> (the
/// object a choice is made for) as a parameter.
/// </summary>
public static class UiExpressions
{
    private static readonly ParsingConfig Config = CreateConfig();
    private static readonly ConcurrentDictionary<Type, bool> Accessible = new();
    private static readonly IReadOnlyDictionary<string, UiCustomFeature> NoCustomFeatures = new Dictionary<string, UiCustomFeature>();
    private static readonly Regex Identifier = new(@"(?<![.\w])[A-Za-z_]\w*", RegexOptions.Compiled);
    private static readonly Regex Text = new(@"""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'", RegexOptions.Compiled);

    // Per set of custom features (one per entity of a loaded UI): a reload compiles anew and the old delegates can go.
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, UiCustomFeature>,
        ConcurrentDictionary<(Type Type, string Expression, Type Result), Func<object, ISession?, object?>>> Compiled = new();

    /// <summary>The value of the expression for <paramref name="item"/>; compiled once per type, expression and custom features.</summary>
    public static object? Evaluate(object item, string expression, Type result, ISession? session = null,
        IReadOnlyDictionary<string, UiCustomFeature>? customFeatures = null)
    {
        customFeatures ??= NoCustomFeatures;
        return Compiled.GetValue(customFeatures, static _ => new())
            .GetOrAdd((item.GetType(), expression, result), static (key, custom) => Compile(key, custom), customFeatures)(item, session);
    }

    /// <summary>Whether a condition holds for <paramref name="item"/>; no condition always holds.</summary>
    public static bool Holds(object item, string? condition, ISession? session = null,
        IReadOnlyDictionary<string, UiCustomFeature>? customFeatures = null)
        => condition == null || Evaluate(item, condition, typeof(bool), session, customFeatures) is true;

    /// <summary>The expression as a filter on <paramref name="type"/> (an Expression of Func of it and bool) for a database query.</summary>
    public static LambdaExpression Filter(Type type, string expression, object? context, ISession? session = null,
        IReadOnlyDictionary<string, UiCustomFeature>? customFeatures = null)
    {
        var (it, body) = Parse(type, expression, typeof(bool), Expression.Constant(context),
            Expression.Constant(session, typeof(ISession)), customFeatures ?? NoCustomFeatures);
        return Expression.Lambda(body, it);
    }

    /// <summary>
    /// The values of custom features on one object for a database query, by name and of their data-type: shown as
    /// columns, ordered and filtered by in SQL.
    /// </summary>
    // shortcut: parsed again per request (cheap next to the query); cache per entity if lists show many custom features.
    public static (ParameterExpression It, Dictionary<string, Expression> Values) Computed(Type type, IEnumerable<string> names,
        IReadOnlyDictionary<string, UiCustomFeature> customFeatures, ISession? session = null)
    {
        var it = Expression.Parameter(type, "");
        var bound = Expression.Constant(session, typeof(ISession));
        return (it, names.Distinct().ToDictionary(name => name, name => Converted(
            Body(it, customFeatures[name].Expression, Expression.Constant(null), bound, customFeatures, []), TypeOf(customFeatures[name]))));
    }

    /// <summary>
    /// Why the expression does not parse for <paramref name="type"/> (with a <c>context</c> of <paramref name="contextType"/>),
    /// or null if it does.
    /// </summary>
    public static string? Error(Type type, string expression, Type result, Type? contextType = null,
        IReadOnlyDictionary<string, UiCustomFeature>? customFeatures = null)
    {
        try
        {
            Parse(type, expression, result, contextType == null ? Expression.Constant(null) : Expression.Parameter(contextType, "context"),
                Expression.Parameter(typeof(ISession), "session"), customFeatures ?? NoCustomFeatures);
            return null;
        }
        catch (Exception e) when (e is ParseException or InvalidOperationException or ArgumentException)
        {
            return e.Message;
        }
    }

    /// <summary>
    /// Lets expressions call public methods of these types (and of their base types), e.g. <c>context.Approve()</c>;
    /// the server allows the model classes and the session. UI and workflow files are trusted like code.
    /// </summary>
    public static void AllowMethodsOf(IEnumerable<Type> types)
    {
        foreach (var type in types)
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                Accessible.TryAdd(t, true);
    }

    /// <summary>
    /// An expression of a workflow step on <paramref name="type"/> (the context; it is also <c>context</c>), compiled
    /// with the variables of the earlier steps, read from the array the delegate gets in their order. Returns the
    /// delegate and the type of its value; <paramref name="result"/> null keeps that type.
    /// </summary>
    public static (Func<object?, ISession?, object?[], object?> Run, Type Type) Compile(Type type, string expression, Type? result,
        IReadOnlyList<(string Name, Type Type)> variables, IReadOnlyDictionary<string, UiCustomFeature>? customFeatures = null)
    {
        var item = Expression.Parameter(typeof(object), "item");
        var session = Expression.Parameter(typeof(ISession), "session");
        var values = Expression.Parameter(typeof(object?[]), "values");
        var it = Expression.Parameter(type, "");
        var named = variables.Select((v, i) => (v.Name, Value: (Expression)Expression.Convert(Expression.ArrayIndex(values, Expression.Constant(i)), v.Type)))
            .ToDictionary(v => v.Name, v => v.Value);
        var body = Body(it, expression, it, session, customFeatures ?? NoCustomFeatures, [], named);
        if (result != null)
            body = Converted(body, result);
        Expression value = body.Type == typeof(void) ? Expression.Block(body, Expression.Constant(null)) : Expression.Convert(body, typeof(object));
        var call = Expression.Invoke(Expression.Lambda(value, it), Expression.Convert(item, type));
        return (Expression.Lambda<Func<object?, ISession?, object?[], object?>>(call, item, session, values).Compile(), body.Type);
    }

    private static ParsingConfig CreateConfig()
    {
        var config = new ParsingConfig();
        config.CustomTypeProvider = new AccessibleTypes(config);
        return config;
    }

    /// <summary>The types whose methods expressions may call: the defaults of the library, and those allowed by <see cref="AllowMethodsOf"/>.</summary>
    private sealed class AccessibleTypes(ParsingConfig config) : DefaultDynamicLinqCustomTypeProvider(config)
    {
        public override HashSet<Type> GetCustomTypes() => [.. base.GetCustomTypes(), .. Accessible.Keys];
    }

    /// <summary>The CLR type of a custom feature's data-type (string by default).</summary>
    public static Type TypeOf(UiCustomFeature feature)
    {
        var type = feature.DataType == null ? PropertyType.String : Enum.Parse<PropertyType>(feature.DataType, ignoreCase: true);
        return type switch
        {
            PropertyType.Bool => typeof(bool?),
            PropertyType.Byte => typeof(byte?),
            PropertyType.Char => typeof(char?),
            PropertyType.Short => typeof(short?),
            PropertyType.Int => typeof(int?),
            PropertyType.Long => typeof(long?),
            PropertyType.Float => typeof(float?),
            PropertyType.Double => typeof(double?),
            PropertyType.Decimal => typeof(decimal?),
            PropertyType.DateTime => typeof(DateTime?),
            PropertyType.Guid => typeof(Guid?),
            _ => typeof(string),
        };
    }

    /// <summary>
    /// The expression on <paramref name="type"/> returning <paramref name="result"/>: a nullable boolean counts as true
    /// only when it is true (so <c>Active</c> works for a bool? property), other values are converted.
    /// </summary>
    private static (ParameterExpression It, Expression Body) Parse(Type type, string expression, Type result, Expression context,
        Expression session, IReadOnlyDictionary<string, UiCustomFeature> customFeatures)
    {
        var it = Expression.Parameter(type, "");
        return (it, Converted(Body(it, expression, context, session, customFeatures, []), result));
    }

    /// <summary>The parsed expression, with the custom features it names parsed on the same object and put in their place.</summary>
    private static Expression Body(ParameterExpression it, string expression, Expression context, Expression session,
        IReadOnlyDictionary<string, UiCustomFeature> customFeatures, List<string> referring, IReadOnlyDictionary<string, Expression>? variables = null)
    {
        var values = new Dictionary<string, object?> { ["context"] = context, ["session"] = session };
        foreach (var (name, variable) in variables ?? new Dictionary<string, Expression>())
            values[name] = variable;
        foreach (var name in Referenced(expression, customFeatures))
        {
            if (referring.Contains(name))
                throw new InvalidOperationException($"custom features refer to each other in a circle: {string.Join(" -> ", referring.Append(name))}.");
            referring.Add(name);
            var custom = customFeatures[name];
            values[name] = Converted(Body(it, custom.Expression, context, session, customFeatures, referring, variables), TypeOf(custom));
            referring.Remove(name);
        }
        return DynamicExpressionParser.ParseLambda(Config, [it], null, expression, values).Body;
    }

    /// <summary>The custom features the expression names: outside of text and not as a member of something else.</summary>
    private static IEnumerable<string> Referenced(string expression, IReadOnlyDictionary<string, UiCustomFeature> customFeatures)
        => customFeatures.Count == 0 ? []
            : Identifier.Matches(Text.Replace(expression, "\"\"")).Select(m => m.Value).Distinct().Where(customFeatures.ContainsKey);

    private static Expression Converted(Expression body, Type result)
        => body.Type == result ? body
            : result == typeof(bool) && body.Type == typeof(bool?) ? Expression.Equal(body, Expression.Constant(true, typeof(bool?)))
            : Expression.Convert(body, result);

    private static Func<object, ISession?, object?> Compile((Type Type, string Expression, Type Result) key,
        IReadOnlyDictionary<string, UiCustomFeature> customFeatures)
    {
        var session = Expression.Parameter(typeof(ISession), "session");
        var (it, body) = Parse(key.Type, key.Expression, key.Result, Expression.Constant(null), session, customFeatures);
        var item = Expression.Parameter(typeof(object));
        var call = Expression.Invoke(Expression.Lambda(body, it), Expression.Convert(item, key.Type));
        return Expression.Lambda<Func<object, ISession?, object?>>(Expression.Convert(call, typeof(object)), item, session).Compile();
    }
}
