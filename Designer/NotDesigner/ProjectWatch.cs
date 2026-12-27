using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Not.Schema;

namespace Not.Designer;

/// <summary>
/// Changes of a project's files while the designer shows it: by an editor, an AI agent, git or another designer. The
/// designer loads them again, or, with unsaved changes of its own, says so (its save would fail: the files' version changed).
/// </summary>
public static class ProjectWatch
{
    /// <summary>What a project is made of: its file, the .user file and the YAML files of its layers.</summary>
    private static readonly string[] Patterns = ["*" + NotProjectLoader.Extension, "*" + NotProjectLoader.Extension + ".user", "*.yaml"];

    /// <summary>
    /// The folders to watch: those of the project and of the projects it builds on from a folder (packages do not change),
    /// none inside another. A project that does not load is watched in its own folder, so fixing it shows.
    /// </summary>
    public static IReadOnlyList<string> Folders(string path)
    {
        var file = NotProjectLoader.FileIn(path);
        IEnumerable<string> files;
        try
        {
            files = NotProjectLoader.Resolve(file, ModuleCatalog.Restored(file)).Projects.Values;
        }
        catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException)
        {
            files = [file];
        }
        var folders = files.Select(f => Path.GetDirectoryName(Path.GetFullPath(f))! + Path.DirectorySeparatorChar).Distinct().Order().ToList();
        return [.. folders.Where(f => !folders.Any(o => o != f && f.StartsWith(o, StringComparison.OrdinalIgnoreCase))).Select(f => f.TrimEnd(Path.DirectorySeparatorChar))];
    }

    /// <summary>One item per change, once the files have been quiet for <paramref name="quiet"/> (a save writes several): the files changed.</summary>
    public static async IAsyncEnumerable<string> ChangesAsync(IReadOnlyList<string> folders, [EnumeratorCancellation] CancellationToken cancel,
        TimeSpan? quiet = null)
    {
        var changes = Channel.CreateUnbounded<string>();
        var watchers = new List<FileSystemWatcher>();
        try
        {
            foreach (var folder in folders)
                try
                {
                    var watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
                    foreach (var pattern in Patterns)
                        watcher.Filters.Add(pattern);
                    watcher.Changed += (_, e) => changes.Writer.TryWrite(e.FullPath);
                    watcher.Created += (_, e) => changes.Writer.TryWrite(e.FullPath);
                    watcher.Deleted += (_, e) => changes.Writer.TryWrite(e.FullPath);
                    watcher.Renamed += (_, e) => changes.Writer.TryWrite(e.FullPath);
                    watcher.Error += (_, _) => changes.Writer.TryWrite(folder);   // missed some: something changed
                    watcher.EnableRaisingEvents = true;
                    watchers.Add(watcher);
                }
                catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
                {
                    // e.g. too many folders for the system's watches: that folder's changes show only on loading again
                }

            while (true)
            {
                bool more;
                try
                {
                    more = await changes.Reader.WaitToReadAsync(cancel);
                    await Task.Delay(quiet ?? TimeSpan.FromMilliseconds(300), cancel);
                }
                catch (OperationCanceledException)
                {
                    more = false;
                }
                if (!more)
                    yield break;
                var changed = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                while (changes.Reader.TryRead(out var path))
                    changed.Add(path);
                yield return string.Join('\n', changed);
            }
        }
        finally
        {
            foreach (var watcher in watchers)
                watcher.Dispose();
        }
    }
}
