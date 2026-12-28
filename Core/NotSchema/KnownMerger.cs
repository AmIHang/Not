using System.Globalization;
using System.Text.RegularExpressions;

namespace Not.Schema;

/// <summary>Checks the known objects of the known object files against the model and reads their values in the types of the properties.</summary>
public static partial class KnownMerger
{
    public const string ShortName = "ShortName";
    private const string Interface = "Not.Core.Model.IKnown";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    /// <summary>Whether objects of the class can be known objects: it or a base class implements IKnown.</summary>
    public static bool CanBeKnown(string fullName, IReadOnlyDictionary<string, ModelClass> classes)
        => Chain(fullName, classes).Any(c => c.Interfaces.Contains(Interface));

    internal static IReadOnlyList<ModelKnown> Merge(UiDefinition ui, IReadOnlyDictionary<string, ModelClass> classes, IReadOnlyList<ModelAssociation> associations)
    {
        var knowns = new List<ModelKnown>();
        foreach (var entity in ui.AllEntities())
            foreach (var known in entity.Knowns)
            {
                var unnamed = known.Name == UiKnown.Unnamed;
                // Several may be "#": the message says which by its key.
                var at = $"Known object '{known.Name}'{(unnamed ? $" ({string.Join(", ", known.Key.Select(k => $"{k.Key}: {k.Value}"))})" : "")} of '{entity.FullName}'";
                Require(unnamed || Identifier().IsMatch(known.Name), $"{at}: it needs a name code can use (letters, digits and _), or \"{UiKnown.Unnamed}\" in quotes if code never asks for it.");
                Require(CanBeKnown(entity.FullName, classes), $"{at}: only model classes with the interface {Interface} have known objects.");
                Require(known.Key.Count > 0, $"{at} has no key: give it the values it is found by, e.g. key: {{ ShortName: Shop.Dispatcher }}.");
                Require(!known.Key.Keys.Any(known.Values.ContainsKey), $"{at}: a feature is in its key or in its values, not in both.");
                List<ModelKnownValue> Read(Dictionary<string, object?> values)
                    => [.. values.Select(v => ValueOf(entity.FullName, v.Key, v.Value, $"{at}, '{v.Key}'", classes, associations))];
                var key = Read(known.Key);
                Require(!key.Any(k => k.Value is ""), $"{at}: '{key.FirstOrDefault(k => k.Value is "")?.Property}' of its key has no value.");
                Require(!key.Any(k => k.Value is IReadOnlyDictionary<string, string>), $"{at}: a localized text cannot be in its key.");
                knowns.Add(new ModelKnown(known.Layer, entity.FullName, known.Name, key, Read(known.Values)));
            }
        // One of a derived class is created as such, also when a reference to the base class asks for it first.
        ModelKnownValue Exact(ModelKnownValue v) => v.Reference is not { } target ? v : v with
        {
            Reference = knowns.FirstOrDefault(k => k.ShortName == (string)v.Value && Chain(k.Class, classes).Any(c => c.FullName == target))?.Class ?? target,
        };
        return [.. knowns.Select(k => k with { Key = [.. k.Key.Select(Exact)], Values = [.. k.Values.Select(Exact)] })];
    }

    private static ModelKnownValue ValueOf(string owner, string name, object? value, string at,
        IReadOnlyDictionary<string, ModelClass> classes, IReadOnlyList<ModelAssociation> associations)
    {
        if (Property(owner, name, classes) is { } property)
            return new ModelKnownValue(name, Typed(property.Type, value)
                ?? throw new ModelDefinitionException($"{at}: '{value}' is no {property.Type}{(property.Type == PropertyType.String ? " (put it in quotes)" : "")}."));
        var chain = Chain(owner, classes).Select(c => c.FullName).ToHashSet();
        var target = associations.SelectMany(a => new[] { (Mine: a.Source, Other: a.Target), (Mine: a.Target, Other: a.Source) })
            .FirstOrDefault(e => e.Mine.Property == name && e.Mine.Multiplicity != Multiplicity.Many && chain.Contains(e.Mine.Class)).Other?.Class;
        Require(name != "" && target != null, $"{at}: the class has no such property or reference.");
        Require(CanBeKnown(target!, classes) && Property(target!, ShortName, classes)?.Type == PropertyType.String,
            $"{at}: '{target}' has no known objects with a {ShortName} to refer to.");
        return new ModelKnownValue(name, value is string { Length: > 0 } shortName ? shortName
            : throw new ModelDefinitionException($"{at}: name the known object it points to by its {ShortName}."), target);
    }

    /// <summary>The value in the property's type; null when it is none.</summary>
    private static object? Typed(PropertyType type, object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        var c = CultureInfo.InvariantCulture;
        return type switch
        {
            PropertyType.String => value as string,
            PropertyType.LocalizedString => value is string plain ? new Dictionary<string, string> { [""] = plain }
                : UiMerger.Normalize(value) is Dictionary<string, object?> { Count: > 0 } texts && texts.Values.All(t => t is string)
                    ? texts.ToDictionary(t => t.Key, t => (string)t.Value!) : null,
            PropertyType.Bool => value as bool?,
            PropertyType.Char => text.Length == 1 ? text[0] : null,
            PropertyType.Byte => byte.TryParse(text, NumberStyles.Integer, c, out var v) ? v : null,
            PropertyType.Short => short.TryParse(text, NumberStyles.Integer, c, out var v) ? v : null,
            PropertyType.Int => int.TryParse(text, NumberStyles.Integer, c, out var v) ? v : null,
            PropertyType.Long => long.TryParse(text, NumberStyles.Integer, c, out var v) ? v : null,
            PropertyType.Float => float.TryParse(text, NumberStyles.Float, c, out var v) && float.IsFinite(v) ? v : null,
            PropertyType.Double => double.TryParse(text, NumberStyles.Float, c, out var v) && double.IsFinite(v) ? v : null,
            PropertyType.Decimal => decimal.TryParse(text, NumberStyles.Float, c, out var v) ? v : null,
            PropertyType.DateTime => DateTime.TryParse(text, c, DateTimeStyles.RoundtripKind, out var v) ? v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v : null,
            PropertyType.Guid => Guid.TryParse(text, out var v) ? v : null,
            _ => null,
        };
    }

    private static PropertyDefinition? Property(string owner, string name, IReadOnlyDictionary<string, ModelClass> classes)
        => Chain(owner, classes).SelectMany(c => c.Properties).FirstOrDefault(p => p.Definition.Name == name)?.Definition;

    /// <summary>The class and its base classes; none for what is no model class.</summary>
    private static IEnumerable<ModelClass> Chain(string? fullName, IReadOnlyDictionary<string, ModelClass> classes)
    {
        for (var c = fullName == null ? null : classes.GetValueOrDefault(fullName); c != null; c = c.Base == null ? null : classes[c.Base])
            yield return c;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }
}
