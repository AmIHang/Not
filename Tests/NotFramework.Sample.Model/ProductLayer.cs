using Not.Core.Service;

namespace Sample.Product;

/// <summary>What the Product layer brings along: a lookup filter and the service its workflows call. Its known objects are in product.knowns.yaml.</summary>
static partial class ProductLayer
{
    static partial void Register(NotLayerBuilder layer) => layer
        .LookupFilter<Station>("WithRegion", stations => stations.Where(s => s.Region != null))
        .Service<ContactService>();
}
