using System;
using System.Globalization;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// Resolves stop-color and stop-opacity with the inheritance rules the SVG 1.1 paint server
/// model expects, and opacity and flood-opacity with the same rules (CodeBrix addition).
///
/// The original upstream attribute walker mostly works for typed properties, but gradients hit
/// two corner cases that matter for W3C parity:
///
/// 1. <c>stop-color="inherit"</c> is parsed as the shared <see cref="SvgPaintServer.Inherit"/>
///    sentinel. That sentinel is also a <see cref="SvgColorServer"/>, so generic callers can
///    accidentally treat it as a concrete black color instead of the inherit keyword.
/// 2. <c>stop-opacity="inherit"</c> often survives only as a raw presentation-attribute string
///    because the strongly typed float property cannot store the keyword directly.
///
/// Svg.Skia only needs this behavior while reading gradients, so the fix lives in Svg.Custom:
/// we keep the submodule pristine and still reproduce Chrome/W3C stop inheritance semantics.
/// </summary>
internal static class SvgStopInheritanceResolver
{
    // CodeBrix change: upstream resolved "inherit" by recursing into the parent once per ancestor that also
    // says "inherit". These loops walk the same chain without recursion, bounded by SvgLimits.MaxParentChainLength.
    public static SvgPaintServer ResolveStopColor(SvgElement element, bool inherited, SvgPaintServer defaultValue)
    {
        var steps = 0;
        var inherit = inherited;
        for (var current = element; current != null; current = current.Parent)
        {
            if (TryGetExplicitStopColor(current, out var paintServer, out var shouldInherit))
            {
                if (!shouldInherit)
                {
                    return paintServer;
                }
            }
            else if (!inherit)
            {
                return defaultValue;
            }

            // Ancestors are resolved as explicit stop-color lookups (upstream: ResolveStopColor(parent, false, ...)).
            inherit = false;
            if (++steps > SvgLimits.MaxParentChainLength)
            {
                throw SvgLimits.CreateParentChainTooLongException();
            }
        }

        return defaultValue;
    }

    public static float ResolveStopOpacity(SvgElement element, bool inherited, float defaultValue)
    {
        return ResolveOpacity(element, "stop-opacity", inherited, defaultValue);
    }

    // CodeBrix addition: the same rules for the other opacity properties that do not inherit by themselves (opacity,
    // flood-opacity), whose typed float property cannot hold the word "inherit" either.
    public static float ResolveOpacity(SvgElement element, string attributeName, bool inherited, float defaultValue)
    {
        var steps = 0;
        var inherit = inherited;
        for (var current = element; current != null; current = current.Parent)
        {
            if (TryGetExplicitOpacity(current, attributeName, out var opacity, out var shouldInherit))
            {
                if (!shouldInherit)
                {
                    return opacity;
                }
            }
            else if (!inherit)
            {
                return defaultValue;
            }

            inherit = false;
            if (++steps > SvgLimits.MaxParentChainLength)
            {
                throw SvgLimits.CreateParentChainTooLongException();
            }
        }

        return defaultValue;
    }

    private static bool TryGetExplicitStopColor(SvgElement element, out SvgPaintServer paintServer, out bool shouldInherit)
    {
        paintServer = null;
        shouldInherit = false;

        if (element.Attributes.ContainsKey("stop-color"))
        {
            var attributeValue = element.Attributes.GetAttribute<object>("stop-color");
            if (ReferenceEquals(attributeValue, SvgPaintServer.Inherit))
            {
                shouldInherit = true;
                return true;
            }

            if (attributeValue is SvgPaintServer typedPaintServer)
            {
                paintServer = typedPaintServer;
                return true;
            }
        }

        // CodeBrix change: the declaration with the highest specificity is read first; TryGetAttribute does not see the
        // ones that come from a style sheet.
        if ((element.TryGetStagedStyle("stop-color", out var rawValue) || element.TryGetAttribute("stop-color", out rawValue)) && !string.IsNullOrWhiteSpace(rawValue))
        {
            if (string.Equals(rawValue.Trim(), "inherit", StringComparison.OrdinalIgnoreCase))
            {
                shouldInherit = true;
                return true;
            }

            // CodeBrix change: upstream let the exception of an invalid color out of the property getter.
            try
            {
                paintServer = SvgPaintServerFactory.Create("stop-color", rawValue, element.OwnerDocument);
                return true;
            }
            catch (Exception exception) when (exception is SvgException or InvalidCastException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool TryGetExplicitOpacity(SvgElement element, string attributeName, out float opacity, out bool shouldInherit)
    {
        opacity = 1f;
        shouldInherit = false;

        if (element.Attributes.ContainsKey(attributeName))
        {
            var attributeValue = element.Attributes.GetAttribute<object>(attributeName);
            switch (attributeValue)
            {
                case float typedOpacity:
                    opacity = ClampOpacity(typedOpacity);
                    return true;
                case double typedOpacity:
                    opacity = ClampOpacity((float)typedOpacity);
                    return true;
                case string rawOpacity when string.Equals(rawOpacity.Trim(), "inherit", StringComparison.OrdinalIgnoreCase):
                    shouldInherit = true;
                    return true;
            }
        }

        if ((element.TryGetStagedStyle(attributeName, out var rawValue) || element.TryGetAttribute(attributeName, out rawValue)) && !string.IsNullOrWhiteSpace(rawValue))
        {
            if (string.Equals(rawValue.Trim(), "inherit", StringComparison.OrdinalIgnoreCase))
            {
                shouldInherit = true;
                return true;
            }

            if (TryParseOpacity(rawValue, out opacity))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseOpacity(string rawValue, out float opacity)
    {
        if (float.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            opacity = ClampOpacity(parsed);
            return true;
        }

        opacity = 1f;
        return false;
    }

    private static float ClampOpacity(float value)
    {
        const float min = 0f;
        const float max = 1f;
        return Math.Min(Math.Max(value, min), max);
    }
}
