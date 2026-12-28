using System.Globalization;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Service;
using Not.Schema;
using MetaProperty = Not.Core.Model.Metadata.Property.PropertyInfo;

namespace Not.Web;

/// <summary>
/// The merged UI declaration for C# code: titles, descriptions, named texts, styles and display texts, resolved for
/// the current UI culture. Reads the current <see cref="UiSource"/>, so a reload shows up here as well.
/// </summary>
public sealed class UiRepository(UiSource source, LookupFilters filters, ModuleServices? services = null) : IService
{
    public UiSource Source { get; } = source;

    public LookupFilters LookupFilters { get; } = filters;

    /// <summary>The module services the layers registered (AddNotLayers), if any: workflows get them with a service step.</summary>
    public ModuleServices? ModuleServices { get; } = services;

    /// <summary>The class or interface of a module service by its full name, for a workflow's service step.</summary>
    public Type? ServiceType(string name) => ModuleServices?.FindType(name);

    /// <summary>The merged UI declaration of an entity: a model class, or any type the UI files declare (e.g. System.DateTime).</summary>
    public UiEntityDefinition GetEntity(Type type)
        => FindEntity(type) ?? throw new ArgumentException($"The UI declares no entity '{type.FullName}'.", nameof(type));

    /// <summary>The UI declaration of exactly this type, or null if there is none.</summary>
    public UiEntityDefinition? FindEntity(Type type)
        => type.FullName != null && Source.Current.ByFullName.TryGetValue(type.FullName, out var ui) ? ui : null;

    /// <summary>
    /// The style every feature of a type starts from: for a value type the style of its entity (e.g. System.DateTime)
    /// without the type's own texts, for a reference the target entity's control-source.
    /// </summary>
    public IReadOnlyDictionary<string, object?> GetTypeStyle(Type featureType)
    {
        var type = Nullable.GetUnderlyingType(featureType) ?? featureType;
        if (FindEntity(type) is not { } ui)
            return new Dictionary<string, object?>();
        return ui.Style.Where(kv => typeof(BusinessObject).IsAssignableFrom(type)
                ? kv.Key == UiStyles.ControlSource
                : !UiStyles.TextKeys.Contains(kv.Key) && kv.Key != UiStyles.Text)
            .ToDictionary();
    }

    /// <summary>The style of a feature where it is placed: its type's style, the feature's own, then the placement's; later keys win.</summary>
    public Dictionary<string, object?> GetStyle(MetaProperty property, IReadOnlyDictionary<string, object?>? placement)
    {
        var style = new Dictionary<string, object?>(GetTypeStyle(ModelAccess.ReferenceTarget(property) ?? property.PropertyType));
        foreach (var (key, value) in GetFeature(property).Style.Concat(placement ?? new Dictionary<string, object?>()))
            style[key] = value;
        return style;
    }

    public string GetTitle(Type type) => Resolve(GetEntity(type).Style.GetValueOrDefault(UiStyles.Title), type.Name);
    public string GetTitle<T>() where T : BusinessObject => GetTitle(typeof(T));

    public string GetPlural(Type type) => GetTextOrDefault(type, UiNames.Plural, null) ?? GetTitle(type);
    public string GetPlural<T>() where T : BusinessObject => GetPlural(typeof(T));

    public string GetDescription(Type type) => Resolve(GetEntity(type).Style.GetValueOrDefault(UiStyles.Description), "");
    public string GetDescription<T>() where T : BusinessObject => GetDescription(typeof(T));

    /// <summary>The feature settings of a property; empty settings if the UI declares none.</summary>
    public UiFeatureDefinition GetFeature(MetaProperty property)
        => GetEntity(property.ClassType).Features.GetValueOrDefault(property.PropertyName) ?? new UiFeatureDefinition();

    /// <summary>The title of a property, e.g. <c>GetTitle(Contact.NameInfo)</c>; the property name if it has none.</summary>
    public string GetTitle(MetaProperty property) => Resolve(GetFeature(property).Style.GetValueOrDefault(UiStyles.Title), property.PropertyName);

    public string GetDescription(MetaProperty property) => Resolve(GetFeature(property).Style.GetValueOrDefault(UiStyles.Description), "");

    /// <summary>The style of an entity: well-known keys and any others the UI file sets, e.g. for a custom control.</summary>
    public IReadOnlyDictionary<string, object?> GetStyle(Type type) => GetEntity(type).Style;

    /// <summary>The style of a property, wherever it is placed (placements may add their own on top).</summary>
    public IReadOnlyDictionary<string, object?> GetStyle(MetaProperty property) => GetFeature(property).Style;

    /// <summary>A named text of an entity (<c>texts:</c> in the UI file); throws if there is none.</summary>
    public string GetText(Type type, string name)
        => GetTextOrDefault(type, name, null) ?? throw new KeyNotFoundException($"The UI of '{type.Name}' has no text '{name}'.");

    public string GetText<T>(string name) where T : BusinessObject => GetText(typeof(T), name);

    public string? GetTextOrDefault(Type type, string name, string? defaultText)
        => GetEntity(type).Texts.TryGetValue(name, out var texts) ? Resolve(texts, defaultText ?? name) : defaultText;

    /// <summary>
    /// A message of the UI endpoints (see <see cref="UiMessages"/>) for the current UI culture: the text of System.Object
    /// with that name if the UI declares one, else the English default; filled in with <paramref name="args"/>.
    /// </summary>
    public string GetMessage(string name, params object?[] args)
    {
        var fallback = UiMessages.Defaults.GetValueOrDefault(name, name);
        var text = FindEntity(typeof(object))?.Texts.GetValueOrDefault(name) is { } texts ? Resolve(texts, fallback) : fallback;
        return args.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, args);
    }

    /// <summary>How an object shows in lists and reference fields: its text feature, or "#oid" if it has none or it is empty (a view model: its title).</summary>
    public string GetDisplayText(object item)
    {
        var textFeature = GetEntity(item.GetType()).Style.GetValueOrDefault(UiStyles.Text) as string;
        var value = textFeature == null ? null : item.GetType().GetProperty(textFeature)!.GetValue(item);
        return Format(value, null) is { Length: > 0 } text ? text : item is BusinessObject entity ? $"#{entity.OID}" : GetTitle(item.GetType());
    }

    /// <summary>
    /// A property value as text for the current culture, using the feature's format if it has one:
    /// references show their display text, null shows as "".
    /// </summary>
    public string GetDisplayText(BusinessObject item, MetaProperty property)
        => Format(item.GetType().GetProperty(property.PropertyName)!.GetValue(item), GetFeature(property).Style.GetValueOrDefault(UiStyles.Format) as string);

    private string Format(object? value, string? format) => value switch
    {
        null => "",
        BusinessObject target => GetDisplayText(target),
        LocalizedString text => text.Value,
        IFormattable formattable => formattable.ToString(format, CultureInfo.CurrentCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>
    /// A text of the UI declaration (a plain text or a map from culture to text) for the current UI culture, else
    /// its fallback text (""), else <paramref name="fallback"/>.
    /// </summary>
    public static string Resolve(object? text, string fallback) => text switch
    {
        string plain => plain,
        IReadOnlyDictionary<string, object?> texts
            => (texts.GetValueOrDefault(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) ?? texts.GetValueOrDefault(""))?.ToString() ?? fallback,
        _ => fallback,
    };
}
