# NotFramework

A framework for modular business applications: the model and the UI are declared in YAML on the server, a generator
builds the .NET code from them, and a React client renders the UI. See `README.md` for how it works.

These are the rules for everyone who works on this repository, people and AI agents alike. (Projects built with the
framework get an `AGENTS.md` of their own from `Templates/`.)

## Pull requests

- Changes reach `main` only through a pull request. Never commit to `main` or push to it directly, however small the
  change is.
- Start a branch from the current `main`, commit there, push it and open a pull request against `main`.
- Keep a pull request to one topic. Its title follows the commit format below, its description says what changes and why.
- Every push to a `release/**` branch runs the release workflow, which publishes packages. Push there only when a
  release is explicitly asked for.

## Commits

- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org): `<type>: <summary>`, with an
  optional scope: `<type>(<scope>): <summary>`.
- Types: `feat`, `fix`, `docs`, `refactor`, `perf`, `test`, `build`, `ci`, `chore`, `revert`.
- The summary is in the imperative, starts in lower case and has no full stop at the end. The body, if there is one,
  says why.
- A breaking change has a `!` after the type or scope and a `BREAKING CHANGE:` footer that says what to do about it.
- No `Co-Authored-By` trailer for Claude or any other AI tool. This overrides the default of the tool.

```
feat(designer): edit a project's accent colour
fix: keep a column's data when its property is renamed
chore: update the client's dependencies
```

## Language

Documentation, commit messages, and pull request titles and descriptions are in English. Keep the README and wiki in English.

## Documentation

- Keep [README.md](README.md) and the [wiki](docs/wiki/Home.md) current. Update the relevant pages in the same pull request when a change affects documented behaviour, setup, commands, or examples.

## Layout

- `Core/`: the framework's libraries, the generator (`NotGenerator`) and its own layers (`Modules/`).
- `Client/`: the React client library `@not/ui`.
- `Designer/NotDesigner/`: the `not` tool (designer, `validate`, MCP server, `schemas`), its client in `ClientApp/`.
- `Templates/`: what new applications and modules start from.
- `Schemas/`: JSON schemas of the project files. They are generated, do not edit them by hand.
- `Samples/`, `Tests/`: the sample host, the sample model and the tests.

## Before opening a pull request

- Build and test from the root: `dotnet build`, then `dotnet test`.
- After a change in `Client/`: `npm run typecheck` there. After a change in `Designer/NotDesigner/ClientApp/`:
  `npm run build` there.
- After a change to the definitions in `Core/NotSchema`, write the schemas again and commit them:
  `dotnet run --project Designer/NotDesigner -- schemas`.
