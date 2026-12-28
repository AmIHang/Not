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
// answer goes to POST workflow/run/{id} ({ "step": ..., "answer": ..., "acceptWarnings": true }) and DELETE workflow/run/{id} cancels it.
public static partial class NotUi
{
    private static UiEntityDefinition? RootEntity(UiRepository ui) => ui.Source.Current.ByFullName.GetValueOrDefault(Root);

    private static WorkflowProgram ProgramOf(UiRepository ui, ModelAccess model, UiEntityDefinition owner, UiWorkflow workflow)
        => UiWorkflows.Program(ui.Source.Definition, owner, workflow, name => model.TypeOf(name) ?? FindType(name),
            model.TypeOf, ui.ServiceType);

    /// <summary>Prepares every workflow, which compiles and checks it (see <see cref="UiWorkflows.Program"/>).</summary>
    private static void CheckWorkflows(UiDefinition definition, ModelAccess model, Func<string, Type?> serviceOf)
    {
        foreach (var owner in definition.AllEntities())
        {
            foreach (var workflow in owner.Workflows)
                UiWorkflows.Program(definition, owner, workflow, name => model.TypeOf(name) ?? FindType(name),
                    model.TypeOf, serviceOf);
            foreach (var e in owner.Events.Where(e => e.Steps.Count > 0))
                UiWorkflows.Program(definition, owner, e, model.TypeOf, model.TypeOf, serviceOf);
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
            return await Answer(run, ui, sessions, runs, body?["answer"], body?["acceptWarnings"] is JsonValue accept && accept.TryGetValue(out bool yes) && yes);
        }
        finally
        {
            run.Lock.Release();
        }
    }

    /// <summary>The form of the dialog a run waits at as it would be with the values set; the run keeps none of them.</summary>
    private static async Task<IResult> EvaluateWorkflowForm(Guid id, JsonObject body, HttpContext http, UiRepository ui, ISessionFactory sessions,
        UiWorkflowRuns runs)
    {
        if (Find(id, http, runs) is not { } run)
            return Results.NotFound();
        await run.Lock.WaitAsync();
        try
        {
            if (Find(id, http, runs) == null || body["step"] is not JsonValue value || !value.TryGetValue(out int step) || step != run.Step
                || run.Program.Ops[run.Position] is not EditFormOp edit || !await run.ResumeAsync(sessions.Create()))
                return Results.NotFound();
            var view = ui.GetEntity(run.Edited!.GetType());
            await Apply(ui, run.Model, run.Edited, view, view.Forms[edit.Form], body["values"] as JsonObject ?? [], []);
            runs.Wait(run);   // whoever fills in a form is still there
            return Results.Ok(Form(ui, run.Model, run.Edited, edit.Form, view.Forms[edit.Form]));
        }
        finally
        {
            run.Dispose();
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
    private static async Task<IResult> Answer(WorkflowRun run, UiRepository ui, ISessionFactory sessions, UiWorkflowRuns runs, JsonNode? answer,
        bool acceptWarnings)
    {
        var op = run.Program.Ops[run.Position];
        var kind = answer?.GetValueKind();
        switch (op)
        {
            case QuestionOp when kind is not (JsonValueKind.True or JsonValueKind.False):
                return Problem(400, "The answer to a question is true or false.");
            case QuestionOp { Variable: null } when kind == JsonValueKind.False:
            case SelectOp or EditFormOp when answer == null:
                return Ended(run, runs, cancelled: true);
            case SelectOp when kind != JsonValueKind.Number:
                return Problem(400, "The answer to a selection is the OID of the chosen object, or null.");
            case EditFormOp when answer is not JsonObject:
                return Problem(400, "The answer to a form is an object with its values by feature, or null.");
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
            else if (op is EditFormOp edit)
            {
                if (await Edit(run, ui, edit, (JsonObject)answer!, acceptWarnings) is { } refused)
                {
                    run.Dispose();   // it waits still, with the object as it was before this answer
                    runs.Wait(run);
                    return refused;
                }
                run.Edited = null;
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
    /// Sets what the user entered in the dialog; returns why it is refused, or null. The rules of a view model are checked
    /// here, those of an entity when it is saved.
    /// </summary>
    private static async Task<IResult?> Edit(WorkflowRun run, UiRepository ui, EditFormOp edit, JsonObject values, bool acceptWarnings)
    {
        var item = run.Edited!;
        var errors = await SetValues(ui, run.Model, item, ui.GetEntity(item.GetType()).Forms[edit.Form], values);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);
        if (item is not IViewModel viewModel)
            return null;
        var broken = new UiRules(ui).Broken(run.Session, viewModel);
        if (broken.Any(b => !b.IsWarning))
            return Results.ValidationProblem(broken.Where(b => !b.IsWarning)
                .SelectMany(b => b.Features.DefaultIfEmpty("").Select(f => (Key: f, b.Text)))
                .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Select(x => x.Text).Distinct().ToArray()));
        if (broken.Count == 0 || acceptWarnings)
            return null;
        string Title(string feature) => run.Model.PropertiesOf(item.GetType()).FirstOrDefault(p => p.PropertyName == feature) is { } p ? ui.GetTitle(p) : feature;
        return Warned(ui, [.. broken.Select(b => b.Features.Count == 0 ? b.Text : $"{string.Join(", ", b.Features.Select(Title))}: {b.Text}")]);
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
                    case MessageOp or QuestionOp or SelectOp or EditFormOp:
                        if (op is EditFormOp edit)
                            run.Edited = (edit.Target == null ? run.Context : Eval(edit.Target)) ?? throw new InvalidOperationException("there is no object to edit.");
                        var asked = run.Pause(Ask(ui, run, op));
                        runs.Wait(run);
                        return Results.Ok(asked);
                    case ShowFormOp show:
                        run.Show = ((show.Target == null ? run.Context : Eval(show.Target)) as BusinessObject
                            ?? throw new InvalidOperationException("there is no object to show."), show.Form);
                        break;
                    default:
                        run.Position = await UiWorkflows.RunAsync(run, op, run.Position);
                        if (op is CreateOp create && run.Values[create.Variable] is IViewModel created)
                            SetInitialValues(run.Model, ui.GetEntity(create.Type), created, create.Constructor!.GetCustomAttribute<StartValuesAttribute>()?.Names);   // an entity gets them in the form that adds it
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

    /// <summary>What the client shows to get an answer: a message, a question, a lookup to choose from or a form to fill in.</summary>
    private static JsonObject Ask(UiRepository ui, WorkflowRun run, Op op)
    {
        string Text(object? text, Compiled[] args)
        {
            var format = UiRepository.Resolve(text, "");
            if (args.Length == 0)
                return format;
            var values = args.Select(a => a(run.Context, run.Session, run.Values)).Select(v => v is BusinessObject or IViewModel ? ui.GetDisplayText(v) : v);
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
            EditFormOp edit => new JsonObject
            {
                ["kind"] = "editForm",
                ["form"] = Form(ui, run.Model, run.Edited!, edit.Form, ui.GetEntity(run.Edited!.GetType()).Forms[edit.Form]),
                ["buttons"] = Buttons(UiMessages.Ok, UiMessages.Cancel),
            },
            _ => throw new InvalidOperationException($"{op} asks nothing."),
        };
    }
}
