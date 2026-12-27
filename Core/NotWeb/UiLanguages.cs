using System.Globalization;
using System.Text.Json.Nodes;
using Not.Core.Localization;
using Not.Core.Model.Localization;

namespace Not.Web;

/// <summary>
/// The languages a <see cref="LocalizedString"/> is kept in: the default text (code "", the fallback of every other
/// language) and each further culture of <see cref="LocalizationConfig"/>. A form edits all of them at once when there
/// is more than one; else a localized feature is edited like any text.
/// </summary>
internal static class UiLanguages
{
    /// <summary>The default first, then the other configured cultures.</summary>
    public static IReadOnlyList<string> Codes
        => [.. LocalizationConfig.Current.SupportedCultures.Select(c => c.Code.ToLowerInvariant()).Where(c => c != "").Distinct().Prepend("")];

    public static bool Many => Codes.Count > 1;

    /// <summary>The language a single text goes in: the UI culture if it is kept, else the default.</summary>
    public static string Current
        => Codes.Contains(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant()) ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant() : "";

    /// <summary>Sets a single text, in <see cref="Current"/>: a language that is not kept would be lost on saving.</summary>
    public static void Set(LocalizedString text, string? value) => text[Current] = value ?? "";

    /// <summary>The languages as the client shows them: the default under its message, the others by their code.</summary>
    public static JsonArray Describe(UiRepository ui)
        => new([.. Codes.Select(c => (JsonNode)new JsonObject { ["code"] = c, ["title"] = c == "" ? ui.GetMessage(UiMessages.DefaultLanguage) : c.ToUpperInvariant() })]);

    /// <summary>Every kept language's text, by code.</summary>
    public static JsonObject ToJson(LocalizedString text)
        => new(Codes.Select(c => KeyValuePair.Create(c, (JsonNode?)text[c])));

    /// <summary>The title of a language in messages: as in <see cref="Describe"/>.</summary>
    public static string Title(UiRepository ui, string code) => code == "" ? ui.GetMessage(UiMessages.DefaultLanguage) : code.ToUpperInvariant();
}
