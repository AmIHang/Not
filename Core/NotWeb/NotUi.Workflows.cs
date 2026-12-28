using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Not.Core.Model;
using Not.Core.Model.Localization;
using Not.Core.Persistence;
using Not.Core.Service;
using Not.Schema;
using Compiled = System.Func<object?, Not.Core.Persistence.ISession?, object?[], object?>;

namespace Not.Web;

// Workflows: POST workflow/{entity}/{name}?oid= starts one (for the object, or for none); when it asks the user, the
// answer goes to POST workflow/run/{id} ({ "step": ..., "answer": ... }) and DELETE workflow/run/{id} cancels it.
public static partial class NotUi
{
    private static UiEntityDefinition? RootEntity(UiRepository ui) => ui.Source.Current.ByFullName.GetValueOrDefault(Root);

    private static WorkflowProgram ProgramOf(UiRepository ui, ModelAccess model, UiEntityDefinition owner, UiWorkflow workflow)
        => UiWorkflows.Program(ui.Source.Definition, owner, workflow, name => model.FindClass(name)?.Type ?? FindType(name),
            name => model.FindClass(name)?.Type, ui.ServiceType);

    /// <summary>Prepares every workflow, which compiles and checks it (see <see cref="UiWorkflows.Program"/>).</summary>
    private static void CheckWorkflows(UiDefinition definition, ModelAccess model, Func<string, Type?> serviceOf)
    {
        foreach (var owner in definition.AllEntities())
        {
            foreach (var workflow in owner.Workflows)
                UiWorkflows.Program(definition, owner, workflow, name => model.FindClass(name)?.Type ?? FindType(name),
                    name => model.FindClass(name)?.Type, serviceOf);
            foreach (var e in owner.Events.Where(e => e.Steps.Count > 0))
                UiWorkflows.Program(definition, owner, e, name => model.FindClass(name)?.Type, name => model.FindClass(name)?.Type, serviceOf);
        }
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
            return await Go(run, ui, runs);
        }
        finally
        {
            session?.Dispose();
        }
    }

    private static async Task<IResult> ContinueWorkflow(Guid id, JsonObject? body, HttpContext http, UiRepository ui, ISessionFactory sessions,
        UiWorkflowRuns runs)
    {
        if (Find(id, http, runs) is not { } run)
            return Results.NotFound();
        await run.Lock.WaitAsync();
        try
        {
            if (Find(id, http, runs) == null)    // it ended while this request waited
                return Results.NotFound();
            // An answer to an earlier question (sent twice): what the workflow asks now, without taking it for that.
            if (body?["step"] is JsonValue value && value.TryGetValue(out int step) && step != run.Step)
                return Results.Ok(run.Asked);
            return await Answer(run, ui, sessions, runs, body?["answer"]);
        }
        finally
        {
            run.Lock.Release();
        }
    }

    private static WorkflowRun? Find(Guid id, HttpContext http, UiWorkflowRuns runs)
        => runs.Find(id, NotSecurityExtensions.UserOidOf(http.User), NotSecurityExtensions.TenantOidOf(http.User));

    private static async Task<IResult> CancelWorkflow(Guid id, HttpContext http, UiWorkflowRuns runs)
    {
        if (Find(id, http, runs) is not { } run)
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

    /// <summary>Takes the answer the run waits for and goes on in a new session, if there is anything left to do.</summary>
    private static async Task<IResult> Answer(WorkflowRun run, UiRepository ui, ISessionFactory sessions, UiWorkflowRuns runs, JsonNode? answer)
    {
        var op = run.Program.Ops[run.Position];
        var kind = answer?.GetValueKind();
        switch (op)
        {
            case QuestionOp when kind is not (JsonValueKind.True or JsonValueKind.False):
                return Problem(400, "The answer to a question is true or false.");
            case QuestionOp { Variable: null } when kind == JsonValueKind.False:
            case SelectOp when answer == null:
                return Ended(run, runs, cancelled: true);
            case SelectOp when kind != JsonValueKind.Number:
                return Problem(400, "The answer to a selection is the OID of the chosen object, or null.");
        }
        if (run.Program.EndsAfter(run.Position))
            return Ended(run, runs);

        try
        {
            if (!await run.ResumeAsync(sessions.Create()))
            {
                runs.End(run);
                return Stopped(409, ui.GetMessage(UiMessages.WorkflowObjectDeleted));
            }
            if (op is QuestionOp { Variable: { } variable })
                run.Values[variable] = answer!.GetValue<bool>();
            else if (op is SelectOp select)
            {
                var oid = answer!.GetValue<int>();
                var lookup = ui.GetEntity(select.Type).Lookups[select.Lookup ?? UiNames.DefaultLookup];
                var chosen = await run.Model.PassesAsync(select.Type, oid, Filter(ui, select.Type, lookup),
                    Condition(ui, run.Model, select.Type, lookup.FilterExpression))
                    ? await run.Model.FindAsync(select.Type, oid, []) : null;
                if (chosen == null)
                {
                    run.Dispose();   // it waits still
                    return Problem(400, ui.GetMessage(UiMessages.NotAChoice, $"{select.Type.Name} {oid}"));
                }
                run.Values[select.Variable] = chosen;
            }
            run.Position++;
        }
        catch (Exception e)
        {
            return Failed(run, runs, e);
        }
        return await Go(run, ui, runs);
    }

    /// <summary>
    /// Runs the workflow on from where it is: until it asks the user, which closes its session, or to its end. An error
    /// ends it; what it did not save is gone.
    /// </summary>
    private static async Task<IResult> Go(WorkflowRun run, UiRepository ui, UiWorkflowRuns runs)
    {
        var ops = run.Program.Ops;
        object? Eval(Compiled compiled) => compiled(run.Context, run.Session, run.Values);
        try
        {
            while (run.Position < ops.Count)
            {
                var op = ops[run.Position];
                switch (op)
                {
                    case SaveOp:
                        // shortcut: warnings of rules do not stop a workflow (it cannot ask about them yet); errors do.
                        run.Session.AcceptWarnings = true;
                        await run.Session.CommitAsync();
                        run.Saved = true;
                        break;
                    case MessageOp or QuestionOp or SelectOp:
                        var asked = run.Pause(Ask(ui, run, op));
                        runs.Wait(run);
                        return Results.Ok(asked);
                    case ShowFormOp show:
                        run.Show = ((show.Target == null ? run.Context : Eval(show.Target)) as BusinessObject
                            ?? throw new InvalidOperationException("there is no object to show."), show.Form);
                        break;
                    default:
                        run.Position = await UiWorkflows.RunAsync(run, op, run.Position);
                        continue;
                }
                run.Position++;
            }

            if (run.Show is { Item.OID: 0 })
                throw new InvalidOperationException("the object to show is not saved; save it first.");
            return Ended(run, runs, navigate: run.Show is var (item, form)
                ? new JsonObject { ["entity"] = run.Model.ClassOf(item).Type.FullName, ["oid"] = item.OID, ["form"] = form }
                : null);
        }
        // Also a cancellation, e.g. an API that did not answer in time: the run must not wait at the question before it again.
        catch (Exception e)
        {
            return Failed(run, runs, e);
        }
    }

    private static IResult Failed(WorkflowRun run, UiWorkflowRuns runs, Exception e)
    {
        runs.End(run);
        var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
        return Stopped(400, $"Workflow '{run.Program.Name}' stopped: {(cause as DbUpdateException)?.InnerException?.Message ?? cause.Message}");
    }

    /// <summary>"ended": the run is gone (unlike a refused answer, after which it still waits).</summary>
    private static IResult Stopped(int status, string message)
        => Results.Problem(message, statusCode: status, extensions: new Dictionary<string, object?> { ["ended"] = true });

    private static IResult Ended(WorkflowRun run, UiWorkflowRuns runs, bool cancelled = false, JsonObject? navigate = null)
    {
        runs.End(run);
        return Results.Ok(new JsonObject { ["done"] = true, ["saved"] = run.Saved, ["cancelled"] = cancelled, ["navigate"] = navigate });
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
