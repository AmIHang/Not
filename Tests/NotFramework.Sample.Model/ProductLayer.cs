using Not.Core.Service;

namespace Sample.Product;

/// <summary>What the Product layer brings along: its known objects, a lookup filter and the service its workflows call.</summary>
static partial class ProductLayer
{
    static partial void Register(NotLayerBuilder layer) => layer
        .Known(typeof(SampleKnown))
        .LookupFilter<Station>("WithRegion", stations => stations.Where(s => s.Region != null))
        .Service<ContactService>();
}
