using System;
using System.IO;
using System.Linq;
using System.Text;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

// Deep trees must neither overflow the stack in this library's own code nor be rejected below
// SvgLimits.MaxElementNestingDepth. The code-built trees here are far deeper than a loadable document,
// so the operations that used to recurse once per level are exercised well past the old breaking point.
public class SvgNestingLimitTests
{
    private const int CodeBuiltDepth = 5000;

    [Fact]
    public void FromSvg_NestingAtTheLimit_Loads()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(BuildNestedSvg(SvgLimits.MaxElementNestingDepth));

        Assert.NotNull(doc.GetElementById("deepest"));
    }

    [Fact]
    public void FromSvg_NestingBeyondTheLimit_ThrowsSvgException()
        => Assert.Throws<SvgException>(() => SvgDocument.FromSvg<SvgDocument>(BuildNestedSvg(SvgLimits.MaxElementNestingDepth + 1)));

    [Fact]
    public void CompatibilityLoader_NestingAtTheLimit_Loads()
    {
        var doc = SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(BuildNestedSvg(SvgLimits.MaxElementNestingDepth));

        Assert.NotNull(doc.GetElementById("deepest"));
    }

    [Fact]
    public void CompatibilityLoader_NestingBeyondTheLimit_ThrowsSvgException()
        => Assert.Throws<SvgException>(() => SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(BuildNestedSvg(SvgLimits.MaxElementNestingDepth + 1)));

    [Fact]
    public void Open_NestingBeyondTheLimitFromAStream_ThrowsSvgException()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(BuildNestedSvg(SvgLimits.MaxElementNestingDepth + 1)));

        Assert.Throws<SvgException>(() => SvgDocument.Open<SvgDocument>(stream));
    }

    [Fact]
    public void LoadedDocumentAtTheLimit_CopiesAndWrites()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(BuildNestedSvg(SvgLimits.MaxElementNestingDepth));

        var copy = (SvgDocument)doc.DeepCopy();
        var xml = copy.GetXML();

        Assert.NotNull(copy.GetElementById("deepest"));
        Assert.Contains("deepest", xml);
    }

    [Fact]
    public void DeepTreeBuiltInCode_InheritedAttributeAndOwnerDocument_Resolve()
    {
        var doc = BuildDeepDocument(CodeBuiltDepth, out var deepest);

        Assert.Same(doc, deepest.OwnerDocument);
        Assert.Equal(SvgColor.Red, Assert.IsType<SvgColorServer>(deepest.Fill).ColorValue);
    }

    [Fact]
    public void DeepCopy_TreeBuiltInCode_CopiesEveryLevel()
    {
        var doc = BuildDeepDocument(CodeBuiltDepth, out _);

        var copy = doc.DeepCopy();

        Assert.Equal(doc.Descendants().Count(), copy.Descendants().Count());
        Assert.Equal("deepest", copy.Descendants().Last().ID);
    }

    [Fact]
    public void FlushStyles_TreeBuiltInCode_AppliesStylesAtEveryLevel()
    {
        var doc = BuildDeepDocument(CodeBuiltDepth, out var deepest);
        deepest.AddStyle("stroke-width", "7", 0);

        doc.FlushStyles(true);

        Assert.Equal(new SvgUnit(7f), deepest.StrokeWidth);
    }

    [Fact]
    public void FindSvgElementsOf_TreeBuiltInCode_FindsEveryLevel()
    {
        var doc = BuildDeepDocument(CodeBuiltDepth, out var deepest);

        Assert.Equal(CodeBuiltDepth + 1, doc.Children.FindSvgElementsOf<SvgGroup>().Count());
        Assert.Same(deepest, doc.Children.FindSvgElementOf<SvgRectangle>());
    }

    [Fact]
    public void FindSvgElementsOf_MixedTree_KeepsTheUpstreamOrder()
    {
        // The upstream order: a collection's own matches first, then each child's collection in turn.
        var doc = SvgDocument.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg">
              <g id="a"><g id="a1"><rect id="ra" /></g><rect id="rb" /></g>
              <rect id="rc" />
              <g id="b"><rect id="rd" /></g>
            </svg>
            """);

        var rects = doc.Children.FindSvgElementsOf<SvgRectangle>().Select(r => r.ID).ToArray();

        Assert.Equal(new[] { "rc", "rb", "ra", "rd" }, rects);
        Assert.Equal("rc", doc.Children.FindSvgElementOf<SvgRectangle>().ID);
    }

    [Fact]
    public void Write_TreeBuiltInCodeDeeperThanTheLimit_ThrowsInvalidOperationException()
    {
        var doc = BuildDeepDocument(SvgLimits.MaxElementNestingDepth, out _);

        Assert.Throws<InvalidOperationException>(() => doc.GetXML());
    }

    [Fact]
    public void DeepCopy_Document_KeepsIdsMixedContentAndStops()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg">
              <defs>
                <linearGradient id="lg"><stop offset="0" stop-color="red" /><stop offset="1" stop-color="blue" /></linearGradient>
              </defs>
              <g id="outer"><g id="inner"><text id="t">a<tspan id="s">b</tspan>c</text></g></g>
            </svg>
            """);

        var copy = (SvgDocument)doc.DeepCopy();
        var text = copy.GetElementById<SvgText>("t");

        Assert.NotSame(doc.GetElementById("t"), text);
        Assert.NotNull(copy.GetElementById("inner"));
        Assert.Equal(2, copy.GetElementById<SvgLinearGradientServer>("lg").Stops.Count);
        Assert.Equal(3, text.Nodes.Count);
        Assert.Same(text.Children[0], text.Nodes[1]);
        Assert.Equal("a", text.Nodes[0].Content);
        Assert.Equal("c", text.Nodes[2].Content);
    }

    [Fact]
    public void ChildrenAdd_ElementIntoItself_ThrowsInvalidOperationException()
    {
        var group = new SvgGroup();

        Assert.Throws<InvalidOperationException>(() => group.Children.Add(group));
    }

    [Fact]
    public void ChildrenAdd_AncestorIntoDescendant_ThrowsInvalidOperationException()
    {
        var outer = new SvgGroup();
        var inner = new SvgGroup();
        outer.Children.Add(inner);

        Assert.Throws<InvalidOperationException>(() => inner.Children.Add(outer));
        Assert.Empty(inner.Children);
    }

    [Fact]
    public void EnsureValidId_ManyElementsSharingAnId_GetSequentialSuffixes()
    {
        var doc = new SvgDocument();
        for (var i = 0; i < 3000; i++)
        {
            doc.Children.Add(new SvgGroup { ID = "a" });
        }

        Assert.Equal("a", doc.Children[0].ID);
        Assert.Equal("a#2999", doc.Children[2999].ID);
    }

    [Fact]
    public void Glyph_OutsideAFont_ReportsDefaultsInsteadOfThrowing()
    {
        var doc = SvgDocument.FromSvg<SvgDocument>(
            """
            <svg xmlns="http://www.w3.org/2000/svg">
              <glyph id="g" horiz-adv-x="300" />
              <font id="f" vert-adv-y="5"><glyph id="inside" /></font>
            </svg>
            """);

        var glyph = doc.GetElementById<SvgGlyph>("g");
        var font = doc.GetElementById<SvgFont>("f");

        Assert.Equal(300f, glyph.HorizAdvX);
        Assert.Equal(0f, glyph.VertAdvY);
        Assert.Equal(5f, font.VertAdvY);
        Assert.Equal(0f, font.VertOriginY);
        Assert.Equal(5f, doc.GetElementById<SvgGlyph>("inside").VertAdvY);
    }

    [Fact]
    public void TryGetAttribute_AttributeStoredAsNull_ReturnsTrueWithNull()
    {
        var rect = new SvgRectangle();
        rect.Attributes["fill"] = null;

        var found = rect.TryGetAttribute("fill", out var value);

        Assert.True(found);
        Assert.Null(value);
    }

    // <svg> + (depth - 2) nested <g> + <rect id="deepest"> = depth elements on the deepest path.
    private static string BuildNestedSvg(int depth)
    {
        var groups = depth - 2;
        var builder = new StringBuilder("""<svg xmlns="http://www.w3.org/2000/svg">""");
        builder.Insert(builder.Length, "<g>", groups);
        builder.Append("""<rect id="deepest" width="1" height="1" />""");
        builder.Insert(builder.Length, "</g>", groups);
        return builder.Append("</svg>").ToString();
    }

    // document > red-filled group > (depth) nested groups > rect "deepest"
    private static SvgDocument BuildDeepDocument(int depth, out SvgRectangle deepest)
    {
        var doc = new SvgDocument();
        SvgElement current = new SvgGroup { Fill = new SvgColorServer(SvgColor.Red) };
        doc.Children.Add(current);
        for (var i = 0; i < depth; i++)
        {
            var group = new SvgGroup();
            current.Children.Add(group);
            current = group;
        }

        deepest = new SvgRectangle { ID = "deepest" };
        current.Children.Add(deepest);
        return doc;
    }
}
