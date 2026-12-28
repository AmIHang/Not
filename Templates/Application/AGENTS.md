# __Name__

A Not application: its model, UI and logic are YAML files, and the build generates the code from them. The framework
is in `__Not__` (do not change it here).

## Files

- `__name__.notproject`: the project. It lists its layers (the lowest first) with their files, and the projects it
  builds on (the framework, modules). `languages: [en, de]` are the application's languages: the first is the
  invariant one (texts without a language, `""`, are in it), the others follow in the order they are shown in.
- `__Name__.Model/__name__.yaml`: the model of the `__Name__` layer. Classes with properties, interfaces and
  associations.
- `__Name__.Model/__name__.ui.yaml`: how the classes show (features, lists, forms, lookups, menus; `main` is the
  navigation). Workflows, rules and events go into files of their own (`*.workflows.yaml`, `*.rules.yaml`,
  `*.events.yaml`), which the project file lists for the layer. They are laid out like the UI file. `accent` at the top of the UI
  file is the application's accent colour: `accent: teal` or `accent: "#12b886"`, or by theme `accent: { "": teal, dark: cyan }`.
  A list or form with `style: { mobile-alternative: <name> }` shows that other list or form of the class on a phone.
- `__Name__.Model/Logic/__Name__Layer.cs`: what the layer brings along in code, in its `Register`: module services
  (`class DocumentService : ModuleService<DocumentService>`, their settings are their properties), known objects with
  computed values and lookup filters. Every project built on the layer has them. A higher layer that registers the same service again (or
  one derived from it) decides in its `Merge` whether it replaces the lower one, merges into it or runs next to it.
  Workflows call code through a module service: a `service:` step puts it into a variable, expressions call its methods.
- `*.knowns.yaml`: known objects, e.g. permissions and roles the application relies on (`knowns:` for the layer, laid out
  like the UI file): the server creates those that are missing when it starts. Their classes implement
  `Not.Core.Model.IKnown`: `Role: { knowns: [{ name: Clerk, key: { ShortName: __Name__.Clerk }, values: { Name: Clerk } }] }`.
  A reference names another one by its ShortName. Code has each as a field: `__Name__Layer.Clerk.Get(session)`;
  one that code never asks for (e.g. a RolePermission) is named `"#"` and gets none.
- `*.settings.yaml`: settings of module services (their properties), under the full name of the service
  (`Shop.Base.DocumentService:`), listed as `settings:` for the layer. The host's configuration
  (`Not:Services:<full name>`) goes over them.
- `*.sheets.yaml`: where the designer draws the classes. Only the designer needs them.
- `__Name__.Web`: the host and its client (`ClientApp`).
- `__Name__.Web/ClientApp/public`: the application's icon (`icon-192.png`, `icon-512.png`: opaque squares, the mark in
  the middle) and `manifest.webmanifest`, which make it installable on a phone or desktop. The sign-in page shows the
  icon, too (the `apple-touch-icon` of `index.html`). The designer changes the icon (Overview). By hand, add the files
  under new names and enter those in the manifest and in `index.html`: installed apps do not notice a new image under an
  old name. Never rename or move the manifest or change its `start_url`, installed apps look for updates there.
- `__Name__.Web/ClientApp/android`, if the application has an Android app: its Android project (Capacitor), built with
  `npm run app` in `ClientApp`. The designer adds and removes it (Overview). Never change the app ID of a published app.

The JSON schemas of every kind of file are in `__Not__/Schemas` (VS Code checks the files with them, see
`.vscode/settings.json`).

## Rules

- Ids stay the same for good. This covers `cid` of classes, interfaces and view models, `id` of properties and associations, and
  the layer's `cidPrefix`. Never renumber or reuse an id. A new one is the highest so far plus one.
- Change only this project's own layers and those of modules its project file refers to by a `path` without `git`. A class
  of any other lower layer (e.g. `User` of Security) gets properties through an `extensions` entry, never by editing the
  framework. A module must hold without this project, too.
- A higher layer overlays what a lower one says. In UI files, workflows, rules and events, name what you change.
- After every change, check the project: `not validate` (or the MCP tool `validate`). It checks what the build checks.

## Tools

- `not mcp` is an MCP server for AI agents, configured in `.mcp.json` and `.vscode/mcp.json`. Its tools:
  `project_summary`, `get_model`, `get_ui`, `get_schema`, `validate`, `add_class`, `add_properties`,
  `add_association` and `save_ui`. Its saves check the whole model before they write and keep comments and layout.
- `not designer` is the visual designer. It loads the files again when they change, so it can stay open while you
  edit them.
- Build: `dotnet build`. Run: in `__Name__.Web/ClientApp` `npm install` and `npm run build`, then
  `dotnet run --project __Name__.Web`, and sign in as admin/admin.

The `not` tool: `dotnet tool install -g NotFramework.Tool`, or the install script of the framework's build.
Without installing it, from the framework's folder: `__Not__/not.cmd designer .` (Windows) or `__Not__/not.sh designer .`
(macOS, Linux), the same for `validate` and `mcp`. The first run builds it (its client with Node.js).
