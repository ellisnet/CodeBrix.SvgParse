using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgCascadeTests
{
    private static SvgDocument[] Load(string content)
    {
        var svg = $"""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">{content}</svg>""";
        return new[] { SvgDocument.FromSvg<SvgDocument>(svg), SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg) };
    }

    private static void AssertFill(string expected, string content)
    {
        foreach (var doc in Load(content))
        {
            var fill = doc.GetElementById("r").Fill;
            Assert.Equal(expected, ReferenceEquals(fill, SvgPaintServer.NotSet) ? "not set" : Assert.IsType<SvgColorServer>(fill).ColorValue.GetKnownName());
        }
    }

    [Theory]
    [InlineData("""<style>rect { fill: green !important }</style><rect id="r" style="fill: red" />""")]
    [InlineData("""<style>rect { fill: green !important } #r { fill: red }</style><rect id="r" />""")]
    [InlineData("""<style>rect { fill: green !important }</style><rect id="r" fill="red" />""")]
    [InlineData("""<style>#r { fill: red !important }</style><rect id="r" style="fill: green !important" />""")]
    [InlineData("""<style>rect { fill: red !important } .a { fill: green !important }</style><rect id="r" class="a" />""")]
    [InlineData("""<style>.a { fill: green !important } rect { fill: red !important }</style><rect id="r" class="a" />""")]
    [InlineData("""<style>rect { fill: green !important; fill: red }</style><rect id="r" />""")]
    [InlineData("""<rect id="r" style="fill: green ! important; fill: red" />""")]
    [InlineData("""<style>rect { fill: green !IMPORTANT }</style><rect id="r" style="fill: red" />""")]
    [InlineData("""<rect id="r" style="fill: green!IMPORTANT; fill: red" />""")]
    [InlineData("""<style>rect { fill: green ! /* why */ Important; fill: red }</style><rect id="r" />""")]
    [InlineData("""<style>rect { FILL: green !important; fill: red }</style><rect id="r" />""")]
    public void Important_WinsOverEveryNormalDeclaration(string content)
    {
        AssertFill("green", content);
    }

    [Fact]
    public void Important_InAStyleAttribute_IsReadAsRawAttributeToo()
    {
        foreach (var doc in Load("""<rect id="r" mask="url(#a)" style="mask: url(#b) !important; mask: url(#c)" />"""))
        {
            Assert.True(doc.GetElementById("r").TryGetAttribute("mask", out var mask));
            Assert.Contains("#b", mask);
        }
    }

    [Theory]
    [InlineData("""<rect id="r" style="fill: green; fill: nonsense" />""")]
    [InlineData("""<rect id="r" fill="green" style="fill: nonsense" />""")]
    [InlineData("""<style>rect { fill: green; fill: oklch(60% 0.2 140) }</style><rect id="r" />""")]
    [InlineData("""<style>rect { fill: green } .a { fill: nonsense }</style><rect id="r" class="a" />""")]
    [InlineData("""<style>rect { fill: nonsense !important }</style><rect id="r" fill="red" style="fill: green" />""")]
    [InlineData("""<rect id="r" style="fill: red; fill: green" />""")]
    public void InvalidDeclaration_LeavesTheValidOneBelowIt(string content)
    {
        AssertFill("green", content);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("initial")]
    [InlineData("var(--missing)")]
    public void OnlyInvalidDeclarations_CountAsNotSet(string value)
    {
        AssertFill("not set", $"""<rect id="r" style="fill: {value}" />""");
    }

    [Theory]
    [InlineData("initial")]
    [InlineData("unset")]
    [InlineData("var(--missing)")]
    public void WordsForEveryProperty_AreNoReasonToFallBack(string value)
    {
        // They are valid, so the declaration below them does not come back.
        AssertFill("not set", $"""<rect id="r" fill="red" style="fill: {value}" />""");
    }

    [Fact]
    public void InvalidDeclaration_OfANumber_LeavesTheValidOneBelowIt()
    {
        foreach (var doc in Load("""<rect id="r" stroke-width="3" opacity="0.5" style="stroke-width: thick-ish; opacity: NaN" />"""))
        {
            Assert.Equal(new SvgUnit(3f), doc.GetElementById("r").StrokeWidth);
            Assert.Equal(0.5f, doc.GetElementById("r").Opacity);
        }
    }

    [Theory]
    [InlineData("""<style>rect, circle, ellipse, line, path { fill: red } .a { fill: green }</style><rect id="r" class="a" />""")]
    [InlineData("""<style>.a { fill: green } rect, .x, .y, .z { fill: red }</style><rect id="r" class="a" />""")]
    [InlineData("""<style>.a, #r { fill: green } .a.b { fill: red }</style><rect id="r" class="a b" />""")]
    [InlineData("""<style>circle::before, rect { fill: green }</style><rect id="r" />""")]
    public void SelectorList_EachMemberCountsForItself(string content)
    {
        AssertFill("green", content);
    }

    [Theory]
    [InlineData("""<style>rect:not(#x) { fill: green } rect.a.b { fill: red }</style><rect id="r" class="a b" />""")]
    [InlineData("""<style>rect:not(circle) { fill: red } rect.a { fill: green }</style><rect id="r" class="a" />""")]
    public void Not_HasTheSpecificityOfWhatItHolds(string content)
    {
        AssertFill("green", content);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public void NumberWords_AreInvalid(string word)
    {
        foreach (var doc in Load(
            $"""
            <rect id="r" opacity="{word}" stroke-width="{word}" stroke-miterlimit="{word}" transform="translate({word})" fill="rgb({word}, 0, 0)" stroke="hsl(0, {word}%, 50%)" />
            <marker id="m" orient="{word}" />
            <svg id="s" viewBox="0 0 {word} 10" />
            """))
        {
            var rect = doc.GetElementById("r");
            Assert.Equal(1f, rect.Opacity);
            Assert.Equal(new SvgUnit(1f), rect.StrokeWidth);
            Assert.Equal(4f, rect.StrokeMiterLimit);
            Assert.Null(rect.Transforms);
            Assert.Same(SvgPaintServer.NotSet, rect.Fill);
            Assert.Null(rect.Stroke);
            Assert.Equal(0f, doc.GetElementById<SvgMarker>("m").Orient.Angle);
            Assert.Equal(SvgViewBox.Empty, doc.GetElementById<SvgFragment>("s").ViewBox);
        }
    }

    [Theory]
    [InlineData("""<style>.a { mask: url(#b) }</style><rect id="r" class="a" />""")]
    [InlineData("""<style>.a { mask: url(#b) }</style><rect id="r" class="a" mask="url(#x)" />""")]
    [InlineData("""<style>.a { mask: url(#x) }</style><rect id="r" class="a" style="mask: url(#b)" />""")]
    [InlineData("""<style>.a { mask: url(#b) !important }</style><rect id="r" class="a" style="mask: url(#x)" />""")]
    public void PropertyWithoutAMember_IsReadFromWhereverTheCascadeSetsIt(string content)
    {
        foreach (var doc in Load(content))
        {
            Assert.True(doc.GetElementById("r").ContainsAttribute("mask"));
            Assert.True(doc.GetElementById("r").TryGetAttribute("mask", out var mask));
            Assert.Contains("#b", mask);
        }
    }

    [Theory]
    [InlineData("STOP-COLOR", "stop-color")]
    [InlineData("Mask", "mask")]
    [InlineData("PAINT-ORDER", "paint-order")]
    [InlineData("--Custom", "--Custom")]
    public void PropertyName_IgnoresCase_ExceptOfACustomProperty(string written, string name)
    {
        foreach (var doc in Load($$"""<style>rect { {{written}}: a }</style><rect id="r" /><rect id="s" style="{{written}}: a" />"""))
        {
            foreach (var id in new[] { "r", "s" })
            {
                Assert.True(doc.GetElementById(id).TryGetAttribute(name, out var value));
                Assert.Equal("a", value);
            }
        }
    }

    [Fact]
    public void PropertyNames_InCapitals_SetTheProperties()
    {
        foreach (var doc in Load(
            """
            <style>rect { FILL: green; STROKE-WIDTH: 3; CLIP-PATH: url(#c); SHAPE-RENDERING: crispEdges; FONT: BOLD 12PX SERIF }</style>
            <rect id="r" />
            <linearGradient><stop id="s" style="STOP-COLOR: green; Stop-Opacity: .5" /></linearGradient>
            """))
        {
            var rect = doc.GetElementById<SvgRectangle>("r");
            Assert.Equal(SvgColor.Green, Assert.IsType<SvgColorServer>(rect.Fill).ColorValue);
            Assert.Equal(new SvgUnit(3f), rect.StrokeWidth);
            Assert.NotNull(rect.ClipPath);
            Assert.Equal(SvgShapeRendering.CrispEdges, rect.ShapeRendering);
            Assert.Equal(new SvgUnit(SvgUnitType.Pixel, 12f), rect.FontSize);
            Assert.Equal(SvgFontWeight.Bold, rect.FontWeight);

            var stop = doc.GetElementById<SvgGradientStop>("s");
            Assert.Equal(SvgColor.Green, Assert.IsType<SvgColorServer>(stop.StopColor).ColorValue);
            Assert.Equal(0.5f, stop.StopOpacity);
        }
    }

    [Theory]
    [InlineData("""<text id="r" text-decoration="underline" />""", SvgTextDecoration.Underline)]
    [InlineData("""<text id="r" style="text-decoration: underline" />""", SvgTextDecoration.Underline)]
    [InlineData("""<style>text { text-decoration: underline }</style><text id="r" />""", SvgTextDecoration.Underline)]
    [InlineData("""<style>text { TEXT-DECORATION: UNDERLINE }</style><text id="r" />""", SvgTextDecoration.Underline)]
    [InlineData("""<text id="r" style="text-decoration: underline overline red" />""", SvgTextDecoration.Underline | SvgTextDecoration.Overline)]
    [InlineData("""<text id="r" style="text-decoration-line: line-through" />""", SvgTextDecoration.LineThrough)]
    [InlineData("""<text id="r" text-decoration="underline" style="text-decoration: none" />""", SvgTextDecoration.None)]
    [InlineData("""<text id="r" text-decoration="underline" style="text-decoration: red" />""", SvgTextDecoration.None)]
    public void TextDecoration_FromWhereverItComes_IsRead(string content, SvgTextDecoration expected)
    {
        // CSS 3 has text-decoration as a shorthand; what SVG calls by that name is the part for the lines.
        foreach (var doc in Load(content))
            Assert.Equal(expected, doc.GetElementById("r").TextDecoration);
    }

    [Theory]
    [InlineData("rect { fill: green } foo")]
    [InlineData("rect { fill: green; foo }")]
    [InlineData("rect { @media x { } fill: green }")]
    [InlineData("@media (min-width:) { rect { fill: red } } rect { fill: green }")]
    [InlineData("a,,b { fill: red } rect { fill: green }")]
    [InlineData("rect { fill: green } a,,rect { fill: red }")]
    [InlineData("rect { fill: green } rect, > a { fill: red }")]
    [InlineData("rect { fill: green } rect:not() { fill: red }")]
    [InlineData("rect { fill: green")]
    public void StyleSheetWithAnInvalidPart_LosesOnlyThatPart(string css)
    {
        AssertFill("green", $"""<style>{css.Replace(">", "&gt;")}</style><rect id="r" />""");
    }

    [Fact]
    public void AttributeSelector_DoesNotSeeWhatAStyleSheetHasSet()
    {
        AssertFill("not set", """<style>rect { mask: url(#b) } [mask] { fill: red }</style><rect id="r" />""");
        AssertFill("green", """<style>rect { mask: url(#b) } [mask] { fill: green }</style><rect id="r" mask="url(#c)" />""");
    }

    [Fact]
    public void Names_CanBeTheWordInherit()
    {
        foreach (var doc in Load("""<g id="outer"><rect id="inherit" /></g>"""))
        {
            Assert.IsType<SvgRectangle>(doc.GetElementById("inherit"));
            Assert.Equal("inherit", doc.GetElementById("inherit").ID);
        }
    }
}
