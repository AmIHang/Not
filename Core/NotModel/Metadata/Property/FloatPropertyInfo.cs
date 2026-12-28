namespace Not.Core.Model.Metadata.Property
{
    public class FloatPropertyInfo<BO> : PropertyInfo<BO, float>
        where BO : class
    {
        public FloatPropertyInfo(string propertyName)
            : base(propertyName) { }
    }
}
