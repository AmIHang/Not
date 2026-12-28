using Microsoft.AspNetCore.Builder;
using Not.Core.Localization;

namespace Not.Web;

public static class NotLanguagesExtensions
{
    /// <summary>
    /// Answers each request in the language it asks for, of those of the <see cref="LocalizationConfig"/> (the project
    /// file's, which AddNotLayers sets): <c>UseRequestLocalization</c> with them, the invariant one as the default.
    /// </summary>
    public static IApplicationBuilder UseNotLanguages(this IApplicationBuilder app)
    {
        var languages = LocalizationConfig.Current;
        return app.UseRequestLocalization(o => o.AddSupportedUICultures([.. languages.Languages]).SetDefaultCulture(languages.InvariantLanguage));
    }
}
