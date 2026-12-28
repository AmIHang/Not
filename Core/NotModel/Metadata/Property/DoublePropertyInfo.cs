namespace Not.Core.Model.Metadata.Property
{
    public class DoublePropertyInfo<BO> : PropertyInfo<BO, double>
        where BO : class
    {
        public DoublePropertyInfo(string propertyName)
            : base(propertyName) { }
    }
}
