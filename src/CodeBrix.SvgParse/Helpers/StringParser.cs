using System;
using System.Globalization;

namespace CodeBrix.SvgParse.Helpers; //Was previously: namespace Svg.Helpers;

internal static class StringParser
{
    private static readonly CultureInfo Format = CultureInfo.InvariantCulture;

    // CodeBrix addition: .NET reads the words "NaN" and "Infinity" as numbers; SVG and CSS have no such numbers. Both words
    // hold an n, which no number has (the only letter in one is the e of its exponent).
    public static bool IsNumberWord(ReadOnlySpan<char> value)
    {
        return value.IndexOfAny('n', 'N') >= 0;
    }

    private static ReadOnlySpan<char> RejectNumberWord(ReadOnlySpan<char> value)
    {
        return IsNumberWord(value) ? throw new FormatException("The value '" + value.ToString() + "' is not a number.") : value;
    }

    public static float ToFloat(ReadOnlySpan<char> value)
    {
        return float.Parse(RejectNumberWord(value), NumberStyles.Float, Format);
    }

    public static float ToFloatAny(ReadOnlySpan<char> value)
    {
        return float.Parse(RejectNumberWord(value), NumberStyles.Any, Format);
    }

    public static double ToDouble(ReadOnlySpan<char> value)
    {
        return double.Parse(RejectNumberWord(value), NumberStyles.Any, Format);
    }

    public static int ToInt(ReadOnlySpan<char> value)
    {
        return int.Parse(value, NumberStyles.Integer, Format);
    }
}
