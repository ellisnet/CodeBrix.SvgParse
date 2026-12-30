using System;
using System.IO;
using System.Linq;
using System.Text;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

// Cyclic and over-long references must resolve like an invalid reference (ignored where the cycle closes)
// instead of overflowing the stack. A regression in these tests ends the test process with a stack
// overflow - that is the defect they guard against and it cannot be turned into a normal failure.
public class SvgReferenceCycleTests
{
    private const string SvgOpen = """<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="200">""";

    private static SvgDocument Load(string body) => SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(SvgOpen + body + "</svg>");

    [Fact]
    public void LinearGradient_SelfReference_UsesOwnAndDefaultValues()
    {
        var doc = Load("""
            <linearGradient id="lg1" xlink:href="#lg1" x1="10">
              <stop offset="0" stop-color="white" />
              <stop offset="1" stop-color="black" />
            </linearGradient>
            <rect id="r1" width="160" height="160" fill="url(#lg1)" />
            """);

        var gradient = doc.GetElementById<SvgLinearGradientServer>("lg1");

        Assert.Equal(new SvgUnit(10f), gradient.X1);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 0f), gradient.Y1);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 100f), gradient.X2);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 0f), gradient.Y2);
        Assert.Equal(SvgCoordinateUnits.ObjectBoundingBox, gradient.GradientUnits);
        Assert.Equal(SvgGradientSpreadMethod.Pad, gradient.SpreadMethod);
        Assert.Null(gradient.GradientTransform);
        Assert.Equal(2, gradient.Stops.Count);
        Assert.Same(gradient, SvgDeferredPaintServer.TryGet<SvgLinearGradientServer>(gradient.InheritGradient, gradient));
    }

    [Fact]
    public void LinearGradient_TwoGradientCycle_TakesValuesFromTheOtherGradient()
    {
        var doc = Load("""
            <linearGradient id="lg1" xlink:href="#lg2" />
            <linearGradient id="lg2" xlink:href="#lg1" x2="50%" gradientUnits="userSpaceOnUse" />
            """);

        var first = doc.GetElementById<SvgLinearGradientServer>("lg1");
        var second = doc.GetElementById<SvgLinearGradientServer>("lg2");

        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), first.X2);
        Assert.Equal(SvgCoordinateUnits.UserSpaceOnUse, first.GradientUnits);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 0f), first.X1);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), second.X2);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 0f), second.Y2);
    }

    [Fact]
    public void LinearGradient_ThreeGradientCycle_FollowsTheChainUntilItCloses()
    {
        var doc = Load("""
            <linearGradient id="a" xlink:href="#b" />
            <linearGradient id="b" xlink:href="#c" x2="7" />
            <linearGradient id="c" xlink:href="#a" spreadMethod="reflect" gradientTransform="rotate(45)" />
            """);

        var a = doc.GetElementById<SvgLinearGradientServer>("a");
        var b = doc.GetElementById<SvgLinearGradientServer>("b");
        var c = doc.GetElementById<SvgLinearGradientServer>("c");

        Assert.Equal(new SvgUnit(7f), a.X2);
        Assert.Equal(SvgGradientSpreadMethod.Reflect, a.SpreadMethod);
        Assert.Equal("rotate(45, 0, 0)", a.GradientTransform.ToString());
        Assert.Equal(new SvgUnit(7f), c.X2);
        Assert.Equal(SvgGradientSpreadMethod.Reflect, b.SpreadMethod);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 0f), b.Y1);
    }

    [Fact]
    public void RadialGradient_SelfReference_UsesOwnAndDefaultValues()
    {
        var doc = Load("""
            <radialGradient id="rg1" xlink:href="#rg1" r="40%">
              <stop offset="0" stop-color="white" />
              <stop offset="1" stop-color="black" />
            </radialGradient>
            """);

        var gradient = doc.GetElementById<SvgRadialGradientServer>("rg1");

        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), gradient.CenterX);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), gradient.CenterY);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 40f), gradient.Radius);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), gradient.FocalX);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), gradient.FocalY);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 0f), gradient.FocalRadius);
        Assert.Equal(SvgCoordinateUnits.ObjectBoundingBox, gradient.GradientUnits);
        Assert.Equal(SvgGradientSpreadMethod.Pad, gradient.SpreadMethod);
        Assert.Null(gradient.GradientTransform);
        Assert.Equal(2, gradient.Stops.Count);
    }

    [Fact]
    public void RadialGradient_TwoGradientCycle_TakesValuesFromTheOtherGradient()
    {
        var doc = Load("""
            <radialGradient id="rg1" xlink:href="#rg2"><stop offset="0" stop-color="white" /></radialGradient>
            <radialGradient id="rg2" xlink:href="#rg1" cx="10" fr="5%"><stop offset="1" stop-color="black" /></radialGradient>
            """);

        var first = doc.GetElementById<SvgRadialGradientServer>("rg1");
        var second = doc.GetElementById<SvgRadialGradientServer>("rg2");

        Assert.Equal(new SvgUnit(10f), first.CenterX);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 5f), first.FocalRadius);
        Assert.Equal(new SvgUnit(10f), second.CenterX);
        Assert.Equal(new SvgUnit(10f), second.FocalX);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), second.FocalY);
    }

    [Fact]
    public void Gradient_CycleBetweenLinearAndRadial_SharedAttributesResolve()
    {
        var doc = Load("""
            <linearGradient id="lg" xlink:href="#rg" />
            <radialGradient id="rg" xlink:href="#lg" gradientUnits="userSpaceOnUse" />
            """);

        var linear = doc.GetElementById<SvgLinearGradientServer>("lg");
        var radial = doc.GetElementById<SvgRadialGradientServer>("rg");

        Assert.Equal(SvgCoordinateUnits.UserSpaceOnUse, linear.GradientUnits);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 100f), linear.X2);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), radial.Radius);
        Assert.Equal(SvgGradientSpreadMethod.Pad, radial.SpreadMethod);
    }

    [Fact]
    public void Gradient_ValidReference_StillInheritsAttributes()
    {
        var doc = Load("""
            <linearGradient id="base" x1="5" spreadMethod="repeat" gradientTransform="scale(2)">
              <stop offset="0" stop-color="red" />
            </linearGradient>
            <linearGradient id="derived" xlink:href="#base" y2="9" />
            """);

        var derived = doc.GetElementById<SvgLinearGradientServer>("derived");

        Assert.Equal(new SvgUnit(5f), derived.X1);
        Assert.Equal(new SvgUnit(9f), derived.Y2);
        Assert.Equal(SvgGradientSpreadMethod.Repeat, derived.SpreadMethod);
        Assert.Equal("scale(2)", derived.GradientTransform.ToString());
    }

    [Fact]
    public void Gradient_ReferenceChainAtTheLimit_IsFollowedToTheEnd()
    {
        var doc = Load(BuildRadialChain(SvgLimits.MaxReferenceChainLength));

        var first = doc.GetElementById<SvgRadialGradientServer>("g0");

        Assert.Equal(new SvgUnit(3f), first.FocalX);
    }

    [Fact]
    public void Gradient_ReferenceChainBeyondTheLimit_FallsBackToTheDefault()
    {
        var doc = Load(BuildRadialChain(SvgLimits.MaxReferenceChainLength + 1));

        var first = doc.GetElementById<SvgRadialGradientServer>("g0");
        var second = doc.GetElementById<SvgRadialGradientServer>("g1");

        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 50f), first.FocalX);
        Assert.Equal(new SvgUnit(3f), second.FocalX);
    }

    [Fact]
    public void CurrentColor_OnTheColorPropertyItself_InheritsTheParentColor()
    {
        var doc = Load("""
            <g color="red">
              <rect id="r1" color="currentColor" fill="currentColor" width="10" height="10" />
            </g>
            """);

        var rect = doc.GetElementById<SvgRectangle>("r1");
        var fill = SvgDeferredPaintServer.TryGet<SvgColorServer>(rect.Fill, rect);
        var color = SvgDeferredPaintServer.TryGet<SvgColorServer>(rect.Color, rect);

        Assert.Equal(SvgColor.Red, fill.ColorValue);
        Assert.Equal(SvgColor.Red, color.ColorValue);
    }

    [Fact]
    public void CurrentColor_OnTheColorPropertyWithNoColorAbove_ResolvesToBlack()
    {
        var doc = Load("""<rect id="r1" color="currentColor" fill="currentColor" width="10" height="10" />""");

        var rect = doc.GetElementById<SvgRectangle>("r1");
        var fill = SvgDeferredPaintServer.TryGet<SvgPaintServer>(rect.Fill, rect);

        // Black is the initial value of the color property.
        Assert.Equal(SvgColor.Black, Assert.IsType<SvgColorServer>(fill).ColorValue);
    }

    [Fact]
    public void StopColor_InheritThroughSeveralAncestors_ResolvesTheNearestColor()
    {
        var doc = Load("""
            <g stop-color="blue" stop-opacity="0.25">
              <linearGradient id="lg" stop-color="inherit" stop-opacity="inherit">
                <stop id="s1" offset="0" stop-color="inherit" stop-opacity="inherit" />
              </linearGradient>
            </g>
            """);

        var stop = doc.GetElementById<SvgGradientStop>("s1");

        Assert.Equal(SvgColor.Blue, Assert.IsType<SvgColorServer>(stop.StopColor).ColorValue);
        Assert.Equal(0.25f, stop.StopOpacity);
    }

    [Fact]
    public void CssImport_CycleBetweenStylesheets_AppliesEachStylesheet()
    {
        var folder = CreateTemporaryFolder();
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.css"), "@import url(b.css);\nrect { stroke: red; }");
            File.WriteAllText(Path.Combine(folder, "b.css"), "@import url(a.css);\nrect { fill: blue; }");
            var svgPath = Path.Combine(folder, "doc.svg");
            File.WriteAllText(svgPath, SvgOpen + """<style>@import url(a.css);</style><rect id="r1" width="10" height="10" /></svg>""");

            var doc = SvgDocumentCompatibilityLoader.Open<SvgDocument>(svgPath, new SvgOptions());
            var rect = doc.GetElementById<SvgRectangle>("r1");

            Assert.Equal(SvgColor.Blue, Assert.IsType<SvgColorServer>(rect.Fill).ColorValue);
            Assert.Equal(SvgColor.Red, Assert.IsType<SvgColorServer>(rect.Stroke).ColorValue);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void CssImport_ChainAtTheLimit_IsFollowedToTheEnd()
        => Assert.Equal(SvgColor.Blue, (LoadThroughImportChain(SvgLimits.MaxReferenceChainLength).Fill as SvgColorServer)?.ColorValue);

    [Fact]
    public void CssImport_ChainBeyondTheLimit_StopsImporting()
        => Assert.NotEqual(SvgColor.Blue, (LoadThroughImportChain(SvgLimits.MaxReferenceChainLength + 1).Fill as SvgColorServer)?.ColorValue);

    // s0.css imports s1.css ... and only the last stylesheet sets the fill.
    private static SvgRectangle LoadThroughImportChain(int stylesheets)
    {
        var folder = CreateTemporaryFolder();
        try
        {
            for (var i = 0; i < stylesheets; i++)
            {
                var content = i + 1 < stylesheets ? $"@import url(s{i + 1}.css);" : "rect { fill: blue; }";
                File.WriteAllText(Path.Combine(folder, $"s{i}.css"), content);
            }

            var svgPath = Path.Combine(folder, "doc.svg");
            File.WriteAllText(svgPath, SvgOpen + """<style>@import url(s0.css);</style><rect id="r1" width="10" height="10" /></svg>""");

            var doc = SvgDocumentCompatibilityLoader.Open<SvgDocument>(svgPath, new SvgOptions());
            return doc.GetElementById<SvgRectangle>("r1");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static string BuildRadialChain(int links)
    {
        // g0 -> g1 -> ... -> g{links}; only the last gradient sets fx.
        var builder = new StringBuilder();
        for (var i = 0; i < links; i++)
        {
            builder.Append($"""<radialGradient id="g{i}" xlink:href="#g{i + 1}" />""");
        }

        builder.Append($"""<radialGradient id="g{links}" fx="3" />""");
        return builder.ToString();
    }

    private static string CreateTemporaryFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "svgparse-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
