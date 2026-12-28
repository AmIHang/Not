using System.Globalization;

namespace Not.Core.Localization
{
    /// <summary>
    /// Defines the languages supported by the application.
    /// LocalizedString properties on entities will have one value slot per supported culture.
    /// AddNotLayers sets LocalizationConfig.Current to the languages of the project file; without any there, set it at
    /// application startup before any entity access.
    /// </summary>
    public class LocalizationConfig
    {
        public IReadOnlyList<Culture> SupportedCultures { get; }

        /// <summary>The code of the language the invariant texts (code "") are in.</summary>
        public string InvariantLanguage { get; }

        /// <summary>The codes of all languages to choose from: the invariant one first, then the others in their order.</summary>
        public IReadOnlyList<string> Languages
            => [.. SupportedCultures.Select(c => c.Code.ToLowerInvariant()).Where(c => c != "").Prepend(InvariantLanguage).Distinct()];

        public LocalizationConfig(IEnumerable<Culture> supportedCultures, string invariantLanguage = "en")
        {
            SupportedCultures = supportedCultures.ToList().AsReadOnly();
            InvariantLanguage = invariantLanguage;
        }

        /// <summary>
        /// The configuration of these languages, by code: the texts of the first are the invariant ones, the others have
        /// texts of their own.
        /// </summary>
        public static LocalizationConfig Of(IReadOnlyList<string> languages)
            => new([CultureService.Invariant, .. languages.Skip(1).Select(c => new Culture(CultureInfo.GetCultureInfo(c).NativeName, c))], languages[0]);

        /// <summary>
        /// The active configuration. Defaults to Invariant (English) + German.
        /// Override at application startup to match your supported languages.
        /// </summary>
        public static LocalizationConfig Current { get; set; } = new LocalizationConfig(
            [CultureService.Invariant, CultureService.German]
        );
    }
}
