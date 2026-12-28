# NotFramework

NotFramework is a .NET and React framework for modular business applications. Define business entities and user interfaces in YAML, build the model with the .NET generator, and let the React client render the application from the UI model served by the host.

- **Layered applications.** Compose a product from reusable modules. Higher layers can extend entities, refine forms and lists, and configure services.
- **Model-driven UI.** Declare navigation, forms, lists, and lookups. The React client renders them and supports custom controls where an application needs them.
- **Server-side behaviour.** Implement business logic in C# and use workflows, rules, and events to connect it to the application.
- **Local development tools.** Use the browser-based designer to edit projects, validate declarations from the command line, and expose project tools to AI agents over MCP.

## Run the sample

Install the .NET 10 SDK and Node.js with npm. The tool build in CI uses Node.js 22.

From the repository root, build the sample client and start the host.

```sh
cd Samples/NotFramework.Sample.Web/ClientApp
npm install
npm run build
cd ..
dotnet run --urls http://localhost:5180
```

Open [the sample application](http://localhost:5180). Sign in with the local demo account `admin` / `admin`, or use `anna` / `anna` to see the dispatcher role. The host creates and populates a local SQLite database. These credentials are for the sample.

## Explore the project

Start with the [wiki](docs/wiki/Home.md) for a hands-on tour and guides to application development.

| I want to… | Start here |
| --- | --- |
| Run the sample with live UI edits | [Getting started](docs/wiki/Getting-Started.md) |
| Understand models, layers, and the runtime | [Architecture and projects](docs/wiki/Architecture-and-Projects.md) |
| Install the designer or validate a project | [Designer and CLI](docs/wiki/Designer-and-CLI.md) |
| Configure forms, workflows, or languages | [UI and behaviour](docs/wiki/UI-and-Behaviour.md) |
| Install an application on a phone or change its icon | [Installable app](docs/wiki/Installable-App.md) |
| Update a database after changing the model | [Database updates](docs/wiki/Database-Updates.md) |
| Register services and shared objects | [Module services](docs/wiki/Module-Services.md) |
| Add an Android app to an application | [Android app](docs/wiki/Android-App.md) |
| Build, test, or contribute | [Contributing](docs/wiki/Contributing.md) |

## Repository layout

| Directory | Contents |
| --- | --- |
| [Core](Core) | Model, persistence, generator, web endpoints, and built-in layers |
| [Client](Client) | The reusable React client, [`@not/ui`](Client/README.md) |
| [Designer/NotDesigner](Designer/NotDesigner) | The `not` command and the browser-based designer |
| [Templates](Templates) | Scaffolding for applications and reusable modules |
| [Schemas](Schemas) | Generated JSON schemas for project declarations |
| [Samples](Samples) and [Tests](Tests) | Sample host, sample model, and framework tests |
