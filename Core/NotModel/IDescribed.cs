namespace Not.Core.Model
{
    /// <summary>
    /// A class whose objects have a description. Model classes take it on with
    /// <c>interfaces: [Not.Core.Model.IDescribed]</c> (the System layer declares it).
    /// </summary>
    public interface IDescribed
    {
        string? Description { get; set; }
    }
}
