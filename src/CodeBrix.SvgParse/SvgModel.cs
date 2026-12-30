using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using CodeBrix.SvgParse.Helpers;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>Gets or sets the ElementFactoryAttribute.</summary>
/// <summary>Represents the <see cref="ElementFactoryAttribute"/> class.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class ElementFactoryAttribute : Attribute
{
}

internal enum DescriptorType
{
    Property,
    Event
}

internal interface ISvgPropertyDescriptor
{
    DescriptorType DescriptorType { get; }
    string AttributeName { get; }
    string AttributeNamespace { get; }
    TypeConverter Converter { get; }
    Type Type { get; }
    object GetValue(object component);
    void SetValue(object component, ITypeDescriptorContext context, CultureInfo culture, object value);
    // CodeBrix addition: the conversion SetValue does, on its own; throws when the value is not valid.
    object ConvertValue(ITypeDescriptorContext context, CultureInfo culture, object value);
    // CodeBrix addition: assigns an already-typed value through the property setter, bypassing the converter.
    void SetTypedValue(object component, object value);
}

internal class SvgPropertyDescriptor<T, TU> : ISvgPropertyDescriptor
{
    public DescriptorType DescriptorType { get; }
    public string AttributeName { get; }
    public string AttributeNamespace { get; }
    public TypeConverter Converter { get; }
    public Type Type { get; } = typeof(TU);
    private Func<T, TU> Getter { get; }
    private Action<T, TU> Setter { get; }

    public SvgPropertyDescriptor(DescriptorType descriptorType, string attributeName, 
        string attributeNamespace, TypeConverter converter, Func<T, TU> getter, Action<T, TU> setter)
    {
        DescriptorType = descriptorType;
        AttributeName = attributeName;
        AttributeNamespace = attributeNamespace;
        Converter = converter;
        Getter = getter;
        Setter = setter;
    }

    public object GetValue(object component)
    {
        return (object)Getter((T)component);
    }

    public void SetValue(object component, ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (Converter != null)
        {
            Setter((T)component, (TU)ConvertValue(context, culture, value)); //was previously: (TU)Converter.ConvertFrom(context, culture, value)
        }
    }

    public object ConvertValue(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        // CodeBrix change: the converter of .NET takes "NaN" and "Infinity" for a float; as an attribute they are invalid.
        if (typeof(TU) == typeof(float) && value is string text && StringParser.IsNumberWord(text))
            throw new FormatException("The value '" + text + "' is not a number.");

        // CodeBrix addition: which paints and words are valid depends on the property (SvgDocument.CssCompliantColors).
        if (typeof(TU) == typeof(SvgPaintServer) && value is string paint && Converter.GetType() == typeof(SvgPaintServerFactory))
            return SvgPaintServerFactory.Create(AttributeName, paint, (SvgDocument)context);

        return (TU)Converter.ConvertFrom(context, culture, value);
    }

    public void SetTypedValue(object component, object value)
    {
        Setter((T)component, (TU)value);
    }
}
