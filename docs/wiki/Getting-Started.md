# Getting started

## Run the sample application

Install Git, the .NET 10 SDK, and Node.js with npm. Clone the repository and run the following from its root.

```sh
cd Samples/NotFramework.Sample.Web/ClientApp
npm install
npm run build
cd ..
dotnet run --urls http://localhost:5180
```

The client build writes into the host's `wwwroot`. Open [the sample](http://localhost:5180) and sign in with `admin` / `admin` or `anna` / `anna`. The latter account has the dispatcher role. The host stores sample data in `sample.db` in its content root and serves the UI API under `/ui`.

## Open the sample in the designer

From the repository root, run either command for your platform.

```powershell
.\not.cmd designer Tests/NotFramework.Sample.Model/sample.notproject
```

```sh
./not.sh designer Tests/NotFramework.Sample.Model/sample.notproject
```

The sample's [project file](../../Tests/NotFramework.Sample.Model/sample.notproject) references the framework project and declares two local layers, Base and Product. The [Product model](../../Tests/NotFramework.Sample.Model/product.yaml) extends Contact and adds Station and Region. The [Product UI](../../Tests/NotFramework.Sample.Model/product.ui.yaml) configures how those entities appear.

## Iterate on the UI

Run the following from `Samples/NotFramework.Sample.Web` to serve the UI from the declaration files.

```sh
dotnet run --urls http://localhost:5180 -- --ui-files
```

After editing a UI declaration, send `POST /ui/reload` to the host and refresh the browser. Model changes still require a build and may require a [database update](Database-Updates.md).

For React development, leave the host running and start `npm run dev` in the sample's `ClientApp` directory. Vite proxies `/ui` and sign-in callbacks to port 5180. Use the URL printed by Vite.

[Back to the wiki](Home.md)
