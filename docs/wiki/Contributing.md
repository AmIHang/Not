# Contributing

See the [repository rules](../../AGENTS.md) for branch, commit, and pull request conventions.

Run the framework build and tests from the repository root before opening a pull request.

```sh
dotnet build
dotnet test
```

After changes in `Client/`, run `npm run typecheck` there. After changes in `Designer/NotDesigner/ClientApp/`, run `npm run build` there. Install npm dependencies in the corresponding directory first if needed.

If you change definitions in `Core/NotSchema`, regenerate the checked-in schemas from the root and include the generated files in the same pull request.

```sh
dotnet run --project Designer/NotDesigner -- schemas
```

To run the designer during framework development, use `dotnet run --project Designer/NotDesigner`. For designer frontend work, use the `build` or `dev` npm script from its `ClientApp` directory.

Update the [README](../../README.md) and relevant wiki pages in the same pull request when a change affects documented behaviour, commands, setup, or examples.

[Back to the wiki](Home.md)
