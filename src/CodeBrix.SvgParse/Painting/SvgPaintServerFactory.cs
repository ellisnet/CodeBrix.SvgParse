using System;
using System.ComponentModel;
using System.Globalization;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// Svg.Custom override of the upstream paint server factory.
///
/// The original SVG source created deferred paint servers from <c>url(...)</c> values
/// without consistently threading the parsing document through every constructor path.
/// That was usually harmless until retained-scene <c>&lt;use&gt;</c> expansion started
/// temporarily reparenting referenced elements: once the owning document changes, deferred
/// gradients and patterns can resolve against the wrong document.
///
/// This copy keeps the original parsing behavior intact but always passes the parse-time
/// <see cref="SvgDocument"/> into <see cref="SvgDeferredPaintServer"/> so the override in
/// <c>SvgDeferredPaintServer.cs</c> can resolve against the same document the upstream parser
/// saw, without needing a direct submodule modification.
/// </summary>
internal class SvgPaintServerFactory : TypeConverter
{
    private static readonly SvgColorConverter _colorConverter;

    static SvgPaintServerFactory()
    {
        _colorConverter = new SvgColorConverter();
    }

    public static SvgPaintServer Create(string value, SvgDocument document)
    {
        if (value == null)
            return SvgPaintServer.NotSet;

        var cssCompliant = SvgDocument.CssCompliantColors;
        var colorValue = cssCompliant ? CssColorSyntax.Normalize(value) : value.Trim();
        // CodeBrix addition: an empty value is invalid in CSS; by default it hides what the element would inherit.
        if (cssCompliant && colorValue.Length == 0)
            throw new SvgException("The value of a color is missing.");

        // If it's pointing to a paint server
        if (string.IsNullOrEmpty(colorValue))
            return SvgPaintServer.NotSet;
        else if (colorValue.Equals("none", StringComparison.OrdinalIgnoreCase))
            return SvgPaintServer.None;
        else if (colorValue.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
            // Keep the parse-time document for consistency with url(...) paint servers.
            return new SvgDeferredPaintServer(document, "currentColor");
        else if (colorValue.Equals("inherit", StringComparison.OrdinalIgnoreCase))
            return SvgPaintServer.Inherit;
        else if (colorValue.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var nextIndex = colorValue.IndexOf(')', 4) + 1;

            // Malformed url, missing closing parenthesis
            if (nextIndex == 0)
                // Upstream used the overload that dropped the source document here.
                // The local override preserves it so deferred resolution behaves the
                // same for malformed and well-formed values once the runtime asks for it.
                return new SvgDeferredPaintServer(document, colorValue + ")", null);

            var id = colorValue.Substring(0, nextIndex);

            colorValue = colorValue.Substring(nextIndex);
            colorValue = cssCompliant ? CssColorSyntax.Normalize(colorValue) : colorValue.Trim();
            // CodeBrix addition: only none or a color can follow a reference.
            if (cssCompliant
                && (colorValue.StartsWith("url(", StringComparison.OrdinalIgnoreCase) || colorValue.Equals("inherit", StringComparison.OrdinalIgnoreCase)))
                throw new SvgException("The fallback of a paint reference must be 'none' or a color: '" + value + "'");

            var fallbackServer = string.IsNullOrEmpty(colorValue) ? null : Create(colorValue, document);

            // This is the main behavioral difference from the upstream file: thread the
            // parse-time document into the deferred server so later resolution stays bound
            // to the original document rather than whichever temporary owner is active.
            return new SvgDeferredPaintServer(document, id, fallbackServer);
        }

        // CodeBrix addition: SVG 1.1 lets an icc-color() follow the color; the sRGB color in front counts.
        if (SvgColorConverter.TryRemoveIccColor(colorValue, out var sRgbColor)
            && sRgbColor.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
            return new SvgDeferredPaintServer(document, "currentColor");

        // Otherwise try and parse as color
        return new SvgColorServer((SvgColor)_colorConverter.ConvertFrom(colorValue));
    }

    /// <summary>
    /// CodeBrix addition: <see cref="Create(string, SvgDocument)"/> for the value of a known property. With
    /// <see cref="SvgDocument.CssCompliantColors"/> set it refuses a paint (<c>none</c>, <c>url()</c>) where the property takes
    /// a color, and gives <c>initial</c> its meaning; by default the first is accepted and the second is not a value.
    /// </summary>
    public static SvgPaintServer Create(string propertyName, string value, SvgDocument document)
    {
        if (value != null && SvgDocument.CssCompliantColors)
        {
            var text = CssColorSyntax.Normalize(value);
            if (text.Equals("initial", StringComparison.OrdinalIgnoreCase))
            {
                return propertyName switch
                {
                    "stroke" => SvgPaintServer.None,
                    "lighting-color" => new SvgColorServer(SvgColor.White),
                    _ => new SvgColorServer(SvgColor.Black)
                };
            }

            if ((propertyName is "color" or "stop-color" or "flood-color" or "lighting-color")
                && (text.Equals("none", StringComparison.OrdinalIgnoreCase) || text.StartsWith("url(", StringComparison.OrdinalIgnoreCase)))
            {
                throw new SvgException("The property '" + propertyName + "' takes a color, not '" + text + "'.");
            }
        }

        return Create(value, document);
    }

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is string)
            return Create((string)value, (SvgDocument)context);

        return base.ConvertFrom(context, culture, value);
    }

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
    {
        if (sourceType == typeof(string))
        {
            return true;
        }

        return base.CanConvertFrom(context, sourceType);
    }

    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType)
    {
        if (destinationType == typeof(string))
        {
            return true;
        }

        return base.CanConvertTo(context, destinationType);
    }

    public override object ConvertTo(ITypeDescriptorContext context, System.Globalization.CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string))
        {
            // check for constant
            if (value == SvgPaintServer.None || value == SvgPaintServer.Inherit || value == SvgPaintServer.NotSet)
                return value.ToString();

            var colorServer = value as SvgColorServer;
            if (colorServer != null)
            {
                // The context is the document being written, if any: its
                // EnableEmitNamedColorsOnSerialization flag decides how the color is formatted.
                return colorServer.ToString(context as SvgDocument);
            }

            var deferred = value as SvgDeferredPaintServer;
            if (deferred != null)
            {
                return deferred.ToString(context as SvgDocument);
            }

            if (value != null)
            {
                return string.Format(CultureInfo.InvariantCulture, "url(#{0})", ((SvgPaintServer)value).ID);
            }
            else
            {
                return "none";
            }
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }
}
