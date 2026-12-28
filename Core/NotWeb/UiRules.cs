using System.Globalization;
using System.Linq.Dynamic.Core;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Model.Metadata.Property;
using Not.Core.Persistence;
using Not.Schema;
using EntityState = Not.Core.Persistence.EntityState;
using ISession = Not.Core.Persistence.ISession;

namespace Not.Web;

/// <summary>
/// Checks the rules of the rule files when a session commits: every new, changed or deleted object against the rules
/// of its entity that are switched on. Errors stop the commit, warnings too until the session accepts them.
/// </summary>
internal sealed class UiRules(UiRepository ui) : ICommitInterceptor
{
    public void Committing(ISession session, Func<IReadOnlyList<CommitChange>> current)
    {
        var violations = new List<RuleViolation>();
        var model = new ModelAccess(session);
        var changes = current();
        foreach (var change in changes)
        {
            if (ui.FindEntity(change.Object.GetType()) is not { } view)
                continue;
            foreach (var rule in view.Rules.Where(r => r.Enabled != false && Applies(r, change.State)))
                if (UiExpressions.Holds(change.Object, rule.Filter, session, view.CustomFeatures)
                    && Check(session, model, view, rule, change.Object, changes) is { } message)
                    violations.Add(new RuleViolation(change.Object, rule.Name!, message.Text, message.Features, rule.Severity == "warning"));
        }
        if (violations.Count > 0 && !(session.AcceptWarnings && violations.All(v => v.IsWarning)))
            throw new RuleException(violations);
    }

    /// <summary>The rules a view model breaks, checked when its dialog is confirmed (nothing saves it).</summary>
    public IReadOnlyList<(string Text, IReadOnlyList<string> Features, bool IsWarning)> Broken(ISession session, IViewModel item)
    {
        var view = ui.GetEntity(item.GetType());
        var model = new ModelAccess(session);
        return [.. from rule in view.Rules
            where rule.Enabled != false && UiExpressions.Holds(item, rule.Filter, session, view.CustomFeatures)
            let broken = Check(session, model, view, rule, item, [])
            where broken != null
            select (broken.Value.Text, broken.Value.Features, rule.Severity == "warning")];
    }

    private static bool Applies(UiRule rule, EntityState state)
        => (rule.When ?? (rule.EmptyOnDelete != null ? "delete" : "save")) switch
        {
            "add" => state == EntityState.Added,
            "delete" => state == EntityState.Deleted,
            _ => state is EntityState.Added or EntityState.Modified,
        };

    /// <summary>The message of a broken rule and the features it is about, or null if the object keeps it.</summary>
    private (string Text, IReadOnlyList<string> Features)? Check(ISession session, ModelAccess model, UiEntityDefinition view, UiRule rule,
        object item, IReadOnlyList<CommitChange> changes)
    {
        object? Get(string feature) => item.GetType().GetProperty(feature)!.GetValue(item);
        (string, IReadOnlyList<string>) Broken(string feature, string message, params object?[] args)
            => (Message(session, view, rule, item, message, [.. args.Select(a => a is DateTime { TimeOfDay.Ticks: 0 } day ? day.ToString("d", CultureInfo.CurrentCulture) : a)]), [feature]);

        if (rule.Unique is { } unique)
            return IsUnique(session, model, rule, (BusinessObject)item, unique, changes) ? null : (Message(session, view, rule, item, UiMessages.NotUnique), unique);
        if (rule.Required is { } required)
            return IsEmpty(Get(required)) ? Broken(required, UiMessages.Required) : null;
        if (rule.Range is { } range)
        {
            if (Get(range.Feature) is not IComparable value)
                return null;
            var type = value.GetType();
            var min = range.Min == null ? null : (IComparable)Convert.ChangeType(range.Min, type, CultureInfo.InvariantCulture);
            var max = range.Max == null ? null : (IComparable)Convert.ChangeType(range.Max, type, CultureInfo.InvariantCulture);
            if ((min == null || value.CompareTo(min) >= 0) && (max == null || value.CompareTo(max) <= 0))
                return null;
            return min != null && max != null ? Broken(range.Feature, UiMessages.Between, min, max)
                : min != null ? Broken(range.Feature, UiMessages.AtLeast, min) : Broken(range.Feature, UiMessages.AtMost, max);
        }
        if (rule.Length is { } length)
        {
            if (Get(length.Feature) is not string text)
                return null;
            return text.Length < length.Min ? Broken(length.Feature, UiMessages.MinLength, length.Min)
                : text.Length > length.Max ? Broken(length.Feature, UiMessages.MaxLength, length.Max) : null;
        }
        if (rule.Regex is { } regex)
            return Get(regex.Feature) is string { Length: > 0 } text && !System.Text.RegularExpressions.Regex.IsMatch(text, regex.Pattern)
                ? Broken(regex.Feature, UiMessages.InvalidFormat) : null;
        if (rule.NoCycle is { } reference)
        {
            // shortcut: gives up after 10000 steps, enough for any hierarchy people edit by hand.
            var next = Get(reference);
            for (var steps = 0; next is BusinessObject at && steps < 10_000; steps++)
            {
                if (ReferenceEquals(at, item))
                    return Broken(reference, UiMessages.Cycle);
                next = at.GetType().GetProperty(reference)?.GetValue(at);
            }
            return null;
        }
        if (rule.EmptyOnDelete is { } collection)
        {
            if (model.Property(item.GetType(), collection) is not NavigationPropertyInfo { InverseNavigation: { } inverse } navigation)
                return null;
            var deleted = changes.Where(c => c.State == EntityState.Deleted && navigation.TargetType.IsInstanceOfType(c.Object)).Select(c => c.Object.OID).ToList();
            return AnyOf(model, navigation.TargetType, $"{inverse}.OID == @0 && !@1.Contains(OID)", [((BusinessObject)item).OID, deleted], null)
                ? Broken(collection, UiMessages.NotEmpty, ui.GetDisplayText(item), ui.GetFeature(navigation).Style.ContainsKey(UiStyles.Title)
                    ? ui.GetTitle(navigation) : ui.GetPlural(navigation.TargetType)) : null;
        }
        var broken = rule.Expression != null
            ? !UiExpressions.Holds(item, rule.Expression, session, view.CustomFeatures)
            : UiExpressions.Evaluate(item, rule.Fail!, typeof(bool), session, view.CustomFeatures) is true;
        return broken ? (Message(session, view, rule, item, UiMessages.RuleBroken, ui.GetDisplayText(item), rule.Name), rule.Features ?? []) : null;
    }

    /// <summary>
    /// No other object of the rule's entity, in any tenant, has the same values; nor has another object of this commit.
    /// An empty value, or a reference to a new object, is never the same.
    /// </summary>
    // shortcut: compares with the saved values, so two objects that swap their values in one commit are refused.
    private static bool IsUnique(ISession session, ModelAccess model, UiRule rule, BusinessObject item, List<string> features,
        IReadOnlyList<CommitChange> changes)
    {
        var values = features.Select(f => item.GetType().GetProperty(f)!.GetValue(item)).ToList();
        if (values.Any(v => IsEmpty(v) || v is BusinessObject { OID: <= 0 }))
            return true;
        var scope = model.FindClass(rule.Scope!)!.Type;
        bool Same(BusinessObject other) => features.Select(f => other.GetType().GetProperty(f)!.GetValue(other))
            .Zip(values, (a, b) => a is BusinessObject x && b is BusinessObject y ? x.OID == y.OID : Equals(a, b)).All(s => s);
        if (changes.Any(c => c.State != EntityState.Deleted && !ReferenceEquals(c.Object, item) && scope.IsInstanceOfType(c.Object)
                && UiExpressions.Holds(c.Object, rule.Filter, session) && Same(c.Object)))
            return false;
        var where = string.Join(" && ", features.Select((f, i) => values[i] is BusinessObject ? $"{f}.OID == @{i + 1}" : $"{f} == @{i + 1}"));
        var filter = rule.Filter == null ? null : UiExpressions.Filter(scope, rule.Filter, null, session);
        return !AnyOf(model, scope, $"OID != @0 && {where}", [item.OID, .. values.Select(v => v is BusinessObject bo ? bo.OID : v)], filter);
    }

    private static bool IsEmpty(object? value) => value is null or "" || value is LocalizedString text && text[""] == "";   // the default text: what every language falls back to

    /// <summary>Whether an object of <paramref name="type"/> in the database matches; the tenant filter does not apply.</summary>
    private static bool AnyOf(ModelAccess model, Type type, string where, object?[] values, LambdaExpression? filter)
    {
        var query = model.QueryAllTenants(type);
        if (filter != null)
            query = query.Where(filter);
        return query.Any(where, values);
    }

    /// <summary>The rule's own text with its arguments, else the message of its kind with <paramref name="args"/>.</summary>
    private string Message(ISession session, UiEntityDefinition view, UiRule rule, object item, string message, params object?[] args)
    {
        if (rule.Text == null)
            return ui.GetMessage(message, args);
        var format = UiRepository.Resolve(rule.Text, rule.Name!);
        if (rule.Args.Count == 0)
            return format;
        var values = rule.Args.Select(a => UiExpressions.Evaluate(item, a, typeof(object), session, view.CustomFeatures))
            .Select(v => v is BusinessObject bo ? ui.GetDisplayText(bo) : v);
        return string.Format(CultureInfo.CurrentCulture, format, [.. values]);
    }
}
