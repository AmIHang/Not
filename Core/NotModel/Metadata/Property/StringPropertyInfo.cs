using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Not.Core.Model.Metadata.Property
{
    /// <summary>Text property with an optional column length; 0 means unlimited.</summary>
    public interface IMaxLengthProperty
    {
        int MaxLength { get; }
    }

    public class StringPropertyInfo<BO> : PropertyInfo<BO, string>, IMaxLengthProperty
        where BO : BusinessObject
    {
        public int MaxLength { get; set; }
        public StringPropertyInfo(string propertyName) 
            : base(propertyName) { }
    }
}
