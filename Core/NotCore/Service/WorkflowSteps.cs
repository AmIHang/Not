using Not.Core.Persistence;

namespace Not.Core.Service;

/// <summary>
/// Workflow steps written in code, run by name (<c>run: { name: ..., variable: ... }</c> in a workflow file). A layer
/// registers them in its code (<see cref="NotLayerBuilder.WorkflowStep(string, Func{IWorkflowStepContext, object?})"/>);
/// one of the same name in a higher layer takes the place of the lower one.
/// </summary>
public sealed class WorkflowSteps
{
    private readonly Dictionary<string, Func<IWorkflowStepContext, Task<object?>>> _steps = [];

    public void Add(string name, Func<IWorkflowStepContext, Task<object?>> step) => _steps[name] = step;

    public Func<IWorkflowStepContext, Task<object?>>? Find(string name) => _steps.GetValueOrDefault(name);
}

/// <summary>What a step written in code gets of the running workflow: its context object, its session and its variables.</summary>
public interface IWorkflowStepContext
{
    /// <summary>The object the workflow runs for, or null (e.g. one started from the main menu).</summary>
    object? Context { get; }
    ISession Session { get; }
    object? Get(string variable);
    void Set(string variable, object? value);
}
