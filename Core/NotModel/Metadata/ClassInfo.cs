using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Not.Core.Model.Metadata.Property;

namespace Not.Core.Model.Metadata
{
    public abstract class ClassInfo
    {
        public abstract int CID { get; }

        public abstract string TableMappingStrategy { get; }

        public readonly Type Type;
        public readonly string ClassName;
        private readonly string _tableName;
        public virtual string TableName {
            get => _tableName;
        }

        private Type? _rootType = null;
        public Type RootType
        {
            get
            {
                if (_rootType == null)
                {
                    _rootType = Type;
                    while (_rootType!.BaseType != typeof(BusinessObject))
                        _rootType = _rootType.BaseType;
                }
                return _rootType;
            }
        }

        private ClassInfo? _rootClassInfo = null;
        public ClassInfo RootClassInfo
        {
            get
            {
                if (_rootClassInfo == null)
                {
                    _rootClassInfo = ClassInfoOf(RootType);
                }
                return _rootClassInfo;
            }
        }

        private Type? _baseType = null;
        public Type BaseType
        {
            get
            {
                if (_baseType == null)
                {
                    _baseType = Type;
                    if(_baseType!.BaseType != typeof(BusinessObject))
                        _baseType = _baseType.BaseType;
                }
                return _baseType!;
            }
        }

        private ClassInfo? _baseClassInfo = null;
        public ClassInfo BaseClassInfo
        {
            get
            {
                if(_baseClassInfo == null)
                {
                    _baseClassInfo = ClassInfoOf(BaseType);
                }
                return _baseClassInfo;
            }
        }

        private bool? _isDerivation = null;
        public bool IsDerivation
        {
            get
            {
                if(!_isDerivation.HasValue)
                    _isDerivation = Type.BaseType != typeof(BusinessObject);
                return _isDerivation.Value;
            }
        }

        private IReadOnlyList<Property.PropertyInfo>? _properties;
        public IReadOnlyList<Property.PropertyInfo> Properties
        {
            get
            {
                if (_properties == null)
                {
                    _properties = PropertiesOf(Type);
                }
                return _properties;
            }
        }

        /// <summary>The property metadata a generated class declares itself, in its order (also of a <see cref="IViewModel"/>).</summary>
        public static IReadOnlyList<Property.PropertyInfo> PropertiesOf(Type type)
            => type.GetFields().Where(x => x.IsStatic && x.DeclaringType == type).Select(x => x.GetValue(null)).OfType<Property.PropertyInfo>().ToList();

        private static ClassInfo ClassInfoOf(Type type)
            => type.GetField("ClassInfo", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)?.GetValue(null) as ClassInfo
               ?? throw new InvalidOperationException($"'{type.FullName}' has no public static ClassInfo field.");

        public Property.PropertyInfo? GetProperty(string name)
            => Properties.FirstOrDefault(p => p.PropertyName == name);

        protected ClassInfo(Type type)
        {
            if(type is null)
                throw new ArgumentNullException(nameof(type));

            if(!type.IsAssignableTo(typeof(BusinessObject)))
                throw new ArgumentException($"Type must be derived of {typeof(BusinessObject).FullName}");

            ClassName = type.Name;
            _tableName = type.Name;
            Type = type;

            var ns = type.Namespace;
            if(!string.IsNullOrEmpty(ns))
            {
                var split = ns.LastIndexOf(".");
                if(split > 0)
                    _tableName = ns.Substring(split+1) + _tableName;
            }
        }
    }

    public abstract class ClassInfo<BO> : ClassInfo
        where BO: BusinessObject
    {
        protected ClassInfo()
            : base(typeof(BO))
        {

        }
    }
}
