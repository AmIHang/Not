using Not.Core.Service;
using Sample.Base;

namespace Sample.Product;

/// <summary>What the Product layer brings along: its known objects, a lookup filter and a workflow step its UI names.</summary>
static partial class ProductLayer
{
    static partial void Register(NotLayerBuilder layer) => layer
        .Known(typeof(SampleKnown))
        .LookupFilter<Station>("WithRegion", stations => stations.Where(s => s.Region != null))
        .WorkflowStep("countContacts", c => c.Session.Query<Contact>().Count());
}
