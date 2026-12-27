using System.Text.Json;

namespace Not.Designer;

/// <summary>A project opened before, as the start page lists it: its file, name, version and kind.</summary>
public sealed record RecentProject(string Path, string Name, string? Version = null, string? Kind = null);

/// <summary>
/// The projects a user opened last, newest first, in a file of the user's (not in the browser, which keeps a list per
/// address: every designer on another port would have its own). Designers running at the same time share it, so each
/// change reads and writes the file under a lock.
/// </summary>
public sealed class RecentProjects(string file)
{
    public const int Max = 10;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly StringComparer Paths = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The user's list, e.g. %APPDATA%\Not\designer\recent.json or ~/.config/Not/designer/recent.json.</summary>
    public static RecentProjects ForUser()
        => new(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
            "Not", "designer", "recent.json"));

    public IReadOnlyList<RecentProject> List() => Change(list => list);

    /// <summary>Puts the project first (once).</summary>
    public IReadOnlyList<RecentProject> Add(RecentProject project)
        => Change(list => [project, .. list.Where(p => !Paths.Equals(p.Path, project.Path)).Take(Max - 1)]);

    public IReadOnlyList<RecentProject> Remove(string path) => Change(list => [.. list.Where(p => !Paths.Equals(p.Path, path))]);

    private List<RecentProject> Change(Func<List<RecentProject>, List<RecentProject>> change)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        for (var attempt = 0; ; attempt++)
            try
            {
                using var stream = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                List<RecentProject> list;
                try
                {
                    list = stream.Length == 0 ? [] : JsonSerializer.Deserialize<List<RecentProject>>(stream, Json) ?? [];
                }
                catch (JsonException)
                {
                    list = [];   // a broken list starts again
                }
                var changed = change(list);
                if (!ReferenceEquals(changed, list))
                {
                    stream.SetLength(0);
                    JsonSerializer.Serialize(stream, changed, Json);
                }
                return changed;
            }
            catch (IOException) when (attempt < 40)
            {
                Thread.Sleep(50);   // another designer has it right now
            }
    }
}
