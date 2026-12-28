using Not.Core.Persistence;
using Sample.Base;

namespace Sample.Product;

public partial class ResidentsMove
{
    /// <summary>
    /// For the station of a contact: <c>ResidentsMove(context)</c> in a workflow. In code, as it sets what the YAML files do
    /// not declare; the other constructors are in product.yaml.
    /// </summary>
    public ResidentsMove(Contact startedFor)
    {
        StartedFor = startedFor;
        From = startedFor.HomeStation;
    }

    /// <summary>Not declared in the YAML files, so no form shows it; the code can use it, also after the dialog.</summary>
    public Contact? StartedFor { get; }

    private IEnumerable<Contact> Affected => From?.Residents.Where(c => !OnlyActive || c.Active == true) ?? [];

    /// <summary>How many contacts the move would affect: the form shows it (custom feature Residents).</summary>
    public int Count() => Affected.Count();

    /// <summary>What the workflow "moveResidents" does; it saves the contacts afterwards.</summary>
    public int Apply(ISession session)
    {
        var contacts = Affected.ToList();
        foreach (var contact in contacts)
            contact.HomeStation = To;
        return contacts.Count;
    }
}
