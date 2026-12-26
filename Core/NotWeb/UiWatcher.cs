using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Not.Core.Persistence;
using Not.Schema;

namespace Not.Web;

/// <summary>
/// While developing (a watched <see cref="UiSource"/>): reads the UI again shortly after one of its files changed, checked
/// like a reload through the endpoint; if the files do not check, the UI stays as it was and the log says why.
/// </summary>
internal sealed class UiWatcher(UiRepository ui, ISessionFactory sessions, ILogger<UiWatcher> log) : IHostedService, IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Lock _lock = new();
    private Timer? _timer;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // A save often writes several files: one reload a moment after the last change.
        _timer = new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
        Watch();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Watches the folders of the UI's files (they may be others after a reload).</summary>
    private void Watch()
    {
        lock (_lock)
        {
            foreach (var w in _watchers)
                w.Dispose();
            _watchers.Clear();
            var files = ui.Source.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in files.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
            {
                var watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
                void Changed(object _, FileSystemEventArgs e)
                {
                    if (files.Contains(e.FullPath) || e.FullPath.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || e.FullPath.EndsWith(".notproject", StringComparison.OrdinalIgnoreCase))
                        _timer?.Change(300, Timeout.Infinite);
                }
                watcher.Changed += Changed;
                watcher.Created += Changed;
                watcher.Renamed += Changed;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
        }
    }

    private void Reload()
    {
        try
        {
            using var session = sessions.Create();
            ui.Source.Reload(next => NotUi.Check(next, new ModelAccess(session), ui));
            log.LogInformation("The UI was read again from its files.");
            Watch();
        }
        catch (Exception e) when (e is ModelDefinitionException or YamlDotNet.Core.YamlException or IOException or InvalidOperationException)
        {
            log.LogWarning("The UI was not read again, it stays as it was: {Message}", e.Message);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            foreach (var w in _watchers)
                w.Dispose();
            _watchers.Clear();
        }
    }
}
