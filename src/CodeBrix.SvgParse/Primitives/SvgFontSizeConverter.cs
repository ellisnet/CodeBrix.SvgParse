using System;
using System.ComponentModel;
using System.Globalization;

namespace CodeBrix.SvgParse;

/// <summary>
/// Converts the values of <c>font-size</c>: the lengths and percentages of <see cref="SvgUnitConverter"/>, and the words of
/// CSS 2.1, section 15.7.
/// </summary>
/// <remarks>
/// The absolute words (<c>xx-small</c> to <c>xx-large</c>) do not depend on the parent: <c>medium</c> is the font size of a
/// document that sets none, and each word is 1.2 times the one before it. The relative words (<c>larger</c>,
/// <c>smaller</c>) are one such step from the font size of the parent, which <c>em</c> on <c>font-size</c> means.
/// </remarks>
internal sealed class SvgFontSizeConverter : TypeConverter
{
    // The font size of a document that sets none, in user units. The renderers built on this model use the same value.
    private const float MediumSize = 12f;
    private const float Step = 1.2f;

    private static readonly SvgUnitConverter _unitConverter = new SvgUnitConverter();

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        return value is string text && TryParseWord(text.AsSpan().Trim(), out var unit)
            ? unit
            : _unitConverter.ConvertFrom(context, culture, value);
    }

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
    {
        return _unitConverter.CanConvertFrom(context, sourceType);
    }

    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType)
    {
        return _unitConverter.CanConvertTo(context, destinationType);
    }

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        return _unitConverter.ConvertTo(context, culture, value, destinationType);
    }

    private static bool TryParseWord(ReadOnlySpan<char> text, out SvgUnit unit)
    {
        Span<char> word = stackalloc char[8]; // the longest words are "xx-small" and "xx-large"
        var length = text.ToLowerInvariant(word);
        SvgUnit? parsed = length < 0 ? null : word.Slice(0, length) switch
        {
            "xx-small" => MediumSize / (Step * Step * Step),
            "x-small" => MediumSize / (Step * Step),
            "small" => MediumSize / Step,
            "medium" => MediumSize,
            "large" => MediumSize * Step,
            "x-large" => MediumSize * Step * Step,
            "xx-large" => MediumSize * Step * Step * Step,
            "larger" => new SvgUnit(SvgUnitType.Em, Step),
            "smaller" => new SvgUnit(SvgUnitType.Em, 1f / Step),
            _ => (SvgUnit?)null
        };

        unit = parsed ?? default;
        return parsed.HasValue;
    }
}
