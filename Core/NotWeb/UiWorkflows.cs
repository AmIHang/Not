using System.Collections.Concurrent;
using System.Linq.Dynamic.Core.Exceptions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Schema;
using Compiled = System.Func<object?, Not.Core.Persistence.ISession?, object?[], object?>;

namespace Not.Web;

// ── Program ───────────────────────────────────────────────────────────────────

/// <summary>A workflow's steps as a flat list of operations; an "if" becomes jumps, so a run is a position in it.</summary>
internal abstract record Op;
internal sealed record ScriptOp(Compiled Run) : Op;
internal sealed record SetVariableOp(int Variable, Compiled Value) : Op;
internal sealed record SetFeatureOp(Compiled? Target, PropertyInfo Property, Compiled Value) : Op;
/// <param name="Constructor">Of a view model; null: an entity.</param>
internal sealed record CreateOp(Type Type, ConstructorInfo? Constructor, Compiled[] Arguments, int Variable) : Op;
internal sealed record SaveOp : Op;
internal sealed record DeleteOp(Compiled? Target) : Op;
internal sealed record JumpUnlessOp(Compiled Test, int Target) : Op;
internal sealed record JumpOp(int Target) : Op;
internal sealed record MessageOp(object? Text, Compiled[] Args, string Severity) : Op;
internal sealed record QuestionOp(object? Text, Compiled[] Args, int? Variable) : Op;
internal sealed record SelectOp(Type Type, string Entity, string? Lookup, string? List, object? Title, int Variable) : Op;
internal sealed record EditFormOp(Compiled? Target, string Form) : Op;
internal sealed record ShowFormOp(Compiled? Target, string? Form) : Op;
internal sealed record ServiceOp(Type Type, int Variable) : Op;

internal sealed class WorkflowProgram(string name, Type type, Compiled? condition, List<Op> ops, List<(string Name, Type Type)> variables)
{
    public string Name { get; } = name;
    /// <summary>The type of the context: the entity the workflow is declared for.</summary>
    public Type Type { get; } = type;
    public Compiled? Condition { get; } = condition;
    public List<Op> Ops { get; } = ops;
    public List<(string Name, Type Type)> Variables { get; } = variables;

    /// <summary>
    /// Whether the workflow is over once the user answered at <paramref name="position"/>: nothing to run or to open then,
    /// so nothing needs to be kept while it waits. Not after a form: its values are checked first.
    /// </summary>
    public bool EndsAfter(int position)
    {
        if (Ops[position] is EditFormOp)
            return false;
        position++;
        while (position < Ops.Count && Ops[position] is JumpOp jump)
            position = jump.Target;
        return position >= Ops.Count && !Ops.Any(op => op is ShowFormOp);
    }

    public bool IsAvailable(object? context, ISession session) => Condition == null || Condition(context, session, []) is true;

    public int Index(string variable)
    {
        var index = Variables.FindIndex(v => v.Name == variable);
        return index >= 0 ? index : throw new ArgumentException($"Workflow '{Name}' has no variable '{variable}'.", nameof(variable));
    }
}

internal static class UiWorkflows
{
    // Per loaded UI: a reload prepares anew and the old programs can go.
    private static readonly ConditionalWeakTable<UiDefinition, ConcurrentDictionary<(string Entity, string Name), WorkflowProgram>> Prepared = new();

    /// <summary>The workflow of the entity (which holds its base entities' ones), else of System.Object, with the entity it is declared for.</summary>
    public static (UiEntityDefinition Owner, UiWorkflow Workflow)? Find(UiEntityDefinition entity, UiEntityDefinition? root, string name)
    {
        foreach (var owner in new[] { entity, root }.OfType<UiEntityDefinition>())
            if (owner.Workflows.FirstOrDefault(w => w.Type == "Custom" && w.Name == name) is { } workflow)
                return (owner, workflow);
        return null;
    }

    /// <summary>
    /// Runs an operation that asks nothing and saves nothing (what workflows and events share) and gives the position to
    /// go on at.
    /// </summary>
    public static Task<int> RunAsync(WorkflowRun run, Op op, int position) => Task.FromResult(Run(run, op, position));

    private static int Run(WorkflowRun run, Op op, int position)
    {
        object? Eval(Compiled compiled) => compiled(run.Context, run.Session, run.Values);
        switch (op)
        {
            case ScriptOp script:
                Eval(script.Run);
                break;
            case SetVariableOp set:
                run.Values[set.Variable] = Eval(set.Value);
                break;
            case SetFeatureOp set:
                var target = (set.Target == null ? run.Context : Eval(set.Target))
                    ?? throw new InvalidOperationException($"there is no object to set '{set.Property.Name}' of.");
                var value = Eval(set.Value);
                if (set.Property.PropertyType == typeof(LocalizedString))
                    UiLanguages.Set((LocalizedString)set.Property.GetValue(target)!, (string?)value);
                else
                    set.Property.SetValue(target, value);
                break;
            case CreateOp create:
                run.Values[create.Variable] = create.Constructor == null ? run.Model.Create(create.Type)
                    : create.Constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, [.. create.Arguments.Select(Eval)], null);
                break;
            case DeleteOp delete:
                run.Session.Broker.Delete((delete.Target == null ? run.Context : Eval(delete.Target)) as BusinessObject
                    ?? throw new InvalidOperationException("there is no object to delete."));
                break;
            case JumpUnlessOp jump when Eval(jump.Test) is not true:
                return jump.Target;
            case JumpOp jump:
                return jump.Target;
            case ServiceOp service:
                run.Values[service.Variable] = run.Session.GetService(service.Type)
                    ?? throw new InvalidOperationException($"the module service {service.Type.FullName} is not there: register its layers with AddNotLayers.");
                break;
            case JumpUnlessOp:
                break;
            default:
                throw new InvalidOperationException($"{op.GetType().Name} cannot run here.");
        }
        return position + 1;
    }

    /// <summary>An event's steps as a program (a workflow of the entity that asks nothing); its condition is the event's.</summary>
    public static WorkflowProgram Program(UiDefinition definition, UiEntityDefinition owner, UiEvent e, Func<string, Type?> typeOf,
        Func<string, Type?> classOf, Func<string, Type?> serviceOf)
        => Program(definition, owner, new UiWorkflow { Name = $"event:{e.Name}", Condition = e.Condition, Steps = e.Steps }, typeOf, classOf, serviceOf);

    /// <summary>The prepared workflow; prepared once per loaded UI, which also checks it (see <see cref="Prepare"/>).</summary>
    public static WorkflowProgram Program(UiDefinition definition, UiEntityDefinition owner, UiWorkflow workflow, Func<string, Type?> typeOf,
        Func<string, Type?> classOf, Func<string, Type?> serviceOf)
        => Prepared.GetValue(definition, static _ => new())
            .GetOrAdd((owner.FullName, workflow.Name), _ => Prepare(definition, owner, workflow, typeOf, classOf, serviceOf));

    /// <summary>
    /// Compiles every expression of the workflow against the entity's type and the variables of the steps before it,
    /// and checks what the UI files alone cannot: features to set, entities to create, module services to get.
    /// </summary>
    private static WorkflowProgram Prepare(UiDefinition definition, UiEntityDefinition owner, UiWorkflow workflow, Func<string, Type?> typeOf, Func<string, Type?> classOf,
        Func<string, Type?> serviceOf)
    {
        var where = $"Workflow '{workflow.Name}' of '{owner.FullName}'";
        var type = typeOf(owner.FullName) ?? throw new ModelDefinitionException($"{where}: there is no type '{owner.FullName}'.");
        var variables = new List<(string Name, Type Type)>();
        var ops = new List<Op>();

        Compiled Compile(string expression, Type? result, string at, out Type valueType)
        {
            try
            {
                (var run, valueType) = UiExpressions.Compile(type, expression, result, variables, owner.CustomFeatures);
                return run;
            }
            catch (Exception e) when (e is ParseException or InvalidOperationException or ArgumentException)
            {
                throw new ModelDefinitionException($"{at}: expression '{expression}' does not work: {e.Message}");
            }
        }
        Compiled Value(string expression, Type? result, string at) => Compile(expression, result, at, out _);
        Compiled? Target(string? expression, string at, out Type targetType, bool viewModels = false)
        {
            targetType = type;
            if (expression == null)
                return null;
            var target = Compile(expression, null, at, out targetType);
            if (!typeof(BusinessObject).IsAssignableFrom(targetType) && !(viewModels && typeof(IViewModel).IsAssignableFrom(targetType)))
                throw new ModelDefinitionException($"{at}: '{expression}' is no object of the model.");
            return target;
        }
        int Declare(string name, Type variableType, string at)
        {
            if (variableType.IsValueType && Nullable.GetUnderlyingType(variableType) == null)
                variableType = typeof(Nullable<>).MakeGenericType(variableType);
            var index = variables.FindIndex(v => v.Name == name);
            if (index < 0)
            {
                variables.Add((name, variableType));
                return variables.Count - 1;
            }
            return variables[index].Type == variableType ? index
                : throw new ModelDefinitionException($"{at}: variable '{name}' holds a {variables[index].Type.Name} already, not a {variableType.Name}.");
        }
        ConstructorInfo Constructor(Type viewModel, Dictionary<string, string> arguments, string at)
            => viewModel.GetConstructors().Where(c => arguments.Keys.ToHashSet().SetEquals(c.GetParameters().Select(p => p.Name!))).ToList() is [var only] ? only
                : throw new ModelDefinitionException($"{at}: '{viewModel.Name}' needs exactly one public constructor with the parameters ({string.Join(", ", arguments.Keys)}).");
        Type Class(string entity, string at)
            => classOf(entity) ?? throw new ModelDefinitionException($"{at}: the compiled model has no class '{entity}'.");

        void Emit(List<UiWorkflowStep> list, string at)
        {
            for (var i = 0; i < list.Count; i++)
            {
                var step = list[i];
                var here = $"{at}, step {i + 1}";
                switch (step)
                {
                    case { Script: { } script }:
                        ops.Add(new ScriptOp(Value(script, null, here)));
                        break;
                    case { Set: { Feature: { } feature } set }:
                        var target = Target(set.Object, here, out var targetType, viewModels: true);
                        var property = targetType.GetProperty(feature);
                        if (property is not { CanWrite: true } && property?.PropertyType != typeof(LocalizedString))
                            throw new ModelDefinitionException($"{here}: '{targetType.Name}' has no feature '{feature}' to set.");
                        var valueType = property!.PropertyType == typeof(LocalizedString) ? typeof(string) : property.PropertyType;
                        ops.Add(new SetFeatureOp(target, property, Value(set.Value, valueType, here)));
                        break;
                    case { Set: { Variable: { } variable } set }:
                        var value = Compile(set.Value, null, here, out var type0);
                        ops.Add(new SetVariableOp(Declare(variable, type0, here), value));
                        break;
                    case { Create: { } create }:
                        var created = Class(create.Entity, here);
                        var constructor = typeof(IViewModel).IsAssignableFrom(created) ? Constructor(created, create.Arguments ?? [], here) : null;
                        var arguments = constructor?.GetParameters().Select(p => Value(create.Arguments![p.Name!], p.ParameterType, $"{here}, argument '{p.Name}'")).ToArray();
                        ops.Add(new CreateOp(created, constructor, arguments ?? [], Declare(create.Variable, created, here)));
                        break;
                    case { Save: not null }:
                        ops.Add(new SaveOp());
                        break;
                    case { Delete: { } delete }:
                        ops.Add(new DeleteOp(Target(delete.Object, here, out _)));
                        break;
                    case { If: { } branch }:
                        var test = Value(branch.Test, typeof(bool), here);
                        var jump = ops.Count;
                        ops.Add(new JumpOp(-1));
                        Emit(branch.Then, $"{here}, then");
                        if (branch.Else is { Count: > 0 } otherwise)
                        {
                            var skip = ops.Count;
                            ops.Add(new JumpOp(-1));
                            ops[jump] = new JumpUnlessOp(test, ops.Count);
                            Emit(otherwise, $"{here}, else");
                            ops[skip] = new JumpOp(ops.Count);
                        }
                        else
                            ops[jump] = new JumpUnlessOp(test, ops.Count);
                        break;
                    case { Message: { } message }:
                        ops.Add(new MessageOp(message.Text, [.. message.Args.Select(a => Value(a, null, here))], message.Severity ?? "info"));
                        break;
                    case { Question: { } question }:
                        var args = question.Args.Select(a => Value(a, null, here)).ToArray();
                        ops.Add(new QuestionOp(question.Text, args, question.Variable == null ? null : Declare(question.Variable, typeof(bool), here)));
                        break;
                    case { SelectObject: { } select }:
                        var selected = Class(select.Entity, here);
                        ops.Add(new SelectOp(selected, select.Entity, select.Lookup, select.List, select.Title, Declare(select.Variable, selected, here)));
                        break;
                    case { EditForm: { } edit }:
                        var edited = Target(edit.Object, here, out var editedType, viewModels: true);
                        var form = edit.Form ?? UiNames.DefaultForm;
                        if (definition.AllEntities().FirstOrDefault(e => e.FullName == editedType.FullName)?.Forms.ContainsKey(form) != true)
                            throw new ModelDefinitionException($"{here}: '{editedType.Name}' has no form '{form}' to edit.");
                        if (!CanKeep(editedType))
                            throw new ModelDefinitionException($"{here}: {NotKept(edit.Object ?? "context", editedType)}");
                        ops.Add(new EditFormOp(edited, form));
                        break;
                    case { ShowForm: { } show }:
                        ops.Add(new ShowFormOp(Target(show.Object, here, out _), show.Form));
                        break;
                    case { Service: { } service }:
                        var serviceType = serviceOf(service.Type) ?? throw new ModelDefinitionException($"{here}: no layer registers the module service '{service.Type}' (its full name).");
                        ops.Add(new ServiceOp(serviceType, Declare(service.Variable, serviceType, here)));
                        break;
                }
            }
        }

        var condition = workflow.Condition == null ? null : Value(workflow.Condition, typeof(bool), $"{where}, condition");
        Emit(workflow.Steps, where);
        var program = new WorkflowProgram(workflow.Name, type, condition, ops, variables);
        // Steps only go forward: what is set before the last wait that goes on may have to be kept.
        var lastWait = ops.Count - 1;
        while (lastWait >= 0 && (ops[lastWait] is not (MessageOp or QuestionOp or SelectOp or EditFormOp) || program.EndsAfter(lastWait)))
            lastWait--;
        foreach (var variable in ops.Take(Math.Max(lastWait, 0)).Select(op => op is SetVariableOp set ? set.Variable : op is CreateOp create ? create.Variable : (int?)null).OfType<int>())
            if (variables[variable] is var (name, held) && !CanKeep(held))
                throw new ModelDefinitionException($"{where}: {NotKept(name, held)}");
        return program;
    }

    public static string NotKept(string variable, Type type)
        => $"variable '{variable}' holds a {type.Name}, which cannot be kept while the workflow waits for the user (its session is closed then). Keep a single object or plain values.";

    /// <summary>
    /// Whether a variable of the type can be kept while the workflow waits: an object of the model, plain values, and a
    /// view model of both (<see cref="SuspendedSession"/> loads what it refers to again).
    /// </summary>
    public static bool CanKeep(Type type)
        => typeof(BusinessObject).IsAssignableFrom(type) || (typeof(IViewModel).IsAssignableFrom(type)
            ? SuspendedSession.Fields(type).All(f => typeof(BusinessObject).IsAssignableFrom(f.FieldType) || !NeedsSession(f.FieldType))
            : !NeedsSession(type));

    private static readonly ConcurrentDictionary<Type, bool> SessionTypes = new();

    /// <summary>Whether a value of the type works only with its open session: queries, and collections or classes with objects of the model.</summary>
    public static bool NeedsSession(Type type) => SessionTypes.GetOrAdd(type, static t => NeedsSession(t, []));

    private static bool NeedsSession(Type type, HashSet<Type> seen)
    {
        if (!seen.Add(type))
            return false;
        if (typeof(BusinessObject).IsAssignableFrom(type) || typeof(ISession).IsAssignableFrom(type)
            || typeof(IQueryable).IsAssignableFrom(type) || typeof(Microsoft.EntityFrameworkCore.DbContext).IsAssignableFrom(type))
            return true;
        IEnumerable<Type> parts = type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments();
        if (type.Namespace?.Split('.')[0] is not ("System" or "Microsoft"))
            parts = parts.Concat(type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.PropertyType));
        return parts.Any(part => NeedsSession(part, seen));
    }
}

// ── Runs ──────────────────────────────────────────────────────────────────────

/// <summary>
/// A workflow while it runs: where it is, and its session, so what it changed stays until a save step or the end. While
/// it waits for the user it has no session, only what that held (<see cref="Pause"/>), until it goes on in a new one, is
/// cancelled or times out. No step runs twice.
/// </summary>
internal sealed class WorkflowRun(WorkflowProgram program, ISession session, object? context) : IDisposable
{
    private SuspendedSession? _suspended;
    private ISession? _session = session;
    private ModelAccess? _model;
    private object?[] _values = new object?[program.Variables.Count];
    private string? _showForm;

    public Guid Id { get; } = Guid.NewGuid();
    public WorkflowProgram Program { get; } = program;
    public ISession Session => _session ?? throw new InvalidOperationException("The workflow waits for the user and has no session.");
    /// <summary>The user who started the run and their tenant; only they may go on with it, there.</summary>
    public int? User { get; } = session.Auth.UserOid;
    public int? Tenant { get; } = session.Auth.TenantOid;
    public ModelAccess Model => _model ??= new(Session);
    public object? Context { get; private set; } = context;
    public object?[] Values => _values;
    /// <summary>The operation to run next, or the one the run waits at for an answer.</summary>
    public int Position { get; set; }
    /// <summary>What it asked last, as sent to the client, and its number: an answer names that, so none counts for another question.</summary>
    public JsonObject? Asked { get; private set; }
    public int Step { get; private set; }
    public bool Saved { get; set; }
    public (BusinessObject Item, string? Form)? Show { get; set; }
    /// <summary>What the dialog the run waits at edits (an entity or view model).</summary>
    public object? Edited { get; set; }
    public DateTimeOffset Touched { get; set; }
    /// <summary>One request at a time works on a run.</summary>
    public SemaphoreSlim Lock { get; } = new(1, 1);

    /// <summary>Waits for the answer to <paramref name="ask"/>: keeps what the rest of the workflow needs and closes the session.</summary>
    public JsonObject Pause(JsonObject ask)
    {
        _suspended = null;
        if (!Program.EndsAfter(Position))
        {
            for (var i = 0; i < _values.Length; i++)
                if (_values[i] is { } value && !Program.Ops.Any(op => op is ServiceOp service && service.Variable == i)
                    && !UiWorkflows.CanKeep(value.GetType()))
                    throw new InvalidOperationException(UiWorkflows.NotKept(Program.Variables[i].Name, value.GetType()));
            _suspended = new SuspendedSession(Session.GetService<DatabaseContext>()!, [Context, Show?.Item, Edited, .. _values]);
        }
        _showForm = Show?.Form;
        Asked = new JsonObject { ["run"] = Id, ["step"] = ++Step, ["ask"] = ask };
        Dispose();
        return Asked;
    }

    /// <summary>Goes on in a new session, which the run owns then; false if an object it needs is gone.</summary>
    public async Task<bool> ResumeAsync(ISession session)
    {
        _session = session;
        if (await _suspended!.RestoreAsync(session.GetService<DatabaseContext>()!) is not [var context, var show, var edited, .. var values])
            return false;
        Context = context;
        Show = show is BusinessObject item ? (item, _showForm) : null;
        Edited = edited;
        _values = values;
        return true;
    }

    /// <summary>Closes the session and lets go of its objects; what the last <see cref="Pause"/> kept stays.</summary>
    public void Dispose()
    {
        _session?.Dispose();
        (_session, _model, Context, Show, Edited, _values) = (null, null, null, null, null, []);
    }
}

/// <summary>The runs that wait for an answer of the user; one nobody answers is forgotten after a while.</summary>
// shortcut: held in this process's memory, so a farm of servers needs requests of a run to reach the same one (sticky sessions).
internal sealed class UiWorkflowRuns : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<Guid, WorkflowRun> _runs = new();
    private readonly TimeProvider _time;
    private readonly ITimer _cleanUp;

    public UiWorkflowRuns(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _cleanUp = _time.CreateTimer(_ => RemoveExpired(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The run waits from now on.</summary>
    public void Wait(WorkflowRun run)
    {
        run.Touched = _time.GetUtcNow();
        _runs[run.Id] = run;
    }

    /// <summary>A run of <paramref name="user"/> in <paramref name="tenant"/> that has not timed out.</summary>
    public WorkflowRun? Find(Guid id, int? user, int? tenant)
        => _runs.TryGetValue(id, out var run) && run.User == user && run.Tenant == tenant && !IsExpired(run) ? run : null;

    /// <summary>Ends a run: what it did not save is gone.</summary>
    public void End(WorkflowRun run)
    {
        _runs.TryRemove(run.Id, out _);
        run.Dispose();
    }

    // One a request works on right now (its lock is taken) is not waiting, however long that takes.
    private bool IsExpired(WorkflowRun run) => _time.GetUtcNow() - run.Touched > Timeout && run.Lock.CurrentCount > 0;

    private void RemoveExpired()
    {
        foreach (var run in _runs.Values.Where(IsExpired))
            _runs.TryRemove(run.Id, out _);
    }

    public void Dispose() => _cleanUp.Dispose();
}
