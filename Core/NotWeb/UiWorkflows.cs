using System.Collections.Concurrent;
using System.Linq.Dynamic.Core.Exceptions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Persistence;
using Not.Schema;
using Compiled = System.Func<object?, Not.Core.Persistence.ISession?, object?[], object?>;

namespace Not.Web;

/// <summary>Steps of workflows written in code, run by name (<c>run: { name: ... }</c> in a workflow file).</summary>
public sealed class UiWorkflowSteps
{
    private readonly Dictionary<string, Func<UiWorkflowContext, Task<object?>>> _steps = [];

    public void Add(string name, Func<UiWorkflowContext, Task<object?>> step) => _steps[name] = step;

    public Func<UiWorkflowContext, Task<object?>>? Find(string name) => _steps.GetValueOrDefault(name);
}

/// <summary>What a step written in code gets of the running workflow: its context object, its session and its variables.</summary>
public sealed class UiWorkflowContext
{
    private readonly WorkflowRun _run;

    internal UiWorkflowContext(WorkflowRun run) => _run = run;

    public object? Context => _run.Context;
    public ISession Session => _run.Session;

    public object? Get(string variable) => _run.Values[_run.Program.Index(variable)];

    public void Set(string variable, object? value)
    {
        var index = _run.Program.Index(variable);
        var type = _run.Program.Variables[index].Type;
        if (value != null && !type.IsInstanceOfType(value))
            throw new ArgumentException($"Variable '{variable}' holds a {type.Name}, not a {value.GetType().Name}.", nameof(value));
        _run.Values[index] = value;
    }
}

// ── Program ───────────────────────────────────────────────────────────────────

/// <summary>A workflow's steps as a flat list of operations; an "if" becomes jumps, so a run is a position in it.</summary>
internal abstract record Op;
internal sealed record ScriptOp(Compiled Run) : Op;
internal sealed record SetVariableOp(int Variable, Compiled Value) : Op;
internal sealed record SetFeatureOp(Compiled? Target, PropertyInfo Property, Compiled Value) : Op;
internal sealed record CreateOp(Type Type, int Variable) : Op;
internal sealed record SaveOp : Op;
internal sealed record DeleteOp(Compiled? Target) : Op;
internal sealed record JumpUnlessOp(Compiled Test, int Target) : Op;
internal sealed record JumpOp(int Target) : Op;
internal sealed record MessageOp(object? Text, Compiled[] Args, string Severity) : Op;
internal sealed record QuestionOp(object? Text, Compiled[] Args, int? Variable) : Op;
internal sealed record SelectOp(Type Type, string Entity, string? Lookup, string? List, object? Title, int Variable) : Op;
internal sealed record ShowFormOp(Compiled? Target, string? Form) : Op;
internal sealed record RunOp(string Name, Func<UiWorkflowContext, Task<object?>> Step, int? Variable) : Op;

internal sealed class WorkflowProgram(string name, Type type, Compiled? condition, List<Op> ops, List<(string Name, Type Type)> variables)
{
    public string Name { get; } = name;
    /// <summary>The type of the context: the entity the workflow is declared for.</summary>
    public Type Type { get; } = type;
    public Compiled? Condition { get; } = condition;
    public List<Op> Ops { get; } = ops;
    public List<(string Name, Type Type)> Variables { get; } = variables;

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
    public static async Task<int> RunAsync(WorkflowRun run, Op op, int position)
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
                run.Values[create.Variable] = run.Model.Create(create.Type);
                break;
            case DeleteOp delete:
                run.Session.Broker.Delete((delete.Target == null ? run.Context : Eval(delete.Target)) as BusinessObject
                    ?? throw new InvalidOperationException("there is no object to delete."));
                break;
            case JumpUnlessOp jump when Eval(jump.Test) is not true:
                return jump.Target;
            case JumpOp jump:
                return jump.Target;
            case RunOp step:
                var result = await step.Step(new UiWorkflowContext(run));
                if (step.Variable is { } variable)
                    run.Values[variable] = result;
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
        Func<string, Type?> classOf, UiWorkflowSteps steps)
        => Program(definition, owner, new UiWorkflow { Name = $"event:{e.Name}", Condition = e.Condition, Steps = e.Steps }, typeOf, classOf, steps);

    /// <summary>The prepared workflow; prepared once per loaded UI, which also checks it (see <see cref="Prepare"/>).</summary>
    public static WorkflowProgram Program(UiDefinition definition, UiEntityDefinition owner, UiWorkflow workflow, Func<string, Type?> typeOf,
        Func<string, Type?> classOf, UiWorkflowSteps steps)
        => Prepared.GetValue(definition, static _ => new())
            .GetOrAdd((owner.FullName, workflow.Name), _ => Prepare(owner, workflow, typeOf, classOf, steps));

    /// <summary>
    /// Compiles every expression of the workflow against the entity's type and the variables of the steps before it,
    /// and checks what the UI files alone cannot: features to set, entities to create, steps registered in code.
    /// </summary>
    private static WorkflowProgram Prepare(UiEntityDefinition owner, UiWorkflow workflow, Func<string, Type?> typeOf, Func<string, Type?> classOf,
        UiWorkflowSteps steps)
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
        Compiled? Target(string? expression, string at, out Type targetType)
        {
            targetType = type;
            if (expression == null)
                return null;
            var target = Compile(expression, null, at, out targetType);
            if (!typeof(BusinessObject).IsAssignableFrom(targetType))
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
                        var target = Target(set.Object, here, out var targetType);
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
                        ops.Add(new CreateOp(created, Declare(create.Variable, created, here)));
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
                    case { ShowForm: { } show }:
                        ops.Add(new ShowFormOp(Target(show.Object, here, out _), show.Form));
                        break;
                    case { Run: { } run }:
                        var code = steps.Find(run.Name) ?? throw new ModelDefinitionException($"{here}: no step '{run.Name}' is registered (AddWorkflowStep).");
                        ops.Add(new RunOp(run.Name, code, run.Variable == null ? null : Declare(run.Variable, typeof(object), here)));
                        break;
                }
            }
        }

        var condition = workflow.Condition == null ? null : Value(workflow.Condition, typeof(bool), $"{where}, condition");
        Emit(workflow.Steps, where);
        return new WorkflowProgram(workflow.Name, type, condition, ops, variables);
    }
}

// ── Runs ──────────────────────────────────────────────────────────────────────

/// <summary>
/// A workflow while it runs: its own session (kept until it ends, so what it changed stays until a save step or the
/// end) and where it is. A run that waits for the user lives on the server until it goes on, is cancelled or times out.
/// </summary>
internal sealed class WorkflowRun(WorkflowProgram program, ISession session, object? context) : IDisposable
{
    public Guid Id { get; } = Guid.NewGuid();
    public WorkflowProgram Program { get; } = program;
    public ISession Session { get; } = session;
    /// <summary>The user who started the run; only they may go on with it.</summary>
    public int? User { get; } = session.Auth.UserOid;
    public ModelAccess Model { get; } = new(session);
    public object? Context { get; } = context;
    public object?[] Values { get; } = new object?[program.Variables.Count];
    /// <summary>The operation to run next, or the one the run waits at for an answer.</summary>
    public int Position { get; set; }
    public bool Waiting { get; set; }
    public bool Saved { get; set; }
    public (BusinessObject Item, string? Form)? Show { get; set; }
    public DateTime Touched { get; set; } = DateTime.UtcNow;
    /// <summary>One request at a time works on a run; its session is not for several at once.</summary>
    public SemaphoreSlim Lock { get; } = new(1, 1);

    public void Dispose() => Session.Dispose();
}

/// <summary>The runs that wait for an answer of the user.</summary>
// shortcut: held in this process's memory, so a farm of servers needs requests of a run to reach the same one (sticky sessions).
internal sealed class UiWorkflowRuns
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<Guid, WorkflowRun> _runs = new();

    public void Add(WorkflowRun run)
    {
        foreach (var expired in _runs.Values.Where(r => DateTime.UtcNow - r.Touched > Timeout))
            End(expired);
        _runs[run.Id] = run;
    }

    /// <summary>A run of <paramref name="user"/> that has not timed out.</summary>
    public WorkflowRun? Find(Guid id, int? user)
        => _runs.TryGetValue(id, out var run) && run.User == user && DateTime.UtcNow - run.Touched <= Timeout ? run : null;

    /// <summary>Ends a run: what it did not save is gone with its session.</summary>
    public void End(WorkflowRun run)
    {
        _runs.TryRemove(run.Id, out _);
        run.Dispose();
    }
}
