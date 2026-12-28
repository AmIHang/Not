using System.Text;
using NuGet.Frameworks;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Versioning;
using Not.Schema;

namespace Not.Generator;

/// <summary>
/// Writes a Not project as a NuGet package of type NotModule, so other projects can build on it from a package
/// source. Its id is the project's id, its title the project's name. It holds, under not/, the project's own layer files
/// (model, UI, workflows, rules, events, known objects, settings, code) and a project file that refers to the projects it builds on by id and
/// version only; buildTransitive/&lt;id&gt;.props hands that file to the build of every project that uses the package
/// (a NotModule item). The projects it builds on become package dependencies: [1.2.3, 1.3.0) for one that needs 1.2.3,
/// so NuGet takes a later fix but never another feature version.
/// </summary>
public static class NotPackager
{
    public const string PackageType = "NotModule";
    public const string Folder = "not";

    /// <summary>
    /// Packs the project into <paramref name="output"/> and gives the package's path. <paramref name="packages"/>: the
    /// projects of restored packages, as a build gets them; <paramref name="fromPackages"/>: as a release build reads them.
    /// </summary>
    public static string Pack(string projectFile, string output, IEnumerable<string>? packages = null, bool fromPackages = false)
    {
        var project = NotProjectLoader.Resolve(projectFile, packages, fromPackages);   // fails as a build of it would
        var definition = project.Definition;
        Require(definition.Id is not null, $"Project '{definition.Name}' has no id; a package is known by it.");
        Require(NotVersion.TryParse(definition.Version, out _), $"Project '{definition.Name}' has no version (major.feature.fix); a package needs one.");
        var root = Path.GetDirectoryName(project.Path)!;

        var builder = new PackageBuilder
        {
            Id = definition.Id!.Value.ToString(),
            Version = NuGetVersion.Parse(definition.Version!),
            Title = definition.Name,
            Description = !string.IsNullOrWhiteSpace(definition.Description) ? definition.Description : $"The Not {definition.Kind} {definition.Name}: its layers, for projects that build on it.",
        };
        builder.Authors.Add(definition.Name);
        builder.PackageTypes.Add(new PackageType(PackageType, new Version(1, 0)));

        string Add(string file)
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            Require(!relative.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(relative),
                $"Project '{definition.Name}': '{file}' is outside the project's folder, so its package cannot hold it.");
            builder.Files.Add(new PhysicalPackageFile { SourcePath = file, TargetPath = $"{Folder}/{relative}" });
            return relative;
        }
        var packaged = new NotProjectDefinition { Id = definition.Id, Name = definition.Name, Kind = definition.Kind, Version = definition.Version, Description = definition.Description, Languages = definition.Languages };
        foreach (var layer in project.Layers.Where(l => l.Own))
            packaged.Layers.Add(new NotProjectLayer
            {
                Model = [.. layer.Files.Model.Select(Add)], Ui = [.. layer.Files.Ui.Select(Add)], Workflows = [.. layer.Files.Workflows.Select(Add)],
                Rules = [.. layer.Files.Rules.Select(Add)], Events = [.. layer.Files.Events.Select(Add)], Knowns = [.. layer.Files.Knowns.Select(Add)], Settings = [.. layer.Files.Settings.Select(Add)], Sheets = [.. layer.Files.Sheets.Select(Add)], Code = [.. layer.Files.Code.Select(Add)],
            });

        var dependencies = new List<PackageDependency>();
        foreach (var reference in definition.References)
        {
            var file = project.Projects.Values.First(f => Matches(f, reference));
            var referenced = NotProjectLoader.Parse(File.ReadAllText(file));
            Require(referenced.Id is not null, $"Project '{definition.Name}' builds on '{referenced.Name}', which has no id; a package refers to it by its id.");
            var lowest = reference.Version ?? referenced.Version
                ?? throw new ModelDefinitionException($"Project '{definition.Name}' builds on '{referenced.Name}', which has no version; a package needs the one it builds on.");
            var version = NotVersion.Parse(lowest, $"Project '{definition.Name}', reference '{referenced.Name}'");
            packaged.References.Add(new NotProjectReference { Id = referenced.Id, Name = referenced.Name, Version = version.ToString() });
            dependencies.Add(new PackageDependency(referenced.Id!.Value.ToString(),
                new VersionRange(new NuGetVersion(version.ToString()), true, new NuGetVersion(version.Major, version.Feature + 1, 0), false)));
        }
        builder.DependencyGroups.Add(new PackageDependencyGroup(NuGetFramework.AnyFramework, dependencies));

        var name = definition.Name.ToLowerInvariant() + NotProjectLoader.Extension;
        builder.Files.Add(Text($"{Folder}/{name}", NotProjectLoader.Write(packaged)));
        var props = $"""
            <Project>
              <!-- The project of the Not package {definition.Name} {definition.Version}: the build of a project that uses it reads its layers. -->
              <ItemGroup>
                <NotModule Include="$(MSBuildThisFileDirectory)..\{Folder}\{name}" />
              </ItemGroup>
            </Project>
            """;
        builder.Files.Add(Text($"buildTransitive/{builder.Id}.props", props));
        builder.Files.Add(Text($"build/{builder.Id}.props", $"""<Project><Import Project="..\buildTransitive\{builder.Id}.props" /></Project>"""));

        Directory.CreateDirectory(output);
        var package = Path.Combine(output, $"{builder.Id}.{builder.Version.ToNormalizedString()}.nupkg");
        using (var stream = File.Create(package))
            builder.Save(stream);
        return package;
    }

    /// <summary>Whether the project file is the project a reference means: by id, else by name.</summary>
    private static bool Matches(string file, NotProjectReference reference)
    {
        var project = NotProjectLoader.Parse(File.ReadAllText(file));
        return reference.Id != null ? project.Id == reference.Id : project.Name == reference.Name;
    }

    private static PhysicalPackageFile Text(string target, string text)
        => new(new MemoryStream(Encoding.UTF8.GetBytes(text))) { TargetPath = target };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ModelDefinitionException(message);
    }
}
