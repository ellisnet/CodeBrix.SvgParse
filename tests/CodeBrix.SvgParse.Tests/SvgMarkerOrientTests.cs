using System.Globalization;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgMarkerOrientTests
{
    private static SvgOrient ParseOrient(string value)
    {
        var doc = SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(
            $"""<svg xmlns="http://www.w3.org/2000/svg"><marker id="m1" orient="{value}" /></svg>""");

        return doc.GetElementById<SvgMarker>("m1").Orient;
    }

    [Theory]
    [InlineData("45deg", 45f)]
    [InlineData("40grad", 36f)]
    [InlineData("1.5rad", 85.94367f)]
    [InlineData("0.25turn", 90f)]
    [InlineData("-0.5TURN", -180f)]
    [InlineData(" 45DEG ", 45f)]
    [InlineData("1e2grad", 90f)]
    public void Orient_AngleWithAUnit_IsConvertedToDegrees(string value, float expected)
    {
        var orient = ParseOrient(value);

        Assert.False(orient.IsAuto);
        Assert.Equal(expected, orient.Angle, 0.0001f);
    }

    [Theory]
    [InlineData("45", 45f)]
    [InlineData("-22.5", -22.5f)]
    [InlineData(" .5 ", 0.5f)]
    [InlineData("1e2", 100f)]
    public void Orient_NumberWithoutAUnit_IsInDegrees(string value, float expected)
    {
        Assert.Equal(expected, ParseOrient(value).Angle);
    }

    [Theory]
    [InlineData("45px")]
    [InlineData("45 deg")]
    [InlineData("deg")]
    [InlineData("foo")]
    public void Orient_InvalidValue_IsIgnored(string value)
    {
        var orient = ParseOrient(value);

        Assert.False(orient.IsAuto);
        Assert.Equal(0f, orient.Angle);
    }

    [Fact]
    public void Orient_Keywords_StillParse()
    {
        Assert.True(ParseOrient("auto").IsAuto);
        Assert.True(ParseOrient("auto-start-reverse").IsAutoStartReverse);
    }

    [Fact]
    public void Orient_InACultureWithADecimalComma_ReadsTheDecimalPoint()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            Assert.Equal(22.5f, ParseOrient("22.5").Angle);
            Assert.Equal(22.5f, ParseOrient("22.5deg").Angle);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
