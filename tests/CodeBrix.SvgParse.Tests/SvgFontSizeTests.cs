using System;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgFontSizeTests
{
    private static SvgDocument Load(string content)
    {
        return SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            $"""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">{content}</svg>""");
    }

    [Theory]
    [InlineData("xx-small", 6.944444f)]
    [InlineData("x-small", 8.333333f)]
    [InlineData("small", 10f)]
    [InlineData("medium", 12f)]
    [InlineData("large", 14.4f)]
    [InlineData("x-large", 17.28f)]
    [InlineData("xx-large", 20.736f)]
    [InlineData(" Medium ", 12f)]
    public void FontSize_AbsoluteWord_DoesNotDependOnTheParent(string word, float expected)
    {
        var doc = Load($"""<g font-size="20"><text id="t1" font-size="{word}" /><text id="t2" style="font-size: {word}" /></g>""");

        foreach (var id in new[] { "t1", "t2" })
        {
            var size = doc.GetElementById(id).FontSize;
            Assert.Equal(SvgUnitType.User, size.Type);
            Assert.Equal(expected, size.Value, 0.0001f);
        }
    }

    [Theory]
    [InlineData("larger", 1.2f)]
    [InlineData("smaller", 1f / 1.2f)]
    public void FontSize_RelativeWord_IsAStepFromTheParent(string word, float expected)
    {
        var size = Load($"""<g font-size="40"><g id="e" font-size="{word}" /></g>""").GetElementById("e").FontSize;

        Assert.Equal(SvgUnitType.Em, size.Type);
        Assert.Equal(expected, size.Value, 0.0001f);
    }

    [Fact]
    public void FontSize_OnTheDocumentAndANestedSvg_ReadsTheWords()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(
            """<svg xmlns="http://www.w3.org/2000/svg" font-size="large"><svg id="n" font-size="larger" /></svg>""");

        Assert.Equal(new SvgUnit(SvgUnitType.User, 12f * 1.2f), doc.FontSize);
        Assert.Equal(new SvgUnit(SvgUnitType.Em, 1.2f), doc.GetElementById<SvgFragment>("n").FontSize);
    }

    [Fact]
    public void FontSize_LengthsAndPercentages_StillParse()
    {
        var doc = Load("""<text id="a" font-size="20" /><text id="b" font-size="80%" /><text id="c" font-size="1.5em" /><text id="d" font-size="12pt" />""");

        Assert.Equal(new SvgUnit(SvgUnitType.User, 20f), doc.GetElementById("a").FontSize);
        Assert.Equal(new SvgUnit(SvgUnitType.Percentage, 80f), doc.GetElementById("b").FontSize);
        Assert.Equal(new SvgUnit(SvgUnitType.Em, 1.5f), doc.GetElementById("c").FontSize);
        Assert.Equal(new SvgUnit(SvgUnitType.Point, 12f), doc.GetElementById("d").FontSize);
    }

    [Fact]
    public void Font_ShorthandWithAWord_SetsTheSize()
    {
        var doc = Load("""<text id="a" font="medium serif" /><text id="b" style="font: large serif" />""");

        Assert.Equal(new SvgUnit(SvgUnitType.User, 12f), doc.GetElementById("a").FontSize);
        Assert.Equal(new SvgUnit(SvgUnitType.User, 12f * 1.2f), doc.GetElementById("b").FontSize);
    }

    [Fact]
    public void Width_WithAWordOfFontSize_IsInvalid()
    {
        var doc = Load("""<rect id="r" width="medium" height="5" />""");

        Assert.False(doc.GetElementById("r").ContainsAttribute("width"));
        Assert.Throws<FormatException>(() => SvgUnitConverter.Parse("medium"));
    }
}
