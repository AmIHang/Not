# Project templates

What the designer creates a new project from, with placeholders such as `__Name__` (see `ProjectScaffolder` in the
designer):

- `Application`: a project that is hosted, with a model and a web host with its client.
- `Android`: the Android app of an application, which the designer adds to its web project and removes again (see
  `AndroidApp` in the designer). JSON files in it hold only the entries the project's own files get.
- `Module`: layers that other projects build on, never hosted; its model project only builds them to check them.

They belong to the framework version, so a project made for a release gets that release's templates, whichever
designer creates it.

Every project also gets what editors and AI agents need: `AGENTS.md` (with `CLAUDE.md` pointing to it) on how its
files work, `.mcp.json` and `.vscode/mcp.json` for the MCP server of the `not` tool (`not mcp`), and
`.vscode/settings.json`, which checks the YAML files with the framework's JSON schemas (`Schemas`, `__Not__` is the
framework's folder).
