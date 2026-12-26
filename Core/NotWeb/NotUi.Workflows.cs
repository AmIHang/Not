using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Persistence;
using Not.Schema;
using Compiled = System.Func<object?, Not.Core.Persistence.ISession?, object?[], object?>;

namespace Not.Web;

// Workflows: POST workflow/{entity}/{name}?oid= starts one (for the object, or for none); when it asks the user, the
// answer goes to POST workflow/run/{id} ({ "answer": ... }) and DELETE workflow/run/{id} cancels it.
public static partial class NotUi
{
    private static UiEntityDefinition? RootEntity(UiRepository ui) => ui.Source.Current.ByFullName.GetValueOrDefault(Root);

    private static WorkflowProgram ProgramOf(UiRepository ui, ModelAccess model, UiEntityDefinition owner, UiWorkflow workflow)
        => UiWorkflows.Program(ui.Source.Definition, owner, workflow, name => model.FindClass(name)?.Type ?? FindType(name),
            name => model.FindClass(name)?.Type, ui.WorkflowSteps);

    /// <summary>Prepares every workflow, which compiles and checks it (see <see cref="UiWorkflows.Program"/>).</summary>
    private static void CheckWorkflows(UiDefinition definition, ModelAccess model, UiWorkflowSteps steps)
    {
        foreach (var owner in definition.AllEntities())
            foreach (var workflow in owner.Workflows)
                UiWorkflows.Program(definition, owner, workflow, name => model.FindClass(name)?.Type ?? FindType(name),
                    name => model.FindClass(name)?.Type, steps);
    }

    private static async Task<IResult> StartWorkflow(string entity, string name, int? oid, UiRepository ui, ISessionFactory sessions,
        UiWorkflowRuns runs)
    {
        var session = sessions.Create();
        try
        {
            var model = new ModelAccess(session);
            if (Owner(ui, model, entity) is not { } owner || UiWorkflows.Find(owner, RootEntity(ui), name) is not var (declaredOn, workflow))
                return Results.NotFound();
            object? context = null;
            if (oid is { } id && (model.FindClass(entity) is not { } classInfo || (context = await model.FindAsync(classInfo.Type, id, [])) == null))
                return Results.NotFound();
            var program = ProgramOf(ui, model, declaredOn, workflow);
            if (!program.IsAvailable(context, session))
                return Problem(409, ui.GetMessage(UiMessages.NotAvailable));

            var run = new WorkflowRun(program, session, context);
            session = null;                      // the run owns it until it ends
            runs.Add(run);
            await run.Lock.WaitAsync();
            try
            {
                return await Go(run, ui, runs, null);
            }
            finally
            {
                run.Lock.Release();
            }
        }
        finally
        {
            session?.Dispose();
        }
    }

    private static async Task<IResult> ContinueWorkflow(Guid id, JsonObject? body, HttpContext http, UiRepository ui, UiWorkflowRuns runs)
    {
        if (runs.Find(id, NotSecurityExtensions.UserOidOf(http.User)) is not { } run)
            return Results.NotFound();
        await run.Lock.WaitAsync();
        try
        {
            run.Touched = DateTime.UtcNow;
            return run.Waiting ? await Go(run, ui, runs, body?["answer"]) : Problem(409, "The workflow does not wait for an answer.");
        }
        finally
        {
            run.Lock.Release();
        }
    }

    private static async Task<IResult> CancelWorkflow(Guid id, HttpContext http, UiWorkflowRuns runs)
    {
        if (runs.Find(id, NotSecurityExtensions.UserOidOf(http.User)) is not { } run)
            return Results.NotFound();
        await run.Lock.WaitAsync();
        try
        {
            runs.End(run);
        }
        finally
        {
            run.Lock.Release();
        }
        return Results.NoContent();
    }

    /// <summary>
    /// Runs the workflow on from where it is, first taking the answer it waits for: until it asks the user again, or
    /// to its end. An error ends it; what it did not save is gone.
    /// </summary>
    private static async Task<IResult> Go(WorkflowRun run, UiRepository ui, UiWorkflowRuns runs, JsonNode? answer)
    {
        var ops = run.Program.Ops;
        object? Eval(Compiled compiled) => compiled(run.Context, run.Session, run.Values);
        try
        {
            if (run.Waiting)
            {
                switch (ops[run.Position])
                {
                    case QuestionOp question:
                        if (answer?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                            return Problem(400, "The answer to a question is true or false.");
                        if (question.Variable is { } variable)
                            run.Values[variable] = answer.GetValue<bool>();
                        else if (!answer.GetValue<bool>())
                            return Ended(run, runs, cancelled: true);
                        break;
                    case SelectOp select:
                        if (answer == null)
                            return Ended(run, runs, cancelled: true);
                        if (answer.GetValueKind() != JsonValueKind.Number)
                            return Problem(400, "The answer to a selection is the OID of the chosen object, or null.");
                        var oid = answer.GetValue<int>();
                        var lookup = ui.GetEntity(select.Type).Lookups[select.Lookup ?? UiNames.DefaultLookup];
                        var chosen = await run.Model.PassesAsync(select.Type, oid, Filter(ui, select.Type, lookup),
                            Condition(ui, run.Model, select.Type, lookup.FilterExpression))
                            ? await run.Model.FindAsync(select.Type, oid, []) : null;
                        if (chosen == null)
                            return Problem(400, ui.GetMessage(UiMessages.NotAChoice, $"{select.Type.Name} {oid}"));
                        run.Values[select.Variable] = chosen;
                        break;
                }
                run.Waiting = false;
                run.Position++;
            }

            while (run.Position < ops.Count)
            {
                var op = ops[run.Position];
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
                            ((LocalizedString)set.Property.GetValue(target)!).Value = (string?)value ?? "";
                        else
                            set.Property.SetValue(target, value);
                        break;
                    case CreateOp create:
                        run.Values[create.Variable] = run.Model.Create(create.Type);
                        break;
                    case SaveOp:
                        await run.Session.CommitAsync();
                        run.Saved = true;
                        break;
                    case DeleteOp delete:
                        run.Session.Broker.Delete((delete.Target == null ? run.Context : Eval(delete.Target)) as BusinessObject
                            ?? throw new InvalidOperationException("there is no object to delete."));
                        break;
                    case JumpUnlessOp jump when Eval(jump.Test) is not true:
                        run.Position = jump.Target;
                        continue;
                    case JumpOp jump:
                        run.Position = jump.Target;
                        continue;
                    case MessageOp or QuestionOp or SelectOp:
                        run.Waiting = true;
                        return Results.Ok(new JsonObject { ["run"] = run.Id, ["ask"] = Ask(ui, run, op) });
                    case ShowFormOp show:
                        run.Show = ((show.Target == null ? run.Context : Eval(show.Target)) as BusinessObject
                            ?? throw new InvalidOperationException("there is no object to show."), show.Form);
                        break;
                    case RunOp step:
                        var result = await step.Step(new UiWorkflowContext(run));
                        if (step.Variable is { } variable)
                            run.Values[variable] = result;
                        break;
                }
                run.Position++;
            }

            if (run.Show is { Item.OID: 0 })
                throw new InvalidOperationException("the object to show is not saved; save it first.");
            var navigate = run.Show is var (item, form)
                ? new JsonObject { ["entity"] = run.Model.ClassOf(item).Type.FullName, ["oid"] = item.OID, ["form"] = form }
                : null;
            var saved = run.Saved;
            runs.End(run);
            return Results.Ok(new JsonObject { ["done"] = true, ["saved"] = saved, ["navigate"] = navigate });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            runs.End(run);
            var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            // "ended": the run is gone (unlike a refused answer, after which it still waits).
            return Results.Problem($"Workflow '{run.Program.Name}' stopped: {(cause as DbUpdateException)?.InnerException?.Message ?? cause.Message}",
                statusCode: 400, extensions: new Dictionary<string, object?> { ["ended"] = true });
        }
    }

    private static IResult Ended(WorkflowRun run, UiWorkflowRuns runs, bool cancelled)
    {
        var saved = run.Saved;
        runs.End(run);
        return Results.Ok(new JsonObject { ["done"] = true, ["saved"] = saved, ["cancelled"] = cancelled });
    }

    /// <summary>What the client shows to get an answer: a message, a question or a lookup to choose from.</summary>
    private static JsonObject Ask(UiRepository ui, WorkflowRun run, Op op)
    {
        string Text(object? text, Compiled[] args)
        {
            var format = UiRepository.Resolve(text, "");
            if (args.Length == 0)
                return format;
            var values = args.Select(a => a(run.Context, run.Session, run.Values)).Select(v => v is BusinessObject bo ? ui.GetDisplayText(bo) : v);
            return string.Format(CultureInfo.CurrentCulture, format, [.. values]);
        }
        JsonObject Buttons(params string[] names) => new(names.Select(n => KeyValuePair.Create(n.ToLowerInvariant(), (JsonNode?)ui.GetMessage(n))));

        return op switch
        {
            MessageOp message => new JsonObject
            {
                ["kind"] = "message",
                ["text"] = Text(message.Text, message.Args),
                ["severity"] = message.Severity,
                ["buttons"] = Buttons(UiMessages.Ok),
            },
            QuestionOp question => new JsonObject
            {
                ["kind"] = "question",
                ["text"] = Text(question.Text, question.Args),
                ["buttons"] = Buttons(UiMessages.Yes, UiMessages.No),
            },
            SelectOp select => new JsonObject
            {
                ["kind"] = "selectObject",
                ["entity"] = select.Type.FullName,
                ["lookup"] = select.Lookup ?? UiNames.DefaultLookup,
                ["list"] = select.List,
                ["title"] = UiRepository.Resolve(select.Title, ui.GetTitle(select.Type)),
                ["buttons"] = Buttons(UiMessages.Ok, UiMessages.Cancel),
            },
            _ => throw new InvalidOperationException($"{op} asks nothing."),
        };
    }
}
