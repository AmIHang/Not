namespace Not.Web;

/// <summary>
/// Messages the UI endpoints show, by name, with their English default. A UI file changes or translates them as
/// texts of System.Object, e.g. <c>texts: { Required: { de: Pflichtfeld. } }</c>; placeholders as in string.Format.
/// </summary>
public static class UiMessages
{
    /// <summary>A required feature is empty.</summary>
    public const string Required = "Required";
    /// <summary>{0}: the most characters allowed.</summary>
    public const string MaxLength = "MaxLength";
    /// <summary>A saved value names a feature the form does not show.</summary>
    public const string NotAFeature = "NotAFeature";
    public const string ReadOnly = "ReadOnly";
    /// <summary>{0}: the value, or the chosen object, that the feature's lookup does not offer.</summary>
    public const string NotAChoice = "NotAChoice";
    /// <summary>{0}: the entity, {1}: the OID of an object that does not exist.</summary>
    public const string NotFound = "NotFound";
    /// <summary>A workflow's condition does not hold for the object, so its command cannot run now.</summary>
    public const string NotAvailable = "NotAvailable";
    /// <summary>Buttons of what a workflow asks.</summary>
    public const string Ok = "Ok";
    public const string Yes = "Yes";
    public const string No = "No";
    public const string Cancel = "Cancel";
    /// <summary>A collection in a form: the button that adds an object, and {0}: the object a delete asks about.</summary>
    public const string New = "New";
    public const string DeleteQuestion = "DeleteQuestion";
    /// <summary>Signing in with a password failed.</summary>
    public const string LoginFailed = "LoginFailed";
    /// <summary>The user's roles do not permit this.</summary>
    public const string NotPermitted = "NotPermitted";
    /// <summary>The sign-in page and the signed-in user's menu.</summary>
    public const string Username = "Username";
    public const string Password = "Password";
    public const string SignIn = "SignIn";
    public const string SignOut = "SignOut";
    /// <summary>The button of a sign-in provider; {0} is its title.</summary>
    public const string SignInWith = "SignInWith";
    /// <summary>A sign-in with a provider gave no active user.</summary>
    public const string ExternalLoginFailed = "ExternalLoginFailed";

    public static IReadOnlyDictionary<string, string> Defaults { get; } = new Dictionary<string, string>
    {
        [Required] = "Required.",
        [MaxLength] = "At most {0} characters.",
        [NotAFeature] = "Not a feature of this form.",
        [ReadOnly] = "This feature is read-only.",
        [NotAChoice] = "{0} is not one of the choices.",
        [NotFound] = "{0} {1} does not exist.",
        [NotAvailable] = "This is not available now.",
        [Ok] = "OK",
        [Yes] = "Yes",
        [No] = "No",
        [Cancel] = "Cancel",
        [New] = "New",
        [DeleteQuestion] = "Delete {0}?",
        [LoginFailed] = "Wrong username or password.",
        [NotPermitted] = "You may not do this.",
        [Username] = "Username",
        [Password] = "Password",
        [SignIn] = "Sign in",
        [SignOut] = "Sign out",
        [SignInWith] = "Sign in with {0}",
        [ExternalLoginFailed] = "Signing in did not work: there is no active user for this sign-in.",
    };
}
