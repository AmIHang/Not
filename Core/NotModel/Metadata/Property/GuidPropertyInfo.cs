namespace Not.Core.Model.Metadata.Property
{
    public class GuidPropertyInfo<BO> : PropertyInfo<BO, Guid>
        where BO : class
    {
        public GuidPropertyInfo(string propertyName)
            : base(propertyName) { }
    }
}
