using System;
using System.Collections.Generic;
using System.ComponentModel;
using CodeBrix.SvgParse.Transforms;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// Svg.Custom copy of the upstream gradient server base class.
///
/// The original implementation delegates stop-color and stop-opacity to the generic attribute
/// inheritance machinery. That is normally fine, but W3C gradients such as
/// <c>pservers-grad-18-b</c> rely on two SVG-specific edge cases:
///
/// - <c>stop-color="inherit"</c> on a child stop must resolve through the parent gradient's
///   computed stop color, which differs from simply scanning for any ancestor value.
/// - <c>stop-opacity="inherit"</c> must follow the same parent-computed rule even when the
///   keyword survives only as a raw presentation attribute.
/// - Neither property should fall back through <c>xlink:href</c>; resvg fixtures such as
///   <c>e-stop-018</c> expect referenced gradients to keep the initial stop defaults unless
///   the referenced gradient explicitly authors a stop value of its own.
///
/// Upstream stores <c>inherit</c> for paint servers as the shared
/// <see cref="SvgPaintServer.Inherit"/> sentinel, which generic code can misread as a concrete
/// black color. This local copy keeps the rest of the upstream behavior intact, but routes the
/// stop getters through <see cref="SvgStopInheritanceResolver"/> so Svg.Skia follows the same
/// inheritance chain Chrome does, without carrying a permanent submodule patch.
/// </summary>
public abstract partial class SvgGradientServer : SvgPaintServer
{
    /// <summary>Gets or sets the AddElement(SvgElement, int).</summary>
    protected override void AddElement(SvgElement child, int index)
    {
        if (child is SvgGradientStop svgGradientStop)
        {
            Stops.Add(svgGradientStop);
        }

        base.AddElement(child, index);
    }

    /// <summary>Gets or sets the RemoveElement(SvgElement).</summary>
    protected override void RemoveElement(SvgElement child)
    {
        if (child is SvgGradientStop svgGradientStop)
        {
            Stops.Remove(svgGradientStop);
        }

        base.RemoveElement(child);
    }

    /// <summary>Gets or sets the Stops.</summary>
    public List<SvgGradientStop> Stops { get; } = new List<SvgGradientStop>();

    /// <summary>Gets or sets the SpreadMethod.</summary>
    [SvgAttribute("spreadMethod")]
    public SvgGradientSpreadMethod SpreadMethod
    {
        get { return GetAttribute("spreadMethod", false, GetReferencedValue<SvgGradientServer, SvgGradientSpreadMethod>(static g => g.SpreadMethod, SvgGradientSpreadMethod.Pad)); } //was previously: SvgDeferredPaintServer.TryGet<SvgGradientServer>(InheritGradient, null)?.SpreadMethod ?? SvgGradientSpreadMethod.Pad
        set { Attributes["spreadMethod"] = value; }
    }

    /// <summary>Gets or sets the GradientUnits.</summary>
    [SvgAttribute("gradientUnits")]
    public SvgCoordinateUnits GradientUnits
    {
        get { return GetAttribute("gradientUnits", false, GetReferencedValue<SvgGradientServer, SvgCoordinateUnits>(static g => g.GradientUnits, SvgCoordinateUnits.ObjectBoundingBox)); } //was previously: SvgDeferredPaintServer.TryGet<SvgGradientServer>(InheritGradient, null)?.GradientUnits ?? SvgCoordinateUnits.ObjectBoundingBox
        set { Attributes["gradientUnits"] = value; }
    }

    /// <summary>Gets or sets the InheritGradient.</summary>
    [SvgAttribute("href", SvgAttributeAttribute.XLinkNamespace)]
    public SvgDeferredPaintServer InheritGradient
    {
        get { return GetAttribute<SvgDeferredPaintServer>("href", false); }
        set { Attributes["href"] = value; }
    }

    /// <summary>Gets or sets the GradientTransform.</summary>
    [SvgAttribute("gradientTransform")]
    public SvgTransformCollection GradientTransform
    {
        get { return GetAttribute("gradientTransform", false, GetReferencedValue<SvgGradientServer, SvgTransformCollection>(static g => g.GradientTransform, null)); } //was previously: SvgDeferredPaintServer.TryGet<SvgGradientServer>(InheritGradient, null)?.GradientTransform
        set { Attributes["gradientTransform"] = value; }
    }

    /// <summary>Gets or sets the StopColor.</summary>
    [SvgAttribute("stop-color")]
    [TypeConverter(typeof(SvgPaintServerFactory))]
    public SvgPaintServer StopColor
    {
        get
        {
            return SvgStopInheritanceResolver.ResolveStopColor(this, false, new SvgColorServer(SvgColor.Black));
        }
        set { Attributes["stop-color"] = value; }
    }

    /// <summary>Gets or sets the StopOpacity.</summary>
    [SvgAttribute("stop-opacity")]
    public float StopOpacity
    {
        get
        {
            return SvgStopInheritanceResolver.ResolveStopOpacity(this, false, 1f);
        }
        set { Attributes["stop-opacity"] = FixOpacityValue(value); }
    }

    /// <summary>Gets or sets the CalculateDistance(SvgPointF, SvgPointF).</summary>
    protected static double CalculateDistance(SvgPointF first, SvgPointF second)
    {
        return Math.Sqrt(Math.Pow(first.X - second.X, 2) + Math.Pow(first.Y - second.Y, 2));
    }

    /// <summary>Gets or sets the CalculateLength(SvgPointF).</summary>
    protected static float CalculateLength(SvgPointF vector)
    {
        return (float)Math.Sqrt(Math.Pow(vector.X, 2) + Math.Pow(vector.Y, 2));
    }

    // The gradients whose xlink:href fallback is being read on this thread, outermost first. A gradient that is
    // asked for a referenced value while it is already in this set has closed a reference cycle.
    [ThreadStatic]
    private static HashSet<SvgGradientServer> _gradientsResolvingReference;

    /// <summary>
    /// Reads a value from the gradient that this gradient's <c>xlink:href</c> references, for use as the
    /// fallback of one of its own attributes.
    /// </summary>
    /// <remarks>
    /// CodeBrix change: upstream read <c>TryGet&lt;T&gt;(InheritGradient, null)?.Property</c> directly, so a
    /// gradient that references itself, or a cycle of gradients, recursed until the stack overflowed. When the
    /// reference chain returns to a gradient that is already being resolved, or grows beyond
    /// <see cref="SvgLimits.MaxReferenceChainLength"/>, the reference is ignored at that point and
    /// <paramref name="fallback"/> (the attribute's initial value) is used, as the SVG specification prescribes
    /// for an invalid reference.
    /// </remarks>
    /// <typeparam name="TGradient">The gradient type the referenced value can come from.</typeparam>
    /// <typeparam name="TValue">The type of the value.</typeparam>
    /// <param name="read">Reads the value from the referenced gradient.</param>
    /// <param name="fallback">The value to use when there is no usable reference.</param>
    /// <returns>The referenced gradient's value, or <paramref name="fallback"/>.</returns>
    private protected TValue GetReferencedValue<TGradient, TValue>(Func<TGradient, TValue> read, TValue fallback)
        where TGradient : SvgGradientServer
    {
        var referenced = SvgDeferredPaintServer.TryGet<TGradient>(InheritGradient, null);
        if (referenced == null)
        {
            return fallback;
        }

        var resolving = _gradientsResolvingReference ??= new HashSet<SvgGradientServer>(ReferenceEqualityComparer.Instance);
        if (resolving.Count >= SvgLimits.MaxReferenceChainLength || !resolving.Add(this))
        {
            return fallback;
        }

        try
        {
            return read(referenced);
        }
        finally
        {
            resolving.Remove(this);
        }
    }

    private void LoadStops(SvgVisualElement parent)
    {
        Stops.RemoveAll(s => s.Parent != this);

        // CodeBrix change: the upstream loop followed xlink:href without a visited set, so a cycle of
        // gradients without stops looped forever.
        var visited = new HashSet<SvgGradientServer>(ReferenceEqualityComparer.Instance);
        var gradient = this;
        while (gradient?.Stops.Count == 0 && visited.Add(gradient))
        {
            gradient = SvgDeferredPaintServer.TryGet<SvgGradientServer>(gradient.InheritGradient, parent);
        }

        if (gradient != this && gradient != null)
        {
            Stops.AddRange(gradient.Stops);
        }
    }
}
