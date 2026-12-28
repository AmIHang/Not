# Module services

Each layer can contribute services, [known objects](#known-objects), and lookup filters. The generator creates a partial `<Layer>Layer` class. The layer implements its `Register` method. The host registers the composed layers with `builder.Services.AddNotLayers<ProductLayers>()`, using the generated class for its top layer.

```csharp
static partial class ShopLayer
{
    static partial void Register(NotLayerBuilder layer) => layer
        .Service<DocumentService>(s => s.Folder = "data/templates")
        .LookupFilter<Customer>("Active", q => q.Where(c => c.IsActive));
}
```

A module service derives from `ModuleService<TService>` with its service type as `TService`. It can also be registered under an interface with `Service<IMailService, SmtpMailService>()`. Resolve a service through dependency injection or `session.GetService<TService>()`.

## Compose layers

When a higher layer registers the same service or a subclass, the framework calls the higher instance's `Merge(lower)` method.

| Result | Effect |
| --- | --- |
| `Replace` | Use the higher instance in place of the lower one. This is the default. |
| `Merge` | Keep the lower instance after the higher one has applied its changes to it. |
| `Parallel` | Keep both instances. Single-service resolution selects the higher one, and `GetServices` returns both. |

A layer can register a service type once. A lookup filter with the same name in a higher layer overrides the lower one.

## Configure and start services

Settings are bound to service properties before merging. Later sources take precedence.

1. Property defaults in code.
2. Configuration callbacks passed to `Service<T>()`.
3. Layer files listed under `settings`, in layer order. Values merge individually and lists are replaced as a whole.
4. Host configuration under `Not:Services:<fully qualified service name>`.

For example, a layer settings file can contain:

```yaml
Shop.Base.DocumentService:
  Folder: data/templates
```

Settings use the fully qualified service name and apply to each instance of that service. An unknown service or property in settings stops startup.

Startup applies database updates, creates and merges services, creates missing known objects, and starts services in layer order. Services start with a system session and stop in reverse order. A service can open a privileged session for its own work through `ISessionFactory.CreateSystem()`.

## Known objects

A known object is one the application relies on, such as a permission or a role. The server finds it by its key and creates it at startup when it is missing. It never changes an existing one, so what users edit stays. Its class needs the interface `Not.Core.Model.IKnown`, which you can add in the designer's Model tab.

Declare known objects in the designer under **Logic**, **Known objects**, or in a `*.knowns.yaml` file that the project file lists under `knowns` of the layer:

```yaml
packages:
  Not.Modules.Security:
    entities:
      Role:
        knowns:
          - { name: Dispatcher, key: { ShortName: Shop.Dispatcher }, values: { Name: Dispatcher } }
      RolePermission:
        knowns:
          - { name: "#", key: { Role: Shop.Dispatcher, Permission: Shop.Stations.Manage } }
```

- `name` is unique in the layer. The generator makes a field of the layer's class of it, so code reads the object with `ShopLayer.Dispatcher.Get(session)`.
- The name `"#"` is for an object that code never asks for, such as the permission of a role. The server creates it too, but it gets no field. Any number of objects can have it. The quotes are needed, because `#` starts a comment in YAML.
- `key` holds the values the object is found by, `values` what a new object gets besides.
- A reference names another known object by its `ShortName`, including one declared in code. The build cannot check that name: a `ShortName` nobody declares creates an object with only that value.
- A change takes effect with the next build and start of the application.

A layer can also declare known objects in code, for values that must be computed, and register them with `layer.Known(typeof(ShopKnown))`. Layers that declare the same `ShortName` of a class mean the same object, and the lowest layer's declaration creates it. See the sample's [known objects](../../Tests/NotFramework.Sample.Model/product.knowns.yaml).

## Call a service from a workflow

A `service` step binds the registered service to a variable. Later steps can call its methods in expressions.

```yaml
- service: { type: Sample.Product.ContactService, variable: contacts }
- set: { variable: count, value: contacts.Count(session) }
- message: { text: { ref: Sample.Base.Contact/Counted }, args: [count] }
```

The server validates service references and expressions at startup. Events can also use services. See the sample's [layer registration](../../Tests/NotFramework.Sample.Model/ProductLayer.cs) and [service implementation](../../Tests/NotFramework.Sample.Model/ContactService.cs).

[Back to the wiki](Home.md)
