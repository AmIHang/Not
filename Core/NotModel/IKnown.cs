namespace Not.Core.Model
{
    /// <summary>
    /// A class whose objects can be known objects: ones the application relies on, found by a key (by default
    /// their ShortName) and created when the server starts if they are missing (Known&lt;T&gt; of NotCore). Model
    /// classes take it on with <c>interfaces: [Not.Core.Model.IKnown]</c> (the System layer declares it).
    /// </summary>
    public interface IKnown;
}
