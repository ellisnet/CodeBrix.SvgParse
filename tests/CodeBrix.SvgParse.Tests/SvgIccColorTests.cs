using CodeBrix.SvgParse;
using CodeBrix.SvgParse.FilterEffects;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgIccColorTests
{
    private static SvgDocument Load(string content)
    {
        return SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            $"""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">{content}</svg>""");
    }

    private static SvgPaintServer Fill(string value)
    {
        return Load($"""<g color="green"><rect id="r" fill="{value}" /></g>""").GetElementById("r").Fill;
    }

    private static string Hex(SvgPaintServer server, SvgElement owner = null)
    {
        return SvgDeferredPaintServer.TryGet<SvgColorServer>(server, owner).ColorValue.ToHex();
    }

    [Theory]
    [InlineData("green icc-color(acmecmyk, 0.11, 0.48, 0.83, 0.00)", "#008000")]
    [InlineData("#008000 icc-color(a,1,2)", "#008000")]
    [InlineData("#080 icc-color(a 1 2)", "#008800")]
    [InlineData("rgb(0, 128, 0) icc-color(a, 1)", "#008000")]
    [InlineData("rgb(0, 128, 0)icc-color(a, 1)", "#008000")]
    [InlineData("rgba(0, 128, 0, 0.5) icc-color(a, 1)", "#00800080")]
    [InlineData("hsl(120, 100%, 25%) ICC-COLOR( a , -1 , .5e1 )", "#008000")]
    public void Fill_ColorWithAnIccPart_IsTheSrgbColorInFront(string value, string expected)
    {
        Assert.Equal(expected, Hex(Fill(value)));
    }

    [Fact]
    public void Fill_CurrentColorWithAnIccPart_IsTheCurrentColor()
    {
        var doc = Load("""<g color="green"><rect id="r" fill="currentColor icc-color(a, 1)" /></g>""");
        var rect = doc.GetElementById("r");

        Assert.Equal("#008000", Hex(rect.Fill, rect));
    }

    [Theory]
    [InlineData("green icc-color(a, 1")]
    [InlineData("green icc-color()")]
    [InlineData("green icc-color(a)")]
    [InlineData("green icc-color(a,, 1)")]
    [InlineData("green icc-color(a, x)")]
    [InlineData("green icc-color(a, 1) x")]
    [InlineData("none icc-color(a, 1)")]
    [InlineData("icc-color(a, 1)")]
    [InlineData("nonsense icc-color(a, 1)")]
    public void Fill_MalformedIccPart_MakesTheWholeValueInvalid(string value)
    {
        Assert.Same(SvgPaintServer.NotSet, Fill(value));
    }

    [Fact]
    public void Fill_ReferenceWithAFallbackWithAnIccPart_KeepsBoth()
    {
        // The gradient is used where it exists, and the color in front of icc-color() where it does not.
        var doc = Load(
            """
            <linearGradient id="lg" />
            <rect id="r1" fill="url(#lg) green icc-color(a, 1)" />
            <rect id="r2" fill="url(#missing) green icc-color(a, 1)" />
            """);

        foreach (var (id, expected) in new[] { ("r1", "lg"), ("r2", null) })
        {
            var rect = doc.GetElementById(id);
            var fill = Assert.IsType<SvgDeferredPaintServer>(rect.Fill);

            Assert.Equal(expected, SvgDeferredPaintServer.TryGet<SvgLinearGradientServer>(fill, rect)?.ID);
            Assert.Equal("#008000", Hex(fill.FallbackServer));
        }
    }

    [Fact]
    public void OtherColorProperties_WithAnIccPart_UseTheSrgbColor()
    {
        const string value = "green icc-color(a, 1, 2)";
        var doc = Load(
            $$"""
            <style>.sheet { fill: {{value}} }</style>
            <rect id="r" stroke="{{value}}" color="{{value}}" style="fill: {{value}}" />
            <rect id="sheet" class="sheet" />
            <linearGradient><stop id="stop" stop-color="{{value}}" /></linearGradient>
            <filter>
              <feFlood id="flood" flood-color="{{value}}" />
              <feDiffuseLighting id="light" lighting-color="{{value}}" />
            </filter>
            """);

        var rect = doc.GetElementById("r");
        Assert.Equal("#008000", Hex(rect.Fill));
        Assert.Equal("#008000", Hex(rect.Stroke));
        Assert.Equal("#008000", Hex(rect.Color));
        Assert.Equal("#008000", Hex(doc.GetElementById("sheet").Fill));
        Assert.Equal("#008000", Hex(doc.GetElementById<SvgGradientStop>("stop").StopColor));
        Assert.Equal("#008000", Hex(doc.GetElementById<SvgFlood>("flood").FloodColor));
        Assert.Equal("#008000", Hex(doc.GetElementById<SvgDiffuseLighting>("light").LightingColor));
    }
}
