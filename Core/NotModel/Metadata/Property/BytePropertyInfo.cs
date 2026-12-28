namespace Not.Core.Model.Metadata.Property
{
    public class BytePropertyInfo<BO> : PropertyInfo<BO, byte>
        where BO : class
    {
        public BytePropertyInfo(string propertyName)
            : base(propertyName) { }
    }
}
