# __Name__

A Not module: layers that other projects build on (they name it in their references and its layers in `dependsOn`).
It is never hosted on its own. Its model, UI and logic are YAML files, and the build generates the code from them.
The framework is in `__Not__` (do not change it here).

## Files

- `__name__.notproject`: the project. It lists its layers (the lowest first) with their files, and the projects it
  builds on (the framework, other modules). `languages: [en, de]` are the languages of its texts, the first the
  invariant one (texts without a language, `""`, are in it); an application that uses the module has its own.
- `__Name__.Model/__name__.yaml`: the model of the `__Name__` layer. Classes with properties, interfaces and
  associations.
- `__Name__.Model/__name__.ui.yaml`: how the classes show (features, lists, forms, lookups, menus). Workflows, rules
  and events go into files of their own (`*.workflows.yaml`, `*.rules.yaml`, `*.events.yaml`), which the project
  file lists for the layer. They are laid out like the UI file. `accent` at the top of the UI
  file is the application's accent colour: `accent: teal` or `accent: "#12b886"`, or by theme `accent: { "": teal, dark: cyan }`.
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
- `__Name__.Model`: builds the layers to check them.

The JSON schemas of every kind of file are in `__Not__/Schemas` (VS Code checks the files with them, see
`.vscode/settings.json`).

## Rules

- Ids stay the same for good. This covers `cid` of classes, interfaces and view models, `id` of properties and associations, and
  the layer's `cidPrefix`. Never renumber or reuse an id. A new one is the highest so far plus one. Projects that
  build on the module rely on them.
- Change only this project's own layers and those of modules its project file refers to by a `path` without `git`. A class
  of any other lower layer gets properties through an `extensions` entry.
- A released version is not changed. A fix keeps the module compatible; a breaking change needs a new feature or
  major version (`version` in the project file, major.feature.fix).
- After every change, check the project: `not validate` (or the MCP tool `validate`). It checks what the build checks.

## Tools

- `not mcp` is an MCP server for AI agents, configured in `.mcp.json` and `.vscode/mcp.json`. Its tools:
  `project_summary`, `get_model`, `get_ui`, `get_schema`, `validate`, `add_class`, `add_properties`,
  `add_association` and `save_ui`. Its saves check the whole model before they write and keep comments and layout.
- `not designer` is the visual designer. It loads the files again when they change, so it can stay open while you
  edit them.
- Build: `dotnet build`.

The `not` tool: `dotnet tool install -g NotFramework.Tool`, or the install script of the framework's build.
Without installing it, from the framework's folder: `__Not__/not.cmd designer .` (Windows) or `__Not__/not.sh designer .`
(macOS, Linux), the same for `validate` and `mcp`. The first run builds it (its client with Node.js).
