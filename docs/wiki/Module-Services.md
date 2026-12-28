# Module services

Each layer can contribute services, known objects, and lookup filters. The generator creates a partial `<Layer>Layer` class. The layer implements its `Register` method. The host registers the composed layers with `builder.Services.AddNotLayers<ProductLayers>()`, using the generated class for its top layer.

```csharp
static partial class ShopLayer
{
    static partial void Register(NotLayerBuilder layer) => layer
        .Known(typeof(ShopKnown))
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

A layer can register a service type once. A lookup filter with the same name in a higher layer overrides the lower one. Known objects are created when missing. Layers that refer to the same known-object key resolve the same object.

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

## Call a service from a workflow

A `service` step binds the registered service to a variable. Later steps can call its methods in expressions.

```yaml
- service: { type: Sample.Product.ContactService, variable: contacts }
- set: { variable: count, value: contacts.Count(session) }
- message: { text: { ref: Sample.Base.Contact/Counted }, args: [count] }
```

The server validates service references and expressions at startup. Events can also use services. See the sample's [layer registration](../../Tests/NotFramework.Sample.Model/ProductLayer.cs) and [service implementation](../../Tests/NotFramework.Sample.Model/ContactService.cs).

[Back to the wiki](Home.md)
