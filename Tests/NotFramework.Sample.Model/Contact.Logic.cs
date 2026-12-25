namespace Sample.Base;

public partial class Contact
{
    /// <summary>What the workflow "deactivate" does: the contact is not active any more and has no home station.</summary>
    public void Deactivate()
    {
        Active = false;
        HomeStation = null;
    }
}
