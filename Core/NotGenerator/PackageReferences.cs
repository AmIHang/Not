using System.Security;
using Not.Schema;

namespace Not.Generator;

/// <summary>
/// The package references of a project: one for every project it takes from a package (a reference without a path),
/// for NuGet to restore, in &lt;name&gt;.packages.props next to the project file, which the build imports. A project that
/// needs 1.2.3 refers to [1.2.3, 1.3.0): a later fix, never another feature version.
/// </summary>
public static class PackageReferences
{
    /// <summary>Writes the file anew when it does not fit the project file; true if it did so.</summary>
    public static bool Update(NotProjectDefinition project, string file)
    {
        var packages = project.References.Where(r => string.IsNullOrEmpty(r.Path)).ToList();
        if (packages.Count == 0 && !File.Exists(file))
            return false;
        var lines = packages.Select(r =>
        {
            if (r.Id == null || r.Version == null)
                throw new ModelDefinitionException($"Project '{project.Name}' takes '{r.Name}' from a package, which needs its id and version.");
            var version = NotVersion.Parse(r.Version, $"Project '{project.Name}', reference '{r.Name}'");
            return $"    <PackageReference Include=\"{r.Id}\" Version=\"[{version}, {version.Major}.{version.Feature + 1}.0)\" /> <!-- {SecurityElement.Escape(r.Name)} -->";
        });
        var text = $"""
            <Project>
              <!-- The projects {SecurityElement.Escape(project.Name)} takes from packages: the build writes this file from its project file; do not change it here. -->
              <ItemGroup>
            {string.Join("\n", lines)}
              </ItemGroup>
            </Project>

            """.Replace("\r\n", "\n");
        if (File.Exists(file) && File.ReadAllText(file).Replace("\r\n", "\n") == text)
            return false;
        File.WriteAllText(file, text);
        return true;
    }
}
