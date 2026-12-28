using Not.Designer;

// The not tool: the designer (a web app on this machine), checking a project, a server for AI agents (MCP) and the
// JSON schemas of the project files. Without a command it starts the designer, as dotnet run does while developing.
return args switch
{
    ["designer", .. var rest] => await DesignerHost.RunAsync(rest),
    ["validate", .. var rest] => ProjectCheck.Run(rest),
    ["mcp", .. var rest] => await NotMcp.RunAsync(rest),
    ["schemas", .. var rest] => SchemaFiles.Run(rest),
    ["help" or "--help" or "-h" or "-?", ..] => ShowHelp(),
    ["--version"] => ShowVersion(),
    _ => await DesignerHost.RunAsync(args),
};

static int ShowHelp()
{
    Console.WriteLine($"""
        not {Framework.Version}: the tool of NotFramework.

        not designer [project] [--port <port>] [--no-browser]
            Starts the designer and opens it in the browser, with the project (its file or folder) if one is given.
            Each run is a designer of its own: on port {DesignerHost.DefaultPort}, or on a free port when that one is taken.
            A designer shows several projects at once, one per browser tab.
        not validate [project]
            Checks a project (default: the one in this folder) as its build does: the model, its UI, workflows, rules, events and known objects.
        not mcp
            A server for AI agents (Model Context Protocol, over stdin and stdout): reading, checking and changing projects.
        not schemas [folder]
            Writes the JSON schemas of the project files (default: into the framework's Schemas, else ./Schemas), for editors and AI agents.
        """);
    return 0;
}

static int ShowVersion()
{
    Console.WriteLine(Framework.Version);
    return 0;
}
