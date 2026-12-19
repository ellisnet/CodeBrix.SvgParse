using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

// These tests change SvgDocument.EmitNamedColorsOnSerialization, which every new document
// reads, so they must not run while other tests are creating documents.
[CollectionDefinition(nameof(SvgNamedColorSerializationTests), DisableParallelization = true)]
public class SvgNamedColorSerializationCollection
{
}

[Collection(nameof(SvgNamedColorSerializationTests))]
public class SvgNamedColorSerializationTests
{
    private const string Svg =
        "<svg xmlns='http://www.w3.org/2000/svg'>" +
        "<rect fill='red' stroke='blue' color='lime'/>" +
        "<circle fill='url(#missing) red'/>" +
        "<linearGradient id='g'><stop offset='0' stop-color='red'/></linearGradient>" +
        "<filter id='f'><feFlood flood-color='red'/><feDiffuseLighting lighting-color='red'/></filter>" +
        "</svg>";

    private static readonly string[] Named =
    {
        "fill:red", "stroke:blue", "color=\"lime\"", "url(#missing) red",
        "stop-color=\"red\"", "flood-color=\"red\"", "lighting-color=\"red\""
    };

    private static readonly string[] Hex =
    {
        "fill:#ff0000", "stroke:#0000ff", "color=\"#00ff00\"", "url(#missing) #ff0000",
        "stop-color=\"#ff0000\"", "flood-color=\"#ff0000\"", "lighting-color=\"#ff0000\""
    };

    [Fact]
    public void GetXML_DocumentSettingEnabled_WritesColorNames()
    {
        var document = SvgDocument.FromSvg<SvgDocument>(Svg);
        document.EnableEmitNamedColorsOnSerialization = true;

        var xml = document.GetXML();

        Assert.All(Named, expected => Assert.Contains(expected, xml));
    }

    [Fact]
    public void GetXML_DocumentSettingDisabled_IgnoresLaterStaticChange()
    {
        var document = SvgDocument.FromSvg<SvgDocument>(Svg);
        var previous = SvgDocument.EmitNamedColorsOnSerialization;
        try
        {
            SvgDocument.EmitNamedColorsOnSerialization = true;

            var xml = document.GetXML();

            Assert.All(Hex, expected => Assert.Contains(expected, xml));
        }
        finally
        {
            SvgDocument.EmitNamedColorsOnSerialization = previous;
        }
    }

    [Fact]
    public void GetXML_StaticEnabledBeforeLoading_WritesColorNames()
    {
        var previous = SvgDocument.EmitNamedColorsOnSerialization;
        try
        {
            SvgDocument.EmitNamedColorsOnSerialization = true;

            var xml = SvgDocument.FromSvg<SvgDocument>(Svg).GetXML();

            Assert.All(Named, expected => Assert.Contains(expected, xml));
        }
        finally
        {
            SvgDocument.EmitNamedColorsOnSerialization = previous;
        }
    }

    [Fact]
    public void DeepCopy_Document_KeepsNamedColorSetting()
    {
        var document = SvgDocument.FromSvg<SvgDocument>(Svg);
        document.EnableEmitNamedColorsOnSerialization = true;

        var copy = (SvgDocument)document.DeepCopy<SvgDocument>();

        Assert.True(copy.EnableEmitNamedColorsOnSerialization);
        Assert.Contains("fill:red", copy.GetXML());
    }
}
