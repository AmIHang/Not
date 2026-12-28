namespace Not.Core.Model.Metadata.Property
{
    public class CharPropertyInfo<BO> : PropertyInfo<BO, char>
        where BO : class
    {
        public CharPropertyInfo(string propertyName)
            : base(propertyName) { }
    }
}
