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
    /// <summary>A workflow cannot go on: an object it works with was deleted while it waited for an answer.</summary>
    public const string WorkflowObjectDeleted = "WorkflowObjectDeleted";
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
    /// <summary>Changing the signed-in user's password; {0} of PasswordTooShort: the fewest characters.</summary>
    public const string ChangePassword = "ChangePassword";
    public const string CurrentPassword = "CurrentPassword";
    public const string NewPassword = "NewPassword";
    public const string WrongPassword = "WrongPassword";
    public const string PasswordTooShort = "PasswordTooShort";
    public const string PasswordChanged = "PasswordChanged";
    public const string Save = "Save";
    /// <summary>Messages of broken rules (rule files); {0}, {1}: the bounds, the object and its collection, the object and the rule.</summary>
    public const string NotUnique = "NotUnique";
    public const string Between = "Between";
    public const string AtLeast = "AtLeast";
    public const string AtMost = "AtMost";
    public const string MinLength = "MinLength";
    public const string InvalidFormat = "InvalidFormat";
    public const string Cycle = "Cycle";
    public const string NotEmpty = "NotEmpty";
    public const string RuleBroken = "RuleBroken";
    /// <summary>Asked when only warnings of rules stop saving or deleting.</summary>
    public const string GoOnAnyway = "GoOnAnyway";
    /// <summary>
    /// Someone else saved the object since it was loaded; {0} is its display text. Shown with the buttons Reload and
    /// Overwrite (saving) or DeleteAnyway (deleting).
    /// </summary>
    public const string ChangedMeanwhile = "ChangedMeanwhile";
    public const string ChangedBeforeDelete = "ChangedBeforeDelete";
    public const string DeletedMeanwhile = "DeletedMeanwhile";
    public const string Reload = "Reload";
    public const string Overwrite = "Overwrite";
    public const string DeleteAnyway = "DeleteAnyway";
    /// <summary>A localized feature: the tab of its default text, which every other language falls back to.</summary>
    public const string DefaultLanguage = "DefaultLanguage";
    /// <summary>A list's search bar: the quick search, the button that shows the filters, {0} of RemoveFilter: the filter's title.</summary>
    public const string Search = "Search";
    public const string Filter = "Filter";
    public const string RemoveFilter = "RemoveFilter";
    public const string ClearSearch = "ClearSearch";

    public static IReadOnlyDictionary<string, string> Defaults { get; } = new Dictionary<string, string>
    {
        [Required] = "Required.",
        [MaxLength] = "At most {0} characters.",
        [NotAFeature] = "Not a feature of this form.",
        [ReadOnly] = "This feature is read-only.",
        [NotAChoice] = "{0} is not one of the choices.",
        [NotFound] = "{0} {1} does not exist.",
        [NotAvailable] = "This is not available now.",
        [WorkflowObjectDeleted] = "An object this works with was deleted in the meantime. What was not saved yet is lost.",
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
        [ChangePassword] = "Change password",
        [CurrentPassword] = "Current password",
        [NewPassword] = "New password",
        [WrongPassword] = "The current password is wrong.",
        [PasswordTooShort] = "At least {0} characters.",
        [PasswordChanged] = "The password is changed.",
        [Save] = "Save",
        [NotUnique] = "This is already used.",
        [Between] = "Between {0} and {1}.",
        [AtLeast] = "At least {0}.",
        [AtMost] = "At most {0}.",
        [MinLength] = "At least {0} characters.",
        [InvalidFormat] = "This is not in the expected format.",
        [Cycle] = "This would make a cycle.",
        [NotEmpty] = "{0} still has {1}.",
        [RuleBroken] = "{0} breaks the rule {1}.",
        [GoOnAnyway] = "Go on anyway?",
        [ChangedMeanwhile] = "{0} was changed in the meantime. Reload shows the current state and discards your input; overwrite saves your changes nevertheless.",
        [ChangedBeforeDelete] = "{0} was changed in the meantime. Delete it anyway?",
        [DeletedMeanwhile] = "This does not exist any more: it was deleted in the meantime.",
        [Reload] = "Reload",
        [Overwrite] = "Overwrite",
        [DeleteAnyway] = "Delete anyway",
        [DefaultLanguage] = "Default",
        [Search] = "Search",
        [Filter] = "Filter",
        [RemoveFilter] = "Remove filter {0}",
        [ClearSearch] = "Clear search and filters",
    };
}
