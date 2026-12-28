namespace Not.Core.Model
{
    /// <summary>
    /// A view model (<c>viewModels:</c> of a layer): what a dialog of a workflow edits that is no entity. It has no table
    /// and no session saves it; it may refer to entities, an entity never refers to it. The generator writes these classes.
    /// </summary>
    public interface IViewModel;
}
