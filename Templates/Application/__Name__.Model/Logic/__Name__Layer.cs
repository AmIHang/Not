using Not.Core.Service;

namespace __Namespace__;

/// <summary>
/// What the __Name__ layer brings along: its module services, known objects, lookup filters and workflow steps.
/// Every project built on the layer has them, as registered here.
/// </summary>
static partial class __Name__Layer
{
    static partial void Register(NotLayerBuilder layer)
    {
        // e.g. layer.Known(typeof(__Name__Known)).Service<ImportService>(s => s.Folder = "import");
    }
}
