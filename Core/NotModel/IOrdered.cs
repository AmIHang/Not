namespace Not.Core.Model
{
    /// <summary>
    /// A class whose objects have an order of their own. Model classes take it on with
    /// <c>interfaces: [Not.Core.Model.IOrdered]</c> (the System layer declares it). A new object without a position gets the
    /// one after the last of its class when it is saved; lists and lookups that name no order show the objects by position.
    /// </summary>
    public interface IOrdered
    {
        /// <summary>Need not be without gaps, nor unique: objects of the same position follow by OID. Null: after all others.</summary>
        int? Position { get; set; }
    }
}
