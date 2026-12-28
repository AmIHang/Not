# Architecture and projects

## From YAML to a running application

1. A `.notproject` file declares project metadata, references, languages, and the files that make up each local layer.
2. The model project's build invokes `NotGenerator`. It generates .NET business objects and metadata, layer registration, and the combined UI model.
3. An ASP.NET Core host registers the generated model and layers, configures persistence, and exposes the UI endpoints. See the [sample host](../../Samples/NotFramework.Sample.Web/Program.cs) for the wiring.
4. The React client fetches the UI model and business data over HTTP. It renders navigation, lists, forms, lookups, and workflow interactions.

The model and persistence libraries expose `BusinessObject` with its `OID` identity, metadata types such as `ClassInfo`, and the session and broker abstractions. Entity Framework Core provides persistence. The repository has PostgreSQL and SQLite providers, and the EF Core model supports table-per-hierarchy and table-per-type inheritance mapping.

## Applications and modules

An application has a model and a web host with a client. A module contributes reusable layers and has a model project for building and checking its declarations. Create either from the designer using the versioned [project templates](../../Templates/README.md).

References bring layers from other projects into the application. Layers can introduce classes, extend existing ones, and contribute declarations for their UI and behaviour. The [sample](../../Tests/NotFramework.Sample.Model/sample.notproject) references the framework and declares Base before Product.

### Where a referenced project comes from

| Reference in the `.notproject` file | Source | In the designer |
| --- | --- | --- |
| `{ name: Contacts, path: ../Contacts }` | Project reference: the project in that folder (or a `.notproject` file) | Edited along with the application |
| `path` with `git` and `branch` | Git submodule | Read only |
| `id` and `version` without `path` | NuGet package | Read only |

Use a project reference to develop a module together with an application:

```yaml
references:
  - { id: 9f5b1f3d-4da9-4861-a6e8-c9c9e23e85b2, name: Not, path: lib/not, git: "https://github.com/AmIHang/Not" }
  - { name: Contacts, path: ../Contacts }
```

Also name the module's layer in `dependsOn` of the layer that uses it. The build compiles the module's layers from their folder, so changes take effect without packing it. If the module itself uses packages, reference them in the application's project file too.

The designer writes changes to the module's own files. It refuses a change that the module could not hold without the application, such as a reference to one of the application's classes. The framework stays read only wherever it comes from. So does a folder set in the `.notproject.user` file. With an `id` and a `version` on the reference, a release build (`-p:NotFromPackages=true`) takes the module from its package instead.

Keep model identifiers stable when renaming a class, property, or association. These identifiers let [schema updates](Database-Updates.md) match renamed items to existing tables and columns.

## Declaration files

| Layer entry | Purpose |
| --- | --- |
| `model` | Classes, properties, extensions, associations, and [view models](UI-and-Behaviour.md#ask-for-input-with-a-view-model) |
| `ui` | Navigation, entity views, lookups, commands, and texts |
| `workflows` | Named sequences of steps the server can run |
| `rules` | Declarative rules |
| `events` | Handlers for model events |
| `knowns` | [Known objects](Module-Services.md#known-objects) the server creates when they are missing |
| `settings` | Configuration values for module services |

The [generated schemas](../../Schemas) describe the supported declaration syntax. The sample project shows how the file types fit together.

[Back to the wiki](Home.md)
