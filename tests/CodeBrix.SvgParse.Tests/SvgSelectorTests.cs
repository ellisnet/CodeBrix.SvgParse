using System.Linq;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgSelectorTests
{
    // The ids of the elements a rule with the selector reaches, in document order.
    private static string Match(string selector, bool compatibilityLoader)
    {
        var svg =
            $$"""
            <svg xmlns="http://www.w3.org/2000/svg" id="root" class="top">
              <style>{{selector.Replace(">", "&gt;")}} { stroke-width: 7 }</style>
              <g id="g1" class="x"><rect id="r1" /><circle id="c1" /><rect id="r2" class="k" /><g id="g2"><rect id="r3" /></g></g>
              <rect id="r4" class="m:n" />
              <svg id="n1"><rect id="r5" /></svg>
            </svg>
            """;
        var doc = compatibilityLoader
            ? SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg)
            : SvgDocument.FromSvg<SvgDocument>(svg);

        return string.Join(" ", new[] { "root", "g1", "r1", "c1", "r2", "g2", "r3", "r4", "n1", "r5" }
            .Where(id => doc.GetElementById(id).Attributes.ContainsKey("stroke-width")));
    }

    [Theory]
    [InlineData("svg", "root n1")]
    [InlineData("svg.top", "root")]
    [InlineData("svg, circle", "root c1 n1")]
    [InlineData("svg > rect", "r4 r5")]
    [InlineData("svg>rect", "r4 r5")]
    [InlineData("svg > svg > rect", "r5")]
    [InlineData("svg > g > rect", "r1 r2")]
    [InlineData("svg rect", "r1 r2 r3 r4 r5")]
    [InlineData("svg svg rect", "r5")]
    [InlineData("svg > g + rect", "r4")]
    [InlineData("svg#root > rect", "r4")]
    [InlineData(":root", "root")]
    [InlineData(":root > rect", "r4")]
    [InlineData(":ROOT > rect", "r4")]
    [InlineData("svg:root rect", "r1 r2 r3 r4 r5")]
    public void Selector_WithTheDocumentElement_Matches(string selector, string expected)
    {
        Assert.Equal(expected, Match(selector, compatibilityLoader: true));
        Assert.Equal(expected, Match(selector, compatibilityLoader: false));
    }

    [Theory]
    [InlineData("g > rect", "r1 r2 r3")]
    [InlineData("g > g > rect", "r3")]
    [InlineData("rect + circle", "c1")]
    [InlineData("circle ~ rect", "r2")]
    [InlineData("#root > rect", "r4")]
    [InlineData("g.x > rect:first-child", "r1")]
    [InlineData("rect", "r1 r2 r3 r4 r5")]
    [InlineData("rect:root", "")]
    [InlineData("svg:hover", "")]
    [InlineData("SVG > rect", "")]
    [InlineData("rect:nth-child(1 of .k)", "")]
    [InlineData("rect:first-of-type", "")]
    public void Selector_WithoutTheDocumentElement_MatchesAsBefore(string selector, string expected)
    {
        Assert.Equal(expected, Match(selector, compatibilityLoader: true));
        Assert.Equal(expected, Match(selector, compatibilityLoader: false));
    }

    [Theory]
    [InlineData("rect:not(#r1)", "r2 r3 r4 r5")]
    [InlineData("rect:not(.k)", "r1 r3 r4 r5")]
    [InlineData("rect:not([id=r1])", "r2 r3 r4 r5")]
    [InlineData("rect:not(#r1):not(.k)", "r3 r4 r5")]
    [InlineData("rect:not(#r1, .k)", "r3 r4 r5")]
    [InlineData("rect:NOT(.k)", "r1 r3 r4 r5")]
    [InlineData("rect:not(.m\\:n)", "r1 r2 r3 r5")]
    [InlineData(".m\\:n", "r4")]
    [InlineData("g:not(#g2) > rect", "r1 r2")]
    [InlineData("g > *:not(rect)", "c1 g2")]
    [InlineData("svg > :not(g)", "r4 n1 r5")]
    [InlineData("rect:not(:first-child)", "r2 r4")]
    public void Not_LeavesOutWhatItNames(string selector, string expected)
    {
        Assert.Equal(expected, Match(selector, compatibilityLoader: true));
        Assert.Equal(expected, Match(selector, compatibilityLoader: false));
    }

    // The children of g1 are r1, c1, r2, g2.
    [Theory]
    [InlineData("#g1 > :nth-child(1)", "r1")]
    [InlineData("#g1 > :nth-child(2)", "c1")]
    [InlineData("#g1 > :nth-child(0)", "")]
    [InlineData("#g1 > :nth-child(odd)", "r1 r2")]
    [InlineData("#g1 > :nth-child(even)", "c1 g2")]
    [InlineData("#g1 > :nth-child(2n)", "c1 g2")]
    [InlineData("#g1 > :nth-child(3n+1)", "r1 g2")]
    [InlineData("#g1 > :nth-child(n+3)", "r2 g2")]
    [InlineData("#g1 > :nth-child(-n+2)", "r1 c1")]
    [InlineData("#g1 > :nth-last-child(1)", "g2")]
    [InlineData("#g1 > :nth-last-child(even)", "r1 r2")]
    [InlineData("#g1 > rect:nth-child(3)", "r2")]
    [InlineData("#g1 > rect:nth-of-type(1)", "r1")]
    [InlineData("#g1 > rect:nth-of-type(2)", "r2")]
    [InlineData("#g1 > rect:nth-of-type(even)", "r2")]
    [InlineData("#g1 > rect:nth-last-of-type(1)", "r2")]
    public void Nth_CountsFromOne(string selector, string expected)
    {
        Assert.Equal(expected, Match(selector, compatibilityLoader: true));
        Assert.Equal(expected, Match(selector, compatibilityLoader: false));
    }

    [Fact]
    public void DashMatch_MatchesTheValueOrItsPrefixBeforeADash()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg"><style>[lang|=en] { stroke-width: 7 } .b { stroke-width: 9 }</style>
            <rect id="a" lang="en" /><rect id="b" lang="en-US" /><rect id="c" lang="x-en" /><rect id="d" lang="eng" />
            <rect id="e" class="a
              b" /></svg>
            """);

        Assert.Equal("a b", string.Join(" ", new[] { "a", "b", "c", "d" }.Where(id => doc.GetElementById(id).Attributes.ContainsKey("stroke-width"))));

        // The names of a class are separated by any white space.
        Assert.Equal(new SvgUnit(9f), doc.GetElementById("e").StrokeWidth);
    }

    [Theory]
    [InlineData("svg { width: 100%; height: 3cm; fill: green }", "24")]
    [InlineData(":root { width: 100%; fill: green }", "24")]
    [InlineData("svg.top { width: 100%; fill: green }", "24")]
    [InlineData(".top { width: 100%; fill: green }", "100%")]
    [InlineData("#doc { width: 100%; fill: green }", "100%")]
    [InlineData("svg, .top { width: 100%; fill: green }", "100%")]
    [InlineData("* { width: 100%; fill: green }", "100%")]
    public void SizeOfTheDocument_IsNotChangedByARuleThatNamesTheElement(string rule, string width)
    {
        // Such rules are written for the web page around the document. The other declarations apply, and rules that
        // reach the document by class, id or * keep the effect they have.
        var svg = $"""<svg xmlns="http://www.w3.org/2000/svg" id="doc" class="top" width="24" height="24"><style>{rule}</style></svg>""";

        foreach (var doc in new[] { SvgDocument.FromSvg<SvgDocument>(svg), SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg) })
        {
            Assert.Equal(width, doc.Width.ToString());
            Assert.Equal("24", doc.Height.ToString());
            Assert.Equal(SvgColor.Green, Assert.IsType<SvgColorServer>(doc.Fill).ColorValue);
        }
    }

    [Fact]
    public void SizeOfANestedSvg_IsStillSetByAStyleSheet()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(
            """<svg xmlns="http://www.w3.org/2000/svg" width="24"><style>svg { width: 7 }</style><svg id="n" width="5" /></svg>""");

        Assert.Equal("24", doc.Width.ToString());
        Assert.Equal("7", doc.GetElementById<SvgFragment>("n").Width.ToString());
    }

    private sealed class DerivedDocument : SvgDocument
    {
    }

    [Fact]
    public void Selector_WithADerivedDocumentClass_MatchesTheDocumentElement()
    {
        var doc = SvgDocument.FromSvg<DerivedDocument>(
            """<svg xmlns="http://www.w3.org/2000/svg"><style>svg > rect { fill: green }</style><rect id="r1" /></svg>""");

        var fill = Assert.IsType<SvgColorServer>(doc.GetElementById<SvgRectangle>("r1").Fill);

        Assert.Equal(SvgColor.Green, fill.ColorValue);
    }
}
