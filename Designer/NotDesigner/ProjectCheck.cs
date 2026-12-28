using Not.Schema;

namespace Not.Designer;

/// <summary>What checking a project found: whether it holds, and what it is or what is wrong.</summary>
public sealed record CheckResult(bool Ok, string Project, string Message, IReadOnlyList<string> Layers);

/// <summary>
/// Checks a project as its build does (<c>not validate</c>, and the MCP server's validate): the project file, the
/// projects it builds on, and the merged model with every layer's UI, workflow, rule, event and known object files.
/// </summary>
public static class ProjectCheck
{
    public static CheckResult Check(string path)
    {
        string file;
        try
        {
            file = NotProjectLoader.FileIn(Path.GetFullPath(path));
        }
        catch (ModelDefinitionException e)
        {
            return new CheckResult(false, path, e.Message, []);
        }
        try
        {
            // Modules from packages as the last restore left them, as the designer reads them.
            var project = NotProjectLoader.Resolve(file, ModuleCatalog.Restored(file));
            var model = project.Merge();
            var own = project.Layers.Where(l => l.Own).Select(l => l.Name).ToList();
            var classes = model.Classes.Count(c => own.Contains(c.Layer));
            return new CheckResult(true, file,
                $"{project.Definition.Name} holds: {classes} class{(classes == 1 ? "" : "es")} in its own layer{(own.Count == 1 ? "" : "s")} {string.Join(", ", own)}, "
                + $"{project.Layers.Count} layer{(project.Layers.Count == 1 ? "" : "s")} in all.",
                [.. project.Layers.Select(l => l.Name)]);
        }
        catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException or UnauthorizedAccessException)
        {
            return new CheckResult(false, file, Describe(file, e), []);
        }
    }

    /// <summary>A YAML error names no file, only the position in it: the message says which of the project's own files it is.</summary>
    private static string Describe(string file, Exception e)
    {
        if (e is not YamlDotNet.Core.YamlException yaml)
            return e.Message;
        var where = $"line {yaml.Start.Line}, column {yaml.Start.Column}";
        var message = $"{yaml.Message}{(yaml.InnerException is { } inner && inner.Message != yaml.Message ? $": {inner.Message}" : "")}";
        return FailingFile(file) is { } failing ? $"{failing} ({where}): {message}" : $"{message} ({where})";
    }

    /// <summary>The project's own file that does not read, relative to the project; null when it is none of them.</summary>
    private static string? FailingFile(string file)
    {
        var folder = Path.GetDirectoryName(file)!;
        try
        {
            NotProjectDefinition definition;
            try
            {
                definition = NotProjectLoader.Parse(File.ReadAllText(file));
            }
            catch (YamlDotNet.Core.YamlException)
            {
                return Path.GetFileName(file);
            }
            foreach (var layer in definition.Layers)
                foreach (var (files, load) in new (List<string>, Action<string>)[]
                {
                    (layer.Model, f => LayerLoader.Load(f)), (layer.Ui, f => LayerLoader.LoadUi(f)), (layer.Workflows, f => LayerLoader.LoadWorkflows(f)),
                    (layer.Rules, f => LayerLoader.LoadRules(f)), (layer.Events, f => LayerLoader.LoadEvents(f)), (layer.Knowns, f => LayerLoader.LoadKnowns(f)),
                })
                    foreach (var relative in files)
                        try
                        {
                            load(Path.Combine(folder, relative));
                        }
                        catch (YamlDotNet.Core.YamlException)
                        {
                            return relative;
                        }
                        catch (Exception e) when (e is ModelDefinitionException or IOException)
                        {
                            // not this kind of problem
                        }
        }
        catch (Exception e) when (e is ModelDefinitionException or IOException)
        {
        }
        return null;
    }

    /// <summary><c>not validate [project]</c>: 0 when the project holds, 1 when not (the problem on stderr).</summary>
    public static int Run(string[] args)
    {
        if (args.Length > 1)
        {
            Console.Error.WriteLine("usage: not validate [project file or folder]");
            return 1;
        }
        var result = Check(args.FirstOrDefault() ?? Directory.GetCurrentDirectory());
        if (result.Ok)
        {
            Console.WriteLine(result.Message);
            return 0;
        }
        Console.Error.WriteLine($"{result.Project}: {result.Message}");
        return 1;
    }
}
