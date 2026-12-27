using Not.Core.Persistence;
using Not.Core.Service;
using Sample.Base;

namespace Sample.Product;

/// <summary>Logic about contacts that the sample's workflows call (service step): here, how many there are.</summary>
public class ContactService : ModuleService<ContactService>
{
    /// <summary>A setting: whether only active contacts count.</summary>
    public bool OnlyActive { get; set; }

    public int Count(ISession session)
        => (OnlyActive ? session.Query<Contact>().Where(c => c.Active == true) : session.Query<Contact>()).Count();
}
