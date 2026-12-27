using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Not.Core.Model.Metadata.Property
{
    public abstract class PropertyInfo
    {
        internal System.Reflection.PropertyInfo _propertyInfo { get; init; } = null!; // set by every derived constructor
        public string PropertyName { get =>  _propertyInfo.Name; }
        public bool IsRequired { get; set; }
        public Type PropertyType { get => _propertyInfo.PropertyType; }
        /// <summary>The class this metadata belongs to.</summary>
        public Type ClassType { get => _propertyInfo.ReflectedType!; }

        /// <summary>
        /// The stable identity of the property in the model, which a rename keeps (e.g. "2A0001:3"); the schema updates
        /// recognise its column by it. Null for metadata written by hand.
        /// </summary>
        public string? ModelId { get; init; }

        private string? _columnName = null;
        public string ColumnName
        {
            get => _columnName ?? (_columnName = PropertyName);
            set => _columnName = value;
        }

    }

    public abstract class PropertyInfo<BO, PV> : PropertyInfo
        where BO: BusinessObject
    {
        public PropertyInfo(string propertyName)
        {
            _propertyInfo = typeof(BO).GetProperty(propertyName)
                ?? throw new ArgumentException($"Property '{propertyName}' not found for {typeof(BO).FullName}");
        }
    }
}
