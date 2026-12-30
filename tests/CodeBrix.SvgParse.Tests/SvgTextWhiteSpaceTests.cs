using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgTextWhiteSpaceTests
{
    private const string Start =
        """<!DOCTYPE svg [<!ENTITY sp " "><!ENTITY e "E">]><svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink">""";

    // Every way a document can be loaded.
    private static (string Name, SvgDocument Document)[] LoadEverywhere(string svg)
    {
        var bytes = Encoding.UTF8.GetBytes(svg);
        var path = Path.Combine(Path.GetTempPath(), "svgparse-space-" + Guid.NewGuid().ToString("N") + ".svg");
        File.WriteAllBytes(path, bytes);
        try
        {
            var dom = new XmlDocument { PreserveWhitespace = true };
            dom.LoadXml(svg);
            return new[]
            {
                ("string", SvgDocument.FromSvg<SvgDocument>(svg)),
                ("path", SvgDocument.Open(path)),
                ("stream", SvgDocument.Open<SvgDocument>(new MemoryStream(bytes))),
                ("reader", SvgDocument.Open<SvgDocument>(CreateReader(svg))),
                ("XmlDocument", SvgDocument.Open(dom)),
                ("compatibility string", SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg)),
                ("compatibility path", SvgDocumentCompatibilityLoader.Open<SvgDocument>(path, new SvgOptions())),
                ("compatibility stream", SvgDocumentCompatibilityLoader.Open<SvgDocument>(new MemoryStream(bytes), new SvgOptions())),
                ("compatibility reader", SvgDocumentCompatibilityLoader.Open<SvgDocument>(CreateReader(svg))),
            };
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static XmlReader CreateReader(string svg)
    {
        return XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse });
    }

    // name[...] for an element with nodes, name{...} for one with children only, and the pieces of text in quotation marks.
    private static string Describe(SvgElement element)
    {
        if (element.Nodes.Count > 0)
        {
            var nodes = element.Nodes
                .Select(node => node is SvgElement child ? Describe(child) : "'" + node.Content.Replace("\n", "\\n") + "'")
                .Where(node => node != "''"); // an XmlDocument has an empty node for the place of an entity
            return element.ElementName + "[" + string.Join(" ", nodes) + "]";
        }

        return element.Children.Count == 0
            ? element.ElementName
            : element.ElementName + "{" + string.Join(" ", element.Children.Select(Describe)) + "}";
    }

    [Theory]
    // White space alone inside an a element.
    [InlineData("<text>C<a> </a>C</text>", "text['C' a[' '] 'C']")]
    [InlineData("<text>I<a> <tspan>I</tspan></a></text>", "text['I' a[' ' tspan['I']]]")]
    [InlineData("<text><a><tspan>I</tspan> </a>I</text>", "text[a[tspan['I'] ' '] 'I']")]
    [InlineData("<text>A<a>\n  <tspan>B</tspan>\n</a>C</text>", "text['A' a['\\n  ' tspan['B'] '\\n'] 'C']")]
    [InlineData("<text><tspan>A<a> </a>B</tspan></text>", "text{tspan['A' a[' '] 'B']}")]
    [InlineData("<text><textPath xlink:href='#p'>A<a> </a>B</textPath></text>", "text{textPath['A' a[' '] 'B']}")]
    [InlineData("<text>A<a><a> </a></a>B</text>", "text['A' a{a[' ']} 'B']")]
    [InlineData("<text>A<a><tspan> </tspan></a>B</text>", "text['A' a{tspan[' ']} 'B']")]
    [InlineData("<a> <text>A<a> </a>B</text> </a>", "a{text['A' a[' '] 'B']}")]
    // In and between the text elements.
    [InlineData("<text>C<tspan> </tspan>C</text>", "text['C' tspan[' '] 'C']")]
    [InlineData("<text><tspan>A</tspan> <tspan>B</tspan></text>", "text[tspan['A'] ' ' tspan['B']]")]
    [InlineData("<text><a>A</a> <a>B</a></text>", "text[a['A'] ' ' a['B']]")]
    [InlineData("<text>A<tref xlink:href='#t'/> <tref xlink:href='#t'> </tref></text>", "text['A' tref ' ' tref[' ']]")]
    [InlineData("<text>A<altGlyph xlink:href='#g'> </altGlyph>B</text>", "text['A' altGlyph[' '] 'B']")]
    [InlineData("<text><altGlyph>A<a> </a>B</altGlyph></text>", "text{altGlyph['A' a[' '] 'B']}")]
    [InlineData("<text> </text>", "text[' ']")]
    // Beside what is no text.
    [InlineData("<text>A<!-- x --> <!-- y -->B</text>", "text['A' ' ' 'B']")]
    [InlineData("<text>A<a><!-- x --> <!-- y --></a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text>A<a><?x y?> </a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text>A<a><![CDATA[ ]]></a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text>A<a>&#32;</a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text>A<a>&sp;</a>B</text>", "text['A' a[' '] 'B']")]
    // xml:space, on the element, inherited, and set back.
    [InlineData("<text>A<a xml:space='preserve'> </a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text xml:space='preserve'>A<a> </a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text xml:space='preserve'>A<a xml:space='default'> </a>B</text>", "text['A' a[' '] 'B']")]
    [InlineData("<text xml:space='preserve'>A<tspan xml:space='default'> </tspan>B</text>", "text['A' tspan[' '] 'B']")]
    public void WhiteSpaceInText_StandingAlone_IsKept(string content, string expected)
    {
        foreach (var (name, document) in LoadEverywhere(Start + content.Replace("\\n", "\n") + "</svg>"))
            Assert.Equal((name, expected), (name, Describe(document.Children.Single())));
    }

    [Theory]
    [InlineData("<a> <rect/> <circle/> </a>", "a{rect circle}")]
    [InlineData("<a> </a>", "a")]
    [InlineData("<g> <rect/> </g>", "g{rect}")]
    [InlineData("<a> <g> <a> </a> </g> </a>", "a{g{a}}")]
    [InlineData("<switch> <a> </a> </switch>", "switch{a}")]
    [InlineData("<font> <glyph> <a> </a> </glyph> </font>", "font{glyph{a}}")]
    [InlineData("<altGlyph> </altGlyph>", "altGlyph")]
    // The content of what stands in text without being text.
    [InlineData("<text>A<title> </title><desc> </desc>B</text>", "text['A' title desc 'B']")]
    [InlineData("<text>A<title>x<a> </a></title>B</text>", "text['A' title['x' a] 'B']")]
    [InlineData("<text>A<set attributeName='x'> </set>B</text>", "text['A' set 'B']")]
    [InlineData("<text>A<foo> </foo>B</text>", "text['A' foo 'B']")]
    [InlineData("<text>A<x:y xmlns:x='u'> <a> </a></x:y>B</text>", "text['A' y{a} 'B']")]
    // An a in a tspan that stands in no text.
    [InlineData("<g><tspan>A<a> </a></tspan></g>", "g{tspan['A' a]}")]
    public void WhiteSpaceOutsideText_StandingAlone_IsNoContent(string content, string expected)
    {
        foreach (var (name, document) in LoadEverywhere(Start + content + "</svg>"))
            Assert.Equal((name, expected), (name, Describe(document.Children.Single())));
    }

    [Fact]
    public void WhiteSpaceOutsideText_WithPreserve_IsContentAsBefore()
    {
        foreach (var (name, document) in LoadEverywhere(Start + "<g xml:space='preserve'> <a> <rect/> </a> </g></svg>"))
            Assert.Equal((name, "g[' ' a[' ' rect ' '] ' ']"), (name, Describe(document.Children.Single())));
    }

    [Fact]
    public void Content_OfAnAnchorInText_IncludesTheWhiteSpace()
    {
        foreach (var (_, document) in LoadEverywhere(Start + "<text>I<a> <tspan>I</tspan></a></text></svg>"))
        {
            Assert.Equal(" I", document.Descendants().OfType<SvgAnchor>().Single().Content);
            Assert.Equal("I I", document.Descendants().OfType<SvgText>().Single().Content);
        }
    }

    [Theory]
    [InlineData("<text><tspan>A</tspan> <tspan>B</tspan></text>", 3, "A B")]
    [InlineData("<text><tspan>A</tspan><tspan>B</tspan></text>", 0, null)]
    [InlineData("<text> </text>", 1, " ")]
    public void NodesAndContent_OfATextWithElements_CountTheWhiteSpace(string content, int nodes, string expected)
    {
        foreach (var (name, document) in LoadEverywhere(Start + content + "</svg>"))
        {
            var text = document.Children.Single();
            Assert.Equal((name, nodes, expected), (name, text.Nodes.Count, text.Content));
        }
    }

    [Theory]
    [InlineData("<text>C<a> </a>C</text>")]
    [InlineData("<text>I<a> <tspan>I</tspan></a></text>")]
    [InlineData("<text>C<tspan> </tspan>C</text>")]
    [InlineData("<text><tspan>A</tspan> <tspan>B</tspan></text>")]
    // Without white space none may come in: the writer indents.
    [InlineData("<text><tspan>A</tspan><tspan>B</tspan></text>")]
    [InlineData("<text><a><tspan>A</tspan><tspan>B</tspan></a></text>")]
    [InlineData("<text><tspan><tspan>A</tspan><tspan>B</tspan></tspan></text>")]
    [InlineData("<text>A<tref xlink:href=\"#t\" />B</text>")]
    [InlineData("<text><tref xlink:href=\"#t\" /><tspan>B</tspan></text>")]
    public void Write_TextElement_HasTheWhiteSpaceOfTheSource(string content)
    {
        foreach (var (name, document) in LoadEverywhere(Start + "<g>" + content + "</g></svg>"))
        {
            Assert.Contains(content, document.GetXML());

            var again = SvgDocument.FromSvg<SvgDocument>(document.GetXML());
            Assert.Equal((name, Describe(document)), (name, Describe(again)));
        }
    }

    [Fact]
    public void Write_TextElementBuiltInCode_IsNotIndented()
    {
        var text = new SvgText();
        text.Children.Add(new SvgTextSpan { Content = "A" });
        text.Children.Add(new SvgTextSpan { Content = "B" });
        text.Children[0].Nodes.Add(new SvgContentNode { Content = "A" });
        text.Children[1].Nodes.Add(new SvgContentNode { Content = "B" });
        var document = new SvgDocument();
        document.Children.Add(text);

        Assert.Contains("<text><tspan>A</tspan><tspan>B</tspan></text>", document.GetXML());

        using var target = new StringWriter();
        using (var writer = new XmlTextWriter(target) { Formatting = Formatting.Indented })
            document.Write(writer);

        Assert.Contains("<text><tspan>A</tspan><tspan>B</tspan></text>", target.ToString());
        Assert.Contains(Environment.NewLine + "  <text>", target.ToString());
    }

    [Fact]
    public void DeepCopy_OfText_KeepsTheWhiteSpace()
    {
        var document = SvgDocument.FromSvg<SvgDocument>(Start + "<text>I<a> <tspan>I</tspan></a></text></svg>");

        Assert.Equal(Describe(document), Describe(document.DeepCopy()));
    }
}
