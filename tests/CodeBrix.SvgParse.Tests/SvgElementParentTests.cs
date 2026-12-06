using System;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgElementParentTests
{
    private static SvgDocument Load(string body)
        => SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>("""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">""" + body + "</svg>");

    [Fact]
    public void WithTemporaryParent_DuringTheCall_InheritsThroughTheTemporaryParent()
    {
        var doc = Load("""<defs><rect id="r" width="1" height="1" /></defs><g id="host" fill="blue" />""");
        var rect = doc.GetElementById<SvgRectangle>("r");
        var host = doc.GetElementById("host");
        var originalParent = rect.Parent;

        var fillDuringCall = rect.WithTemporaryParent(host, () => rect.Fill);

        Assert.Equal(SvgColor.Blue, Assert.IsType<SvgColorServer>(fillDuringCall).ColorValue);
        Assert.Same(originalParent, rect.Parent);
        Assert.DoesNotContain(rect, host.Children);
    }

    [Fact]
    public void WithTemporaryParent_FactoryThrows_RestoresTheParent()
    {
        var doc = Load("""<rect id="r" /><g id="host" />""");
        var rect = doc.GetElementById("r");
        var originalParent = rect.Parent;

        Assert.Throws<InvalidCastException>(() => rect.WithTemporaryParent<int>(doc.GetElementById("host"), () => throw new InvalidCastException()));
        Assert.Same(originalParent, rect.Parent);
    }

    [Fact]
    public void WithTemporaryParent_DescendantAsParent_ThrowsInvalidOperationException()
    {
        // A <use> that references its own ancestor would make the ancestor its own grandparent.
        var doc = Load("""<g id="g"><use id="u" href="#g" /></g>""");
        var group = doc.GetElementById("g");
        var use = doc.GetElementById("u");

        Assert.Throws<InvalidOperationException>(() => group.WithTemporaryParent(use, () => group.Fill));
        Assert.Same(doc, group.Parent);
    }

    [Fact]
    public void WithTemporaryParent_NullArguments_ThrowArgumentNullException()
    {
        var rect = new SvgRectangle();

        Assert.Throws<ArgumentNullException>(() => rect.WithTemporaryParent<int>(null, () => 1));
        Assert.Throws<ArgumentNullException>(() => rect.WithTemporaryParent<int>(new SvgGroup(), null));
    }

    [Fact]
    public void SetDetachedParent_DetachedElement_InheritsWithoutBecomingAChild()
    {
        var doc = Load("""<a id="link" fill="purple" />""");
        var anchor = doc.GetElementById("link");
        var span = new SvgTextSpan();

        span.SetDetachedParent(anchor);

        Assert.Same(anchor, span.Parent);
        Assert.Same(doc, span.OwnerDocument);
        Assert.Equal(SvgColor.Purple, Assert.IsType<SvgColorServer>(span.Fill).ColorValue);
        Assert.Empty(anchor.Children);
    }

    [Fact]
    public void SetDetachedParent_Null_DetachesTheElement()
    {
        var span = new SvgTextSpan();
        span.SetDetachedParent(new SvgGroup());

        span.SetDetachedParent(null);

        Assert.Null(span.Parent);
    }

    [Fact]
    public void SetDetachedParent_ElementThatIsAChild_ThrowsInvalidOperationException()
    {
        var doc = Load("""<rect id="r" /><g id="g" />""");

        Assert.Throws<InvalidOperationException>(() => doc.GetElementById("r").SetDetachedParent(doc.GetElementById("g")));
    }

    [Fact]
    public void SetDetachedParent_ParentInsideTheElement_ThrowsInvalidOperationException()
    {
        var outer = new SvgGroup();
        var inner = new SvgGroup();
        outer.Children.Add(inner);

        Assert.Throws<InvalidOperationException>(() => outer.SetDetachedParent(inner));
    }
}
