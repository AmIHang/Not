# UI and behaviour

## Views and controls

UI files configure navigation, entity lists and forms, lookups, commands, and localized texts. Start with the [sample Base UI](../../Tests/NotFramework.Sample.Model/base.ui.yaml) and see what the [Product layer adds](../../Tests/NotFramework.Sample.Model/product.ui.yaml).

A lookup can expose quick search and filter features. The React list puts searches and filters in the URL so users can return to a filtered list or share a link. Applications can register custom React controls and select them through a feature's `control-source` style. See the [client documentation](../../Client/README.md) for control selection and registration.

## Small screens

The client adapts lists and forms to a phone by itself: rows become cards and tiles stand below each other. Where a phone should show something else, give the list or form a `mobile-alternative`, the name of another list or form of the same entity.

```yaml
lists:
  complete:
    style: { mobile-alternative: mobile }
    columns: [Name, Phone, HomeStation, Tenant]
  mobile:
    columns: [Name, Phone]
forms:
  default:
    style: { mobile-alternative: mobile }
    items: [...]
  mobile:
    items: [{ feature: Name }, { feature: Phone }]
```

It applies wherever the list or form is shown by its name: from the navigation, in a collection, and as the form that opens for an object. Without an alternative, the phone shows the same list or form. The build rejects a name that does not exist. In the designer, set it with **On small screens show instead** of a list or form.

A layer that declares a list or form again replaces it as a whole, including its `mobile-alternative`.

## Workflows, rules, and events

Workflows run on the server and can pause for user input. The [sample workflows](../../Tests/NotFramework.Sample.Model/product.workflows.yaml) show a form command that confirms deactivation, a workflow that lets the user pick a station, and a menu command that calls a module service. For additional declarations, see the sample's [rules](../../Tests/NotFramework.Sample.Model/product.rules.yaml) and [events](../../Tests/NotFramework.Sample.Model/product.events.yaml).

### Ask for input with a view model

A view model is a class that a workflow shows in a dialog, such as the period and depot for generating shifts. It is not an entity: it has no table, no `OID`, and no update scripts, and nothing saves it. Declare it in a model file. Its `cid` shares the number range of the layer's classes and interfaces; its properties and references have no ids. A reference points to an entity, which gets no property for it.

```yaml
viewModels:
  - cid: 3
    name: ResidentsMove
    properties:
      - { name: OnlyActive, type: bool, required: true }
    references:
      - { name: To, class: Station, required: true }
```

The generator writes a partial class, so you can add methods in C#. In a UI file, a view model has a style, texts, features, custom features, and forms like an entity. A workflow creates it, shows its form with `editForm`, and passes it to your code:

```yaml
steps:
  - create: { entity: Sample.Product.ResidentsMove, variable: move }
  - editForm: { object: move, form: default }
  - set: { variable: count, value: move.Apply(session) }
  - save: {}
```

- To fill a view model from an object, give it [constructors](#constructors-of-a-view-model).
- Only what the YAML declares can be shown in a form. The class can have more fields and properties of its own.
- `form` is optional; the default is the form `default`. Cancelling the dialog ends the workflow without saving.
- The dialog checks required values, lengths, and lookups, and the view model's own rules. A view model can have `required`, `range`, `length`, `regex`, `expression`, and `fail` rules; warnings can be confirmed.
- `editForm` also edits an entity, by default the workflow's object. The values stay unsaved until a `save` step, which is also when the entity's rules run. A broken rule then stops the workflow, so ask for what the rules need in the form.
- A dialog shows collections without commands to add, open, or delete, and it ignores `mobile-alternative`.
- A view model has no lists, lookups, menus, workflows, or events, and no menu command opens it directly.

The sample's `moveResidents` workflow uses [ResidentsMove](../../Tests/NotFramework.Sample.Model/ResidentsMove.Logic.cs). In the designer, draw a view model with its own tool on the model sheet, set its form under **UI**, and add the **Edit form** step under **Logic → Workflows**.

#### Constructors of a view model

A view model can have several constructors. Each takes parameters, which are entities (`class`) or values (`type`), and says what the properties and references start with. The start values are C# expressions; what is not named stays empty.

```yaml
viewModels:
  - cid: 3
    name: ResidentsMove
    # properties and references as above
    constructors:
      - parameters: [{ name: station, class: Station }]
        values: { From: station, OnlyActive: "false" }
```

The `create` step calls the one whose parameters its `arguments` name. The arguments are expressions of the workflow. Without arguments it calls the constructor without parameters:

```yaml
- create: { entity: Sample.Product.ResidentsMove, arguments: { station: context.HomeStation }, variable: move }
```

- The constructor without parameters is always there. To give it start values, declare one with `values` only.
- Two constructors of a view model need different parameter names, and different types.
- A start value wins over the `initial-value` of the UI, which fills the rest.
- An argument for a value parameter such as `int` must not be empty: use an expression like `Count ?? 0` for a property that can be. A reference can be empty, so write `company?.City` in the start value then.
- For more than values, such as a loop or a field the YAML does not declare, write the constructor in C# in the partial class and call it by the class's name: `set: { variable: move, value: ResidentsMove(context) }`. The UI's initial values do not apply then. The class needs a public constructor without parameters as well: the generator writes it once the YAML declares a constructor, so remove your own then.

In the designer, double-click the view model and open **Constructors**. The **Create** step under **Logic → Workflows** then offers them.

### While a workflow waits for the user

At a `message`, `question`, `selectObject`, or `editForm` step the server closes the workflow's session. It keeps only the position, the variables, and the changes that are not saved yet, so a waiting workflow holds no database connection and locks no objects. The answer continues the workflow in a new session at the next step:

- **No step runs twice.** A call to an external API before a question is not repeated after the answer, and its result stays in its variable. New objects do not run their `created` events again.
- **Objects are read again.** The workflow sees what others saved in the meantime and writes only the properties it changed itself. If both changed the same property, the workflow wins.
- **An object that was deleted in the meantime ends the workflow** with a message. This applies to the workflow's object, its changed objects, and the objects in its variables.
- **A workflow nobody answers ends after 15 minutes.** Restarting the server also ends the workflows that wait. What they did not save is lost.

A variable can hold a single object, a view model, a module service, or plain values such as numbers, texts, and classes made of them. It cannot hold a query, a list of objects, or a class with objects of the model if the workflow goes on after a wait; startup rejects such a workflow. A view model is kept with everything in it, including private fields and what its constructor set; the objects it refers to are read again, and its constructor does not run again. The same limits apply to its fields. Store what you need from it instead, such as a count. C# fields and properties that are not part of the model are not kept for changed or new objects.

A `save` step and an external call cannot be undone together. Save first and call the external system afterwards. An error or timeout in a step ends the workflow, and nothing is repeated automatically.

## Two people change the same object

Every object has a version, which each saved change raises by one. A form sends the version it was loaded with when it saves or deletes. If someone else saved the object in the meantime, nothing is saved and the user is asked:

- **Reload** shows the current state and discards the input.
- **Overwrite** (or **Delete anyway**) goes on. Only the features the user changed are written, the rest stays as the other user saved it. If the object changes once more before that, the user is asked again.
- **Cancel** returns to the form with the input still there.

The version belongs to the object as a whole: two users who change different features of it get the question too. Adding or deleting an object of a collection does not change the version of the collection's owner. When an event changes another object, that object's version rises as well, so an open form of it is out of date.

Workflows do not ask: they save what they changed over what others saved in the meantime.

The endpoints take the version as the query parameter `version` and answer a conflict with status 409 and a `conflict` object in the problem, which no other 409 has. Its `reason` is `changed` (with the current `version`) or `deleted`. Calls without `version` overwrite what others saved. In a custom control, `conflictOf(error)` of `@not/ui` recognizes the conflict. Server code that saves through a session overwrites too, unless it calls `ExpectVersion` on the `DatabaseContext`. The texts are messages of the `System` layer (`ChangedMeanwhile`, `Overwrite`, and so on) and can be replaced like the others.

Existing databases need an [update script](Database-Updates.md#add-the-version-column-to-an-existing-database) for the version.

## Record who changed an object

A class that takes on the interface `IAudit` of the Security layer keeps its history:

```yaml
classes:
  - cid: 1
    name: Order
    interfaces: [Not.Modules.Security.IAudit]
```

A class of a lower layer gets it with an extension (`extensions: [{ class: ..., interfaces: [Not.Modules.Security.IAudit] }]`). Any commit of a session records, whether it comes from a form, a workflow, an event, or code:

- **Created:** `CreatedAt` (UTC) and `CreatedBy` of the object are set when it is saved for the first time.
- **Changed:** each changed property or reference writes an `AuditEntry` with the class (`EntityName`), the `ObjectOid`, the `Property`, its `OldValue` and `NewValue`, and when and by whom (`CreatedAt`, `CreatedBy`). Values are text, a reference is the OID it points to, or `new` if the same commit adds that object. A localized text has an entry per language, such as `Description:de`.
- **Deleted:** one `AuditEntry` without a `Property`.

Of a user with `IsSystem`, only what they create is recorded, not what they change or delete. An entry without a user comes from code that runs without one, for example at startup or in a job. Entries belong to the tenant of the object. That a user's password changed is recorded, but not its hash.

```csharp
var history = session.Query<AuditEntry>().Where(e => e.EntityName == typeof(Order).FullName && e.ObjectOid == order.OID).OrderBy(e => e.OID);
```

Keep in mind:

- The framework declares no list or form for `AuditEntry`, so the UI endpoints do not serve it. Declare them in a UI file to show the history. Where a form shows `CreatedAt` or `CreatedBy`, set `edit: none` on these features.
- A user whom an object or an entry names cannot be deleted. Clear `IsActive` instead.
- SQL and cascades in the database are not recorded.
- Renaming a class or moving it to another namespace leaves the old name in its entries. Correct `EntityName` in the update script.

Existing databases need an [update script](Database-Updates.md#add-the-audit-table-to-an-existing-database).

## Themes

Set the accent in a layer's UI file or in the designer under **Overview**: **Default** is the accent for every theme, **Dark** the one for the dark theme.

```yaml
accent: { "": teal, dark: cyan }
```

The empty key supplies the accent for themes without their own value. You can also use a single palette name such as `accent: teal` or a quoted hex colour such as `accent: "#12b886"`. A higher layer's all-theme accent replaces the lower layer's theme-specific accents. A higher layer that names individual themes overrides those themes only. The client uses its own primary colour when the layers specify no accent. The host application's React client selects the colour scheme through the `NotApp` prop `colorScheme`.

## Languages

Set languages in the hosted application's `.notproject` file. The designer exposes this under **Overview**.

```yaml
languages: [en, de, fr]
```

The first code is the invariant language. It supplies unqualified UI texts and the main column of localized properties. Other languages fall back to it and appear in declaration order. The default is `[en, de]`. The hosted project's list governs the application.

`AddNotLayers` configures the languages and `app.UseNotLanguages()` applies request localization. When upgrading an older host that hardcodes its language list with `UseRequestLocalization`, use `UseNotLanguages()` to pick up the project's list.

Changing the list requires a build and can change database columns. See [database updates](Database-Updates.md) before removing a language or changing the invariant language.

[Back to the wiki](Home.md)
