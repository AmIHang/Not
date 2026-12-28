namespace Not.Core.Model
{
    /// <summary>
    /// A class whose objects have a name. Model classes take it on with <c>interfaces: [Not.Core.Model.INamed]</c> (the
    /// System layer declares it), so that code can use the name whatever the class.
    /// </summary>
    public interface INamed
    {
        string Name { get; set; }
    }
}
