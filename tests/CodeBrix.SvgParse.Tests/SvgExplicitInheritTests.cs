using CodeBrix.SvgParse;
using CodeBrix.SvgParse.FilterEffects;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgExplicitInheritTests
{
    private static SvgDocument Load(string content)
    {
        return SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            $"""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">{content}</svg>""");
    }

    private static SvgColor ColorOf(SvgPaintServer server)
    {
        return Assert.IsType<SvgColorServer>(server).ColorValue;
    }

    [Theory]
    [InlineData("""<filter flood-color="green"><feFlood id="e" flood-color="inherit" /></filter>""")]
    [InlineData("""<filter style="flood-color: green"><feFlood id="e" style="flood-color: inherit" /></filter>""")]
    [InlineData("""<style>.f { flood-color: green }</style><filter class="f" flood-color="red"><feFlood id="e" flood-color="inherit" /></filter>""")]
    [InlineData("""<g flood-color="green"><filter flood-color="inherit"><feFlood id="e" flood-color="inherit" /></filter></g>""")]
    public void FloodColor_Inherit_TakesTheValueOfTheParent(string content)
    {
        var flood = Load(content).GetElementById<SvgFlood>("e");

        Assert.Equal(SvgColor.Green, ColorOf(flood.FloodColor));
    }

    [Theory]
    [InlineData("""<filter flood-color="green"><feFlood id="e" /></filter>""")]
    [InlineData("""<g flood-color="green"><filter><feFlood id="e" flood-color="inherit" /></filter></g>""")]
    [InlineData("""<filter><feFlood id="e" flood-color="inherit" /></filter>""")]
    [InlineData("""<filter flood-color="nonsense"><feFlood id="e" flood-color="inherit" /></filter>""")]
    public void FloodColor_WithoutAnUnbrokenChainOfInherit_IsNotSet(string content)
    {
        // flood-color does not inherit by itself, so only the parent of an element that says "inherit" counts.
        var flood = Load(content).GetElementById<SvgFlood>("e");

        Assert.Same(SvgPaintServer.NotSet, flood.FloodColor);
    }

    [Fact]
    public void FloodColor_InheritOfCurrentColor_UsesTheColorOfThePrimitive()
    {
        var doc = Load(
            """
            <filter color="green" flood-color="currentColor"><feFlood id="e" flood-color="inherit" /></filter>
            <rect id="r" color="red" />
            """);

        // A renderer resolves the server against the filtered shape; its color must not count.
        var server = doc.GetElementById<SvgFlood>("e").FloodColor;
        var resolved = SvgDeferredPaintServer.TryGet<SvgPaintServer>(server, doc.GetElementById("r"));

        Assert.Equal(SvgColor.Green, ColorOf(resolved));
    }

    [Fact]
    public void LightingColor_Inherit_TakesTheValueOfTheParent()
    {
        var doc = Load(
            """
            <filter lighting-color="green">
              <feDiffuseLighting id="d" lighting-color="inherit" />
              <feSpecularLighting id="s" lighting-color="inherit" />
              <feDiffuseLighting id="n" />
            </filter>
            """);

        Assert.Equal(SvgColor.Green, ColorOf(doc.GetElementById<SvgDiffuseLighting>("d").LightingColor));
        Assert.Equal(SvgColor.Green, ColorOf(doc.GetElementById<SvgSpecularLighting>("s").LightingColor));
        Assert.Equal(SvgColor.White, ColorOf(doc.GetElementById<SvgDiffuseLighting>("n").LightingColor));
    }

    [Fact]
    public void Overflow_InheritFromAGroup_TakesTheValueOfTheGroup()
    {
        var doc = Load("""<g overflow="visible"><marker id="m" overflow="inherit" /><marker id="n" /></g>""");

        Assert.Equal(SvgOverflow.Visible, doc.GetElementById<SvgMarker>("m").Overflow);
        Assert.Equal(SvgOverflow.Hidden, doc.GetElementById<SvgMarker>("n").Overflow);
    }

    [Theory]
    [InlineData("""opacity="0.3" """, """opacity="inherit" """)]
    [InlineData("""style="opacity: 0.3" """, """style="opacity: inherit" """)]
    [InlineData("""opacity="0.3" """, """opacity="0.8" style="opacity: inherit" """)]
    public void Opacity_Inherit_TakesTheValueOfTheParent(string parent, string child)
    {
        var doc = Load($"<g {parent}><g id='e' {child} /><g id='n' /></g>");

        Assert.Equal(0.3f, doc.GetElementById("e").Opacity);
        Assert.Equal(1f, doc.GetElementById("n").Opacity);
    }

    [Fact]
    public void Opacity_InheritFromAParentWithoutOpacity_IsOpaque()
    {
        var doc = Load("""<g opacity="0.3"><g><g id="e" opacity="inherit" /></g></g>""");

        Assert.Equal(1f, doc.GetElementById("e").Opacity);
    }

    [Fact]
    public void Opacity_SetInCodeOverInherit_Wins()
    {
        var element = Load("""<g opacity="0.3"><g id="e" opacity="inherit" /></g>""").GetElementById("e");

        element.Opacity = 0.6f;

        Assert.Equal(0.6f, element.Opacity);
    }

    [Fact]
    public void Opacity_Inherit_SurvivesDeepCopyAndSerialization()
    {
        var doc = Load("""<g opacity="0.3"><g id="e" opacity="inherit"><rect width="1" height="1" /></g></g>""");

        var copy = (SvgDocument)doc.DeepCopy();
        var written = SvgDocument.FromSvg<SvgDocument>(doc.GetXML());

        Assert.Equal(0.3f, copy.GetElementById("e").Opacity);
        Assert.Equal(0.3f, written.GetElementById("e").Opacity);
    }

    [Fact]
    public void FloodOpacity_Inherit_TakesTheValueOfTheParent()
    {
        var doc = Load("""<filter flood-opacity="0.3"><feFlood id="e" flood-opacity="inherit" /><feFlood id="n" /></filter>""");

        Assert.Equal(0.3f, doc.GetElementById<SvgFlood>("e").FloodOpacity);
        Assert.Equal(1f, doc.GetElementById<SvgFlood>("n").FloodOpacity);
    }

    [Fact]
    public void StopColorAndOpacity_InheritFromAStyleSheetRuleOfAGroup_Resolve()
    {
        var doc = Load(
            """
            <style>.g { stop-color: green; stop-opacity: 0.3 }</style>
            <g class="g">
              <linearGradient stop-color="inherit" stop-opacity="inherit">
                <stop id="e" stop-color="inherit" stop-opacity="inherit" />
              </linearGradient>
            </g>
            """);

        var stop = doc.GetElementById<SvgGradientStop>("e");

        Assert.Equal(SvgColor.Green, ColorOf(stop.StopColor));
        Assert.Equal(0.3f, stop.StopOpacity);
    }

    [Fact]
    public void StopColor_InheritOfAnInvalidColor_FallsBackToBlack()
    {
        var doc = Load(
            """
            <g stop-color="nonsense">
              <linearGradient stop-color="inherit"><stop id="e" stop-color="inherit" /></linearGradient>
            </g>
            """);

        Assert.Equal(SvgColor.Black, ColorOf(doc.GetElementById<SvgGradientStop>("e").StopColor));
    }

    [Theory]
    [InlineData("""<linearGradient><stop id="e" stop-color="currentColor" /></linearGradient>""")]
    [InlineData("""<linearGradient><stop id="e" color="currentColor" stop-color="currentColor" /></linearGradient>""")]
    [InlineData("""<linearGradient stop-color="currentColor"><stop id="e" stop-color="inherit" /></linearGradient>""")]
    public void StopColor_CurrentColorWithoutAColor_IsBlack(string content)
    {
        var stop = Load(content).GetElementById<SvgGradientStop>("e");

        Assert.Equal(SvgColor.Black, SvgDeferredPaintServer.TryGet<SvgColorServer>(stop.StopColor, stop).ColorValue);
        Assert.Equal(SvgColor.Black, stop.GetColor(stop));
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("stroke")]
    public void CurrentColor_OfAShapeWithoutAColor_IsBlack(string property)
    {
        var rect = Load($"""<rect id="e" {property}="currentColor" />""").GetElementById("e");
        var server = property == "fill" ? rect.Fill : rect.Stroke;

        Assert.Equal(SvgColor.Black, SvgDeferredPaintServer.TryGet<SvgColorServer>(server, rect).ColorValue);
    }

    [Fact]
    public void GetColor_CurrentColorWithoutAColor_IsBlackForAnyParent()
    {
        var gradient = Load("""<linearGradient id="lg"><stop stop-color="currentColor" /></linearGradient>""")
            .GetElementById<SvgLinearGradientServer>("lg");

        Assert.Equal(SvgColor.Black, gradient.Stops[0].GetColor(gradient));
    }

    [Fact]
    public void StopColor_CurrentColorWithAColorAbove_StillUsesIt()
    {
        var doc = Load("""<g color="green"><linearGradient><stop id="e" stop-color="currentColor" /></linearGradient></g>""");

        var stop = doc.GetElementById<SvgGradientStop>("e");

        Assert.Equal(SvgColor.Green, SvgDeferredPaintServer.TryGet<SvgColorServer>(stop.StopColor, stop).ColorValue);
        Assert.Equal(SvgColor.Green, stop.GetColor(stop));
    }
}
