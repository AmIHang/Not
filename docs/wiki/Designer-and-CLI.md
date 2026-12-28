# Designer and CLI

The `not` command is distributed as the `NotFramework.Tool` .NET tool. It includes a local browser-based designer, validation, an MCP server, and JSON schema generation.

## Install or run from source

Download `not-tool-<version>.zip` from the project's [GitHub releases](https://github.com/AmIHang/Not/releases), extract it, and run `install.cmd` on Windows or `bash install.sh` on macOS and Linux. Install the .NET 10 SDK and Git first. Pull request and main-branch builds also produce a `not-tool-<version>` artifact in the [tool workflow](../../.github/workflows/tool.yml).

A checkout offers the same commands through `not.cmd` and `./not.sh`. The launchers build the tool before running it. The initial designer client build also needs Node.js and npm. The launchers send build output to stderr so the MCP transport can use stdout.

## Commands

| Command | Purpose |
| --- | --- |
| `not designer [project] [--port <port>] [--no-browser]` | Start the designer for a project file or directory |
| `not validate [project]` | Check model, UI, workflow, rule, event, and known object declarations as the build does |
| `not mcp` | Serve project operations over MCP using stdin and stdout |
| `not schemas [folder]` | Write editor schemas for project declarations |
| `not --help` | Show command usage |

Each designer invocation starts a local instance. The default port is 5190. If that port is in use, the designer selects a free port. Each browser tab can open a different project. The designer reloads files changed by editors or Git and flags external changes when there are unsaved edits.

The designer edits the project's own layers and those of modules it references [by path](Architecture-and-Projects.md#where-a-referenced-project-comes-from). Layers from packages and Git submodules are read only. With several editable layers, choose the one to edit in the toolbar of the UI and Logic tabs.

The Logic tab edits the workflows, rules, events, and [known objects](Module-Services.md#known-objects) of each class.

New projects include MCP configuration and VS Code schema associations. See the [templates](../../Templates/README.md) for the generated files.

[Back to the wiki](Home.md)
