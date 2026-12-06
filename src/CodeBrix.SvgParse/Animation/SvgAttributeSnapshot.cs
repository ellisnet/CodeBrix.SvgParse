namespace CodeBrix.SvgParse;

/// <summary>
/// The value one attribute of one element had when <see cref="SvgElement.CaptureAttribute(string)"/> was called,
/// kept so that <see cref="SvgElement.RestoreAttribute(SvgAttributeSnapshot)"/> can put the attribute back exactly
/// as it was - typically after an animation has overridden it with
/// <see cref="SvgElement.TrySetAnimationValue(string, object)"/>.
/// </summary>
/// <remarks>
/// A snapshot holds the stored value itself (the same instance), not a copy, and not the characters the document
/// was written with: the parser converts attribute text to typed values and does not keep the text.
/// </remarks>
public sealed class SvgAttributeSnapshot
{
    internal SvgAttributeSnapshot(
        SvgElement element,
        string attributeName,
        bool hasTypedValue,
        object typedValue,
        bool hasCustomValue,
        string customValue,
        bool hasAbsentValue,
        object absentValue)
    {
        Element = element;
        AttributeName = attributeName;
        HasTypedValue = hasTypedValue;
        TypedValue = typedValue;
        HasCustomValue = hasCustomValue;
        CustomValue = customValue;
        HasAbsentValue = hasAbsentValue;
        AbsentValue = absentValue;
    }

    /// <summary>Gets the element the snapshot was taken from; only that element can restore it.</summary>
    public SvgElement Element { get; }

    /// <summary>Gets the SVG attribute name the snapshot was taken for, for example <c>"r"</c> or <c>"fill"</c>.</summary>
    public string AttributeName { get; }

    /// <summary>
    /// Gets whether the element itself set the attribute when the snapshot was taken - as a typed attribute or as
    /// a custom (unmodelled) attribute. An attribute the element only inherits, or that is only staged as an
    /// unapplied style, is not present.
    /// </summary>
    public bool IsPresent => HasTypedValue || HasCustomValue;

    /// <summary>
    /// Gets the stored value: the typed value (for example an <see cref="SvgUnit"/> or an
    /// <see cref="SvgPaintServer"/>) when the attribute is modelled, the string from
    /// <see cref="SvgElement.CustomAttributes"/> when it is not, and null when <see cref="IsPresent"/> is false.
    /// </summary>
    public object Value => HasTypedValue ? TypedValue : HasCustomValue ? CustomValue : null;

    /// <summary>
    /// Gets the stored value as text - what <see cref="SvgElement.TryGetAttribute(string, out string)"/> reported
    /// for the element's own value when the snapshot was taken - or null when <see cref="IsPresent"/> is false.
    /// This is the value's string form (for example <c>"#ff0000"</c> for a document that wrote <c>red</c>), not
    /// necessarily the exact characters of the document.
    /// </summary>
    public string Text => HasTypedValue ? TypedValue?.ToString() : HasCustomValue ? CustomValue : null;

    internal bool HasTypedValue { get; }

    internal object TypedValue { get; }

    internal bool HasCustomValue { get; }

    internal string CustomValue { get; }

    // For a modelled attribute the element did not set: what its property reported at capture time, so that a
    // backing field the property keeps besides the attribute collection can be put back as well.
    internal bool HasAbsentValue { get; }

    internal object AbsentValue { get; }
}
