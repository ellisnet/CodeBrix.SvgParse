using System.Linq;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>Gets or sets the SvgFont.</summary>
/// <summary>Represents the <see cref="SvgFont"/> class.</summary>
[SvgElement("font")]
public partial class SvgFont : SvgElement
{
    /// <summary>Gets or sets the HorizAdvX.</summary>
    [SvgAttribute("horiz-adv-x")]
    public float HorizAdvX
    {
        get { return GetAttribute("horiz-adv-x", true, 0f); }
        set { Attributes["horiz-adv-x"] = value; }
    }

    /// <summary>Gets or sets the HorizOriginX.</summary>
    [SvgAttribute("horiz-origin-x")]
    public float HorizOriginX
    {
        get { return GetAttribute("horiz-origin-x", true, 0f); }
        set { Attributes["horiz-origin-x"] = value; }
    }

    /// <summary>Gets or sets the HorizOriginY.</summary>
    [SvgAttribute("horiz-origin-y")]
    public float HorizOriginY
    {
        get { return GetAttribute("horiz-origin-y", true, 0f); }
        set { Attributes["horiz-origin-y"] = value; }
    }

    /// <summary>Gets or sets the VertAdvY.</summary>
    [SvgAttribute("vert-adv-y")]
    public float VertAdvY
    {
        get { return GetAttribute("vert-adv-y", true, Children.OfType<SvgFontFace>().FirstOrDefault()?.UnitsPerEm ?? 1000f); } //was previously: Children.OfType<SvgFontFace>().First().UnitsPerEm (threw for a <font> without <font-face>)
        set { Attributes["vert-adv-y"] = value; }
    }

    /// <summary>Gets or sets the VertOriginX.</summary>
    [SvgAttribute("vert-origin-x")]
    public float VertOriginX
    {
        get { return GetAttribute("vert-origin-x", true, HorizAdvX / 2); }
        set { Attributes["vert-origin-x"] = value; }
    }

    /// <summary>Gets or sets the VertOriginY.</summary>
    [SvgAttribute("vert-origin-y")]
    public float VertOriginY
    {
        get
        {
            var defaultValue = Children.OfType<SvgFontFace>().FirstOrDefault()?.Attributes["ascent"] as float? ?? 0f; //was previously: Children.OfType<SvgFontFace>().First().Attributes["ascent"] as float? ?? 0f; (threw for a <font> without <font-face>)
            return GetAttribute("vert-origin-y", true, defaultValue);
        }
        set { Attributes["vert-origin-y"] = value; }
    }

    /// <summary>Gets or sets the DeepCopy().</summary>
    /// <inheritdoc />
    public override SvgElement DeepCopy()
    {
        return base.DeepCopy<SvgFont>();
    }
}
