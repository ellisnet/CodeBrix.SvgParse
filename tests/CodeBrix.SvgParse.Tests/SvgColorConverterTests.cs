using System.Globalization;
using CodeBrix.SvgParse;
using CodeBrix.SvgParse.FilterEffects;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgColorConverterTests
{
    private static SvgColor Parse(string text)
    {
        var converter = new SvgColorConverter();
        return (SvgColor)converter.ConvertFrom(null, CultureInfo.InvariantCulture, text);
    }

    private static void AssertArgb(SvgColor color, int a, int r, int g, int b)
    {
        Assert.Equal(a, color.A);
        Assert.Equal(r, color.R);
        Assert.Equal(g, color.G);
        Assert.Equal(b, color.B);
    }

    [Fact]
    public void Rgba_ParsesPercentageChannelsWithPercentageAlpha_LilyPondForm()
    {
        // LilyPond's SVG backend writes every color this way; the trailing % on the alpha
        // used to throw and the whole color fell back to black.
        var color = Parse("rgba(83.5294%, 36.8627%, 0.0000%, 100.0000%)");

        AssertArgb(color, 255, 213, 94, 0);
    }

    [Fact]
    public void Rgba_PercentageAlphaOfZero_IsFullyTransparent()
    {
        var color = Parse("rgba(0.0000%, 0.0000%, 0.0000%, 0.0000%)");

        Assert.Equal(0, color.A);
    }

    [Fact]
    public void Rgba_PercentageAlphaOfFifty_IsHalfOpaque()
    {
        var color = Parse("rgba(100%, 0%, 0%, 50%)");

        AssertArgb(color, 128, 255, 0, 0);
    }

    [Fact]
    public void Rgb_IntegerChannels_StillParse()
    {
        var color = Parse("rgb(255, 128, 0)");

        AssertArgb(color, 255, 255, 128, 0);
    }

    [Fact]
    public void Rgba_FractionalAlpha_StillParses()
    {
        AssertArgb(Parse("rgba(255, 0, 0, 0.5)"), 128, 255, 0, 0);
        AssertArgb(Parse("rgba(255, 0, 0, .5)"), 128, 255, 0, 0);
        AssertArgb(Parse("rgba(255, 0, 0, 0)"), 0, 255, 0, 0);
        AssertArgb(Parse("rgba(255, 0, 0, 1)"), 255, 255, 0, 0);
    }

    [Fact]
    public void Rgba_LegacyByteAlpha_StillParses()
    {
        var color = Parse("rgba(255, 0, 0, 128)");

        Assert.Equal(128, color.A);
    }

    [Fact]
    public void Rgb_CssColorLevel4SpaceSyntax_Parses()
    {
        AssertArgb(Parse("rgb(100% 0% 0% / 50%)"), 128, 255, 0, 0);
        AssertArgb(Parse("rgb(255 0 0 / 0.25)"), 64, 255, 0, 0);
        AssertArgb(Parse("rgb(0 128 255)"), 255, 0, 128, 255);
    }

    [Fact]
    public void Rgb_SpaceForm_MixedPercentAndNumberChannels_Parse()
    {
        var color = Parse("rgb(100% 128 0%)");

        AssertArgb(color, 255, 255, 128, 0);
    }

    [Theory]
    [InlineData("rgb(100%, 128, 0%)")]
    [InlineData("rgba(0, 50%, 0, 0.5)")]
    [InlineData("rgba(0, 127, 0%, 50%)")]
    public void Rgb_CommaForm_MixedPercentAndNumberChannels_Throw(string text)
    {
        Assert.Throws<SvgException>(() => Parse(text));
    }

    [Fact]
    public void Rgba_CommaForm_PercentAlphaWithNumberChannels_Parses()
    {
        // The alpha is not a channel: CSS Color Level 4 allows a percentage alpha either way.
        AssertArgb(Parse("rgba(0, 127, 0, 50%)"), 128, 0, 127, 0);
    }

    [Fact]
    public void Rgb_OutOfRangeValues_AreClamped()
    {
        AssertArgb(Parse("rgb(300, -20, 0)"), 255, 255, 0, 0);
        AssertArgb(Parse("rgba(120%, 0%, 0%, 150%)"), 255, 255, 0, 0);
        AssertArgb(Parse("rgba(0, 0, 0, 1.5)"), 2, 0, 0, 0);
    }

    [Fact]
    public void Rgb_FractionalChannels_Round()
    {
        var color = Parse("rgb(12.6, 0.4, 254.5)");

        AssertArgb(color, 255, 13, 0, 254);
    }

    [Theory]
    [InlineData("rgb(1, 2)")]
    [InlineData("rgb(1, 2, 3, 4, 5)")]
    [InlineData("rgb(a, b, c)")]
    [InlineData("rgb(1, 2, 3")]
    [InlineData("rgb(1, 2, 3 / 0.5)")]
    [InlineData("rgb(1, 2,, 3)")]
    public void Rgb_MalformedArgumentLists_Throw(string text)
    {
        Assert.Throws<SvgException>(() => Parse(text));
    }

    [Fact]
    public void Fill_WithPercentageRgbaOnAnElement_KeepsColorAndAlpha()
    {
        var doc = SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <rect id="r1" x="0" y="0" width="50" height="50" fill="rgba(83.5294%, 36.8627%, 0.0000%, 50.0000%)" />
            </svg>
            """);

        var rect = doc.GetElementById<SvgRectangle>("r1");
        Assert.NotNull(rect);
        var fill = Assert.IsType<SvgColorServer>(rect.Fill);
        AssertArgb(fill.ColorValue, 128, 213, 94, 0);
    }

    [Fact]
    public void Color_WithPercentageRgbaOnAGroup_ReachesCurrentColorChildren()
    {
        // The exact shape LilyPond writes: a <g color="rgba(...)"> wrapping fill="currentColor".
        var doc = SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <g fill="currentColor" color="black">
                <g id="g1" color="rgba(0.0000%, 0.0000%, 0.0000%, 0.0000%)">
                  <rect id="r1" x="0" y="0" width="50" height="50" fill="currentColor" />
                </g>
              </g>
            </svg>
            """);

        var group = doc.GetElementById<SvgGroup>("g1");
        Assert.NotNull(group);
        var color = Assert.IsType<SvgColorServer>(group.Color);
        Assert.Equal(0, color.ColorValue.A);
    }

    [Theory]
    [InlineData("RGB(0%, 50%, 0%)", 255, 0, 128, 0)]
    [InlineData("Rgb(1, 2, 3)", 255, 1, 2, 3)]
    [InlineData("RGBA(1, 2, 3, 0.5)", 128, 1, 2, 3)]
    [InlineData("HSL(120, 100%, 25%)", 255, 0, 128, 0)]
    [InlineData("HSLA(120, 100%, 25%, 0.5)", 128, 0, 128, 0)]
    public void ColorFunction_NameInAnotherCase_Parses(string text, int a, int r, int g, int b)
    {
        AssertArgb(Parse(text), a, r, g, b);
    }

    [Theory]
    [InlineData("hsl(0, 100%, 25%)", 128, 0, 0)]
    [InlineData("hsl(360, 100%, 25%)", 128, 0, 0)]
    [InlineData("hsl(480, 100%, 25%)", 0, 128, 0)]
    [InlineData("hsl(999, 100%, 25%)", 83, 0, 128)]
    [InlineData("hsl(-240, 100%, 25%)", 0, 128, 0)]
    [InlineData("hsl(-0.00000000000001, 100%, 25%)", 128, 0, 0)]
    public void Hsl_HueOutsideTheCircle_WrapsAround(string text, int r, int g, int b)
    {
        AssertArgb(Parse(text), 255, r, g, b);
    }

    [Theory]
    [InlineData("hsl(120deg, 100%, 25%)")]
    [InlineData("hsl(133.3333333grad, 100%, 25%)")]
    [InlineData("hsl(2.0943951rad, 100%, 25%)")]
    [InlineData("hsl(0.33333333TURN 100% 25%)")]
    public void Hsl_HueWithAnAngleUnit_Parses(string text)
    {
        AssertArgb(Parse(text), 255, 0, 128, 0);
    }

    [Theory]
    [InlineData("hsl(120, 200%, 25%)", 0, 128, 0)]
    [InlineData("hsl(120, -5%, 25%)", 64, 64, 64)]
    [InlineData("hsl(120, 100%, 120%)", 255, 255, 255)]
    [InlineData("hsl(120, 100%, -1%)", 0, 0, 0)]
    public void Hsl_SaturationAndLightnessOutOfRange_AreClamped(string text, int r, int g, int b)
    {
        AssertArgb(Parse(text), 255, r, g, b);
    }

    [Theory]
    [InlineData("hsla(120, 100%, 25%, 0.5)", 128)]
    [InlineData("hsl(120, 100%, 25%, 0.5)", 128)]
    [InlineData("hsla(120, 100%, 25%, 50%)", 128)]
    [InlineData("hsl(120 100% 25% / 0.5)", 128)]
    [InlineData("hsl(120 100% 25%/50%)", 128)]
    [InlineData("hsla(120, 100%, 25%, 0)", 0)]
    [InlineData("hsla(120, 100%, 25%, -1)", 0)]
    [InlineData("hsla(120, 100%, 25%, 2)", 255)]
    public void Hsl_FourthValue_IsTheAlpha(string text, int a)
    {
        AssertArgb(Parse(text), a, 0, 128, 0);
    }

    [Theory]
    [InlineData("hsl(120, 100%, 25%)")]
    [InlineData("hsl(120 100% 25%)")]
    [InlineData("hsl(120, 100, 25)")]
    [InlineData("hsl(120\n100%\r\n25%)")]
    [InlineData("hsl(120, 100%, 25%, x)")]
    public void Hsl_FormsWithoutAnAlpha_AreOpaque(string text)
    {
        AssertArgb(Parse(text), 255, 0, 128, 0);
    }

    [Theory]
    [InlineData("hsl()")]
    [InlineData("hsl(120, 100%)")]
    [InlineData("hsl(a, b, c)")]
    [InlineData("hsl(120, 100%, 25%")]
    [InlineData("hsl(120 deg, 100%, 25%)")]
    [InlineData("hsl(120/100%/25%)")]
    public void Hsl_MalformedArgumentLists_Throw(string text)
    {
        Assert.Throws<SvgException>(() => Parse(text));
    }

    [Fact]
    public void Rgb_SpaceForm_LineBreaksSeparateTheValues()
    {
        AssertArgb(Parse("rgb(1\n2\r\n3)"), 255, 1, 2, 3);
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("stroke")]
    [InlineData("color")]
    public void ColorFunctions_InAttributeStyleAndStyleSheet_GiveTheSameColor(string property)
    {
        var doc = SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            $$"""
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <style>.c { {{property}}: HSLA(120, 100%, 25%, 0.5) }</style>
              <rect id="r1" {{property}}="HSLA(120, 100%, 25%, 0.5)" />
              <rect id="r2" style="{{property}}: HSLA(120, 100%, 25%, 0.5)" />
              <rect id="r3" class="c" />
            </svg>
            """);

        foreach (var id in new[] { "r1", "r2", "r3" })
        {
            var rect = doc.GetElementById<SvgRectangle>(id);
            var server = property switch { "fill" => rect.Fill, "stroke" => rect.Stroke, _ => rect.Color };
            AssertArgb(Assert.IsType<SvgColorServer>(server).ColorValue, 128, 0, 128, 0);
        }
    }

    [Fact]
    public void ColorFunctions_OnStopsAndFilterPrimitives_KeepColorAndAlpha()
    {
        var doc = SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <linearGradient id="lg"><stop id="s" stop-color="hsla(120, 100%, 25%, 0.5)" /></linearGradient>
              <filter id="f">
                <feFlood id="flood" flood-color="hsla(120, 100%, 25%, 0.5)" />
                <feDiffuseLighting id="light" lighting-color="hsla(120, 100%, 25%, 0.5)" />
              </filter>
            </svg>
            """);

        AssertArgb(Assert.IsType<SvgColorServer>(doc.GetElementById<SvgGradientStop>("s").StopColor).ColorValue, 128, 0, 128, 0);
        AssertArgb(Assert.IsType<SvgColorServer>(doc.GetElementById<SvgFlood>("flood").FloodColor).ColorValue, 128, 0, 128, 0);
        AssertArgb(Assert.IsType<SvgColorServer>(doc.GetElementById<SvgDiffuseLighting>("light").LightingColor).ColorValue, 128, 0, 128, 0);
    }
}
