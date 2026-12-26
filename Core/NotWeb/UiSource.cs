using Not.Schema;

namespace Not.Web;

/// <summary>
/// Where the server gets the merged UI declaration from: the JSON compiled into the model assembly, or the
/// layer files, which can be reloaded at runtime so UI changes show without a restart.
/// </summary>
public sealed class UiSource
{
    private readonly Func<UiDefinition> _load;
    private volatile Snapshot _current;

    private UiSource(Func<UiDefinition> load, bool canReload)
    {
        _load = load;
        CanReload = canReload;
        _current = new Snapshot(load());
    }

    /// <summary>The UI generated into the model assembly, e.g. ProductUi.Json. Cannot be reloaded.</summary>
    public static UiSource FromJson(string json) => new(() => UiJson.Read(json), canReload: false);

    /// <summary>
    /// The UI merged from <paramref name="uiFiles"/>, then <paramref name="workflowFiles"/>, <paramref name="ruleFiles"/> and <paramref name="eventFiles"/> in their order (each
    /// overlays the ones before it), checked against the model of <paramref name="topLayer"/> and every layer below it.
    /// Reloading reads all files again.
    /// </summary>
    public static UiSource FromFiles(string topLayer, IEnumerable<string> layerFiles, IEnumerable<string> uiFiles,
        IEnumerable<string>? workflowFiles = null, IEnumerable<string>? ruleFiles = null, IEnumerable<string>? eventFiles = null)
    {
        var (layers, ui, workflows, rules, events) = (layerFiles.ToArray(), uiFiles.ToArray(), (workflowFiles ?? []).ToArray(),
            (ruleFiles ?? []).ToArray(), (eventFiles ?? []).ToArray());
        return new(() => ModelMerger.Merge(layers.Select(LayerLoader.Load), topLayer,
            ui.Select(LayerLoader.LoadUi).Concat(workflows.Select(LayerLoader.LoadWorkflows)).Concat(rules.Select(LayerLoader.LoadRules))
                .Concat(events.Select(LayerLoader.LoadEvents))).Ui, canReload: true);
    }

    /// <summary>The UI of a project file (.notproject) and the projects it refers to; reloading reads the project again.</summary>
    public static UiSource FromProject(string projectFile) => new(() => NotProjectLoader.Resolve(projectFile).Merge().Ui, canReload: true);

    public bool CanReload { get; }

    public UiDefinition Definition => _current.Definition;

    internal Snapshot Current => _current;

    /// <summary>
    /// Loads the UI again and switches to it once <paramref name="check"/> accepted it; on any error the current UI stays.
    /// </summary>
    public void Reload(Action<UiDefinition>? check = null)
    {
        if (!CanReload)
            throw new InvalidOperationException("This UI source cannot be reloaded.");
        var next = _load();
        check?.Invoke(next);
        _current = new Snapshot(next);
    }

    internal sealed class Snapshot(UiDefinition definition)
    {
        public UiDefinition Definition { get; } = definition;
        public IReadOnlyDictionary<string, UiEntityDefinition> ByFullName { get; } = definition.AllEntities().ToDictionary(e => e.FullName);
    }
}
