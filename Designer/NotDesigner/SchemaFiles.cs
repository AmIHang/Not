using Not.Schema;

namespace Not.Designer;

/// <summary>
/// <c>not schemas [folder]</c>: writes the JSON schemas of the project files (see <see cref="NotJsonSchema"/>), e.g. the
/// framework's Schemas folder, which projects map their files to (.vscode/settings.json of the templates).
/// </summary>
public static class SchemaFiles
{
    public const string Folder = "Schemas";

    public static string FileName(ProjectFileKind kind) => $"{kind.Name}.schema.json";

    public static int Run(string[] args)
    {
        if (args.Length > 1)
        {
            Console.Error.WriteLine("usage: not schemas [folder]");
            return 1;
        }
        // Default: the framework's own Schemas while it runs from the framework (dotnet run starts in the project's folder), else ./Schemas.
        var folder = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(Framework.Root() ?? Directory.GetCurrentDirectory(), Folder));
        Directory.CreateDirectory(folder);
        foreach (var kind in NotJsonSchema.Kinds)
        {
            var file = Path.Combine(folder, FileName(kind));
            var text = NotJsonSchema.Write(kind);
            if (!File.Exists(file) || File.ReadAllText(file) != text)
            {
                File.WriteAllText(file, text);
                Console.WriteLine($"+ {file}");
            }
        }
        return 0;
    }
}
