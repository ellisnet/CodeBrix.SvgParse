using System;
using System.ComponentModel;
using System.Globalization;
using CodeBrix.SvgParse.Helpers;

namespace CodeBrix.SvgParse;

/// <summary>
/// Converts string representations of colors (hex, rgb(), rgba(), hsl(), hsla(), named) into
/// <see cref="SvgColor"/> values, and back to string form for serialization.
/// </summary>
public class SvgColorConverter : TypeConverter
{
    /// <summary>Gets or sets the CanConvertFrom(ITypeDescriptorContext, Type).</summary>
    /// <inheritdoc />
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
    {
        if (sourceType == typeof(string)) return true;
        return base.CanConvertFrom(context, sourceType);
    }

    // White space that is none in CSS (a no-break space); the lookup of names would take it away.
    private static bool HasOuterWhiteSpace(string color)
    {
        return color.Length > 0 && (char.IsWhiteSpace(color[0]) || char.IsWhiteSpace(color[color.Length - 1]));
    }

    /// <summary>
    /// Parses a color function in exactly the forms CSS has; see <see cref="CssColorSyntax"/>. The values mean what they
    /// mean by default, except for an alpha greater than 1.
    /// </summary>
    private static bool TryParseCssFunction(string color, out SvgColor result)
    {
        result = default;
        if (!CssColorSyntax.TryReadFunction(color, out var isHsl, out var values))
            return false;

        return isHsl
            ? TryCreateFromHsl(values[0], values[1], values[2], values.Length > 3 ? values[3] : null, out result)
            : TryCreateFromRgb(values, out result);
    }

    /// <summary>Gets or sets the CanConvertTo(ITypeDescriptorContext, Type).</summary>
    /// <inheritdoc />
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType)
    {
        if (destinationType == typeof(string)) return true;
        return base.CanConvertTo(context, destinationType);
    }

    /// <summary>Gets or sets the ConvertFrom(ITypeDescriptorContext, CultureInfo, object).</summary>
    /// <inheritdoc />
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string color)
        {
            var cssCompliant = SvgDocument.CssCompliantColors;
            color = cssCompliant ? CssColorSyntax.Normalize(color) : color.Trim();

            // CodeBrix addition: the profile is not used, so the sRGB color in front of an icc-color() counts.
            if (TryRemoveIccColor(color, out var sRgbColor))
                color = sRgbColor;

            if (cssCompliant && (color.Contains('(') || HasOuterWhiteSpace(color)))
            {
                if (TryParseCssFunction(color, out var css))
                    return css;
                throw new SvgException("Color is in an invalid format: '" + color + "'");
            }

            // CodeBrix change: CSS function names ignore case, so RGB(...) and HSL(...) are the same functions.
            // rgb(...) / rgba(...)
            if (color.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)) //was previously: StringComparison.InvariantCulture
            {
                if (TryParseRgbFunction(color, out var rgb))
                    return rgb;
                throw new SvgException("Color is in an invalid format: '" + color + "'");
            }
            // hsl(...) / hsla(...)
            else if (color.StartsWith("hsl", StringComparison.OrdinalIgnoreCase)) //was previously: StringComparison.InvariantCulture
            {
                if (TryParseHslFunction(color, out var hsl))
                    return hsl;
                throw new SvgException("Color is in an invalid format: '" + color + "'");
            }
            // #hex
            else if (color.StartsWith("#", StringComparison.InvariantCulture))
            {
                if (SvgColor.TryParseHex(color, out var hex))
                    return hex;
                return SvgPaintServer.NotSet;
            }

            // Integers are rejected (SVG integer syntax is not supported as a color).
            if (int.TryParse(color, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                return SvgPaintServer.NotSet;

            // Named color (case-insensitive). British "grey" variants resolve via the
            // alias entries in SvgColor.NamedColorLookup.
            if (SvgColor.TryFromName(color, out var named))
                return named;

            throw new SvgException("Color is in an invalid format: '" + color + "'");
        }

        return base.ConvertFrom(context, culture, value);
    }

    /// <summary>Gets or sets the ConvertTo(ITypeDescriptorContext, CultureInfo, object, Type).</summary>
    /// <inheritdoc />
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string) && value is SvgColor svgColor)
        {
            return ToHtml(svgColor, SvgDocument.EmitNamedColorsOnSerialization);
        }
        return base.ConvertTo(context, culture, value, destinationType);
    }

    /// <summary>
    /// Produces an HTML/CSS color string for the given <see cref="SvgColor"/>.
    /// When <paramref name="useNamedColor"/> is true and the color matches a
    /// W3C/CSS3 named color, the name is returned; otherwise a hex string is returned.
    /// </summary>
    internal static string ToHtml(SvgColor c, bool useNamedColor)
    {
        if (c.IsEmpty) return string.Empty;
        if (useNamedColor)
        {
            var name = c.GetKnownName();
            if (name != null) return name;
        }
        return c.ToHex();
    }

    /// <summary>
    /// Parses the argument list of an <c>rgb()</c> / <c>rgba()</c> function into an
    /// <see cref="SvgColor"/>.
    /// </summary>
    /// <remarks>
    /// The default reading, with its tolerances; see <see cref="TryParseCssFunction"/> for the other.
    /// Accepts both the CSS Color Level 3 comma form and the CSS Color Level 4 space form
    /// (<c>rgb(r g b / a)</c>). Each channel may be a number (0-255, fractions allowed) or a
    /// percentage. The space form may mix the two; the comma form may not (CSS Color Level 4
    /// legacy syntax - <c>rgba(0, 50%, 0, 0.5)</c> is invalid, as in browsers), and it may not
    /// mix commas with the space form's <c>/</c>. The alpha may be a percentage, a 0-1 number, or
    /// (for tolerance of legacy content) a 0-255 number when it is greater than 1. Every value
    /// is clamped to its range rather than rejected, as CSS requires. Percentage alpha is what
    /// LilyPond's SVG backend writes (<c>rgba(0.0000%, 0.0000%, 0.0000%, 100.0000%)</c>), and
    /// before this parser accepted it every such color threw and fell back to black.
    /// </remarks>
    private static bool TryParseRgbFunction(string color, out SvgColor result)
    {
        result = default;
        int open = color.IndexOf('(');
        int close = color.LastIndexOf(')');
        if (open < 0 || close < open)
            return false;

        string arguments = color.Substring(open + 1, close - open - 1);
        bool commaForm = arguments.Contains(',');
        string[] values;
        if (commaForm)
        {
            if (arguments.Contains('/'))
                return false;
            values = arguments.Split(',');
            for (int i = 0; i < values.Length; i++)
                values[i] = values[i].Trim();
        }
        else
        {
            values = arguments.Split(new char[] { ' ', '/', '\t', '\r', '\n', '\f' }, StringSplitOptions.RemoveEmptyEntries);
        }
        if (values.Length != 3 && values.Length != 4)
            return false;

        if (commaForm)
        {
            bool firstIsPercent = values[0].EndsWith("%", StringComparison.InvariantCulture);
            if (values[1].EndsWith("%", StringComparison.InvariantCulture) != firstIsPercent
                || values[2].EndsWith("%", StringComparison.InvariantCulture) != firstIsPercent)
            {
                return false;
            }
        }

        return TryCreateFromRgb(values, out result);
    }

    private static bool TryCreateFromRgb(string[] values, out SvgColor result)
    {
        result = default;
        if (!TryParseChannel(values[0], out int r)
            || !TryParseChannel(values[1], out int g)
            || !TryParseChannel(values[2], out int b))
        {
            return false;
        }

        int a = 255;
        if (values.Length == 4 && !TryParseAlpha(values[3], out a))
            return false;

        result = SvgColor.FromArgb(a, r, g, b);
        return true;
    }

    /// <summary>Parses one rgb() channel: a number on the 0-255 scale or a percentage.</summary>
    private static bool TryParseChannel(string token, out int channel)
    {
        channel = 0;
        if (token.EndsWith("%", StringComparison.InvariantCulture))
        {
            if (!TryParseFloat(token.Substring(0, token.Length - 1), out float percent))
                return false;
            channel = ClampByte(255f * percent / 100f);
            return true;
        }

        if (!TryParseFloat(token, out float number))
            return false;
        channel = ClampByte(number);
        return true;
    }

    /// <summary>
    /// Parses an rgba() alpha: a percentage, a 0-1 number, or a legacy 0-255 number when it
    /// is greater than 1 (with <see cref="SvgDocument.CssCompliantColors"/> set, that is opaque).
    /// </summary>
    private static bool TryParseAlpha(string token, out int alpha)
    {
        alpha = 255;
        if (token.EndsWith("%", StringComparison.InvariantCulture))
        {
            if (!TryParseFloat(token.Substring(0, token.Length - 1), out float percent))
                return false;
            alpha = ClampByte(255f * percent / 100f);
            return true;
        }

        if (!TryParseFloat(token, out float number))
            return false;
        alpha = number <= 1f || SvgDocument.CssCompliantColors ? ClampByte(number * 255f) : ClampByte(number);
        return true;
    }

    /// <summary>
    /// Splits <c>&lt;color&gt; icc-color(name, number, ...)</c>, the form of SVG 1.1 for a color with an ICC profile, and
    /// returns the sRGB color in front. The specification gives that color for renderers that do not use the profile.
    /// </summary>
    /// <returns>False when the text has no well-formed ICC part. A malformed one makes the whole value invalid, as the
    /// grammar has it: the text is then left as it is, and no color is found in it.</returns>
    internal static bool TryRemoveIccColor(string text, out string sRgbColor)
    {
        const string function = "icc-color(";
        sRgbColor = null;
        int start = text.IndexOf(function, StringComparison.OrdinalIgnoreCase);
        if (start <= 0 || text[text.Length - 1] != ')' || !(char.IsWhiteSpace(text[start - 1]) || text[start - 1] == ')'))
            return false;

        int open = start + function.Length;
        string[] parts = text.Substring(open, text.Length - open - 1).Split(',');
        int count = 0;
        foreach (string part in parts)
        {
            string[] values = part.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (values.Length == 0)
                return false;

            // The name of the profile, then one number or more.
            foreach (string value in values)
            {
                var valid = count++ == 0
                    ? value.IndexOfAny(new[] { '(', ')' }) < 0
                    : TryParseFloat(value, out _) && (!SvgDocument.CssCompliantColors || CssColorSyntax.IsNumber(value));
                if (!valid)
                    return false;
            }
        }

        if (count < 2)
            return false;

        sRgbColor = text.Substring(0, start).TrimEnd();
        return true;
    }

    /// <summary>
    /// Parses the argument list of an <c>hsl()</c> / <c>hsla()</c> function into an <see cref="SvgColor"/>.
    /// </summary>
    /// <remarks>
    /// CodeBrix change: upstream took a hue inside 0-360 only (any other hue, 360 included, became a gray), refused a
    /// saturation or lightness above 100% and ignored the alpha. As CSS Color prescribes, the hue is an angle - a
    /// number of degrees, or a number with <c>deg</c>, <c>grad</c>, <c>rad</c> or <c>turn</c> - that wraps around the
    /// circle; saturation and lightness are clamped to 0-100%; and the optional fourth value of <c>hsl()</c> and
    /// <c>hsla()</c> alike is the alpha, a 0-1 number or a percentage, clamped. Values are separated by commas or white
    /// space, and <c>/</c> may stand in front of the alpha. As before, the percent signs may be missing, and a fourth value that is no alpha is ignored.
    /// </remarks>
    private static bool TryParseHslFunction(string color, out SvgColor result)
    {
        result = default;
        int open = color.IndexOf('(');
        int close = color.IndexOf(')');
        if (close <= open)
            return false;

        string arguments = color.Substring(open + 1, close - open - 1);
        int slash = arguments.IndexOf('/'); // the space form's separator in front of the alpha
        string[] values = (slash < 0 ? arguments : arguments.Substring(0, slash))
            .Split(new char[] { ',', ' ', '\t', '\r', '\n', '\f' }, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length < 3)
            return false;

        string alphaToken = slash >= 0 ? arguments.Substring(slash + 1).Trim() : values.Length > 3 ? values[3] : null;
        return TryCreateFromHsl(values[0], values[1], values[2], alphaToken, out result);
    }

    private static bool TryCreateFromHsl(string hueToken, string saturationToken, string lightnessToken, string alphaToken, out SvgColor result)
    {
        result = default;
        if (!AngleParser.TryParseDegrees(hueToken, out double hue)
            || !TryParseHslPercentage(saturationToken, out double saturation)
            || !TryParseHslPercentage(lightnessToken, out double lightness))
        {
            return false;
        }

        hue /= 360.0;
        hue -= Math.Floor(hue);
        if (hue >= 1.0) // a tiny negative hue rounds up to a full turn
            hue = 0.0;

        int alpha = 255;
        if (alphaToken != null && TryParseHslAlpha(alphaToken, out int parsedAlpha))
            alpha = parsedAlpha;

        result = SvgColor.FromArgb(alpha, Hsl2Rgb(hue, saturation, lightness));
        return true;
    }

    /// <summary>Parses the saturation or lightness of hsl() into 0..1; the percent sign may be missing.</summary>
    private static bool TryParseHslPercentage(string token, out double value)
    {
        value = 0.0;
        if (StringParser.IsNumberWord(token)
            || !double.TryParse(token.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        value = Math.Clamp(value / 100.0, 0.0, 1.0);
        return true;
    }

    /// <summary>Parses the alpha of hsl() / hsla(): a percentage or a 0-1 number, clamped to that range.</summary>
    private static bool TryParseHslAlpha(string token, out int alpha)
    {
        alpha = 255;
        bool isPercent = token.EndsWith('%');
        if (!TryParseFloat(isPercent ? token.Substring(0, token.Length - 1) : token, out float number))
            return false;

        alpha = ClampByte(isPercent ? 255f * number / 100f : 255f * number);
        return true;
    }

    private static bool TryParseFloat(string token, out float value)
    {
        value = 0f;
        if (StringParser.IsNumberWord(token)) // NaN and Infinity
            return false;

        if (token.StartsWith(".", StringComparison.InvariantCulture))
            token = "0" + token;
        else if (token.StartsWith("-.", StringComparison.InvariantCulture))
            token = "-0" + token.Substring(1);
        return float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static int ClampByte(float value)
    {
        if (float.IsNaN(value)) return 0;
        return (int)Math.Round(Math.Min(255f, Math.Max(0f, value)));
    }

    /// <summary>
    /// Converts HSL color (each component 0..1) to an <see cref="SvgColor"/>.
    /// Based on http://www.geekymonkey.com/Programming/CSharp/RGB2HSL_HSL2RGB.htm
    /// </summary>
    private static SvgColor Hsl2Rgb(double h, double sl, double l)
    {
        double r = l, g = l, b = l; // default to gray
        double v = (l <= 0.5) ? (l * (1.0 + sl)) : (l + sl - l * sl);
        if (v > 0)
        {
            double m = l + l - v;
            double sv = (v - m) / v;
            h *= 6.0;
            int sextant = (int)h;
            double fract = h - sextant;
            double vsf = v * sv * fract;
            double mid1 = m + vsf;
            double mid2 = v - vsf;
            switch (sextant)
            {
                case 0: r = v;    g = mid1; b = m;    break;
                case 1: r = mid2; g = v;    b = m;    break;
                case 2: r = m;    g = v;    b = mid1; break;
                case 3: r = m;    g = mid2; b = v;    break;
                case 4: r = mid1; g = m;    b = v;    break;
                case 5: r = v;    g = m;    b = mid2; break;
            }
        }
        return SvgColor.FromArgb(
            (int)Math.Round(r * 255.0),
            (int)Math.Round(g * 255.0),
            (int)Math.Round(b * 255.0));
    }
}
