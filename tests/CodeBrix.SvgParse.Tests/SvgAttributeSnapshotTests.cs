using System;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgAttributeSnapshotTests
{
    private static SvgDocument Load(string body)
        => SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>("""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">""" + body + "</svg>");

    [Fact]
    public void CaptureAttribute_AttributeTheElementSets_IsPresentWithItsValue()
    {
        var circle = Load("""<circle id="c" r="5" />""").GetElementById<SvgCircle>("c");

        var snapshot = circle.CaptureAttribute("r");

        Assert.True(snapshot.IsPresent);
        Assert.Same(circle, snapshot.Element);
        Assert.Equal("r", snapshot.AttributeName);
        Assert.Equal(new SvgUnit(5f), Assert.IsType<SvgUnit>(snapshot.Value));
        Assert.Equal("5", snapshot.Text);
    }

    [Fact]
    public void CaptureAttribute_AttributeTheElementDoesNotSet_IsNotPresent()
    {
        var circle = Load("""<g fill="green"><circle id="c" r="5" /></g>""").GetElementById<SvgCircle>("c");

        var snapshot = circle.CaptureAttribute("fill");

        Assert.False(snapshot.IsPresent);
        Assert.Null(snapshot.Value);
        Assert.Null(snapshot.Text);
    }

    [Fact]
    public void CaptureAttribute_NullName_ThrowsArgumentNullException()
        => Assert.Throws<ArgumentNullException>(() => new SvgCircle().CaptureAttribute(null));

    [Fact]
    public void RestoreAttribute_AfterAnOverride_PutsTheOriginalInstanceBack()
    {
        var rect = Load("""<rect id="r" width="10" height="10" fill="red" />""").GetElementById<SvgRectangle>("r");
        var original = rect.Fill;
        var snapshot = rect.CaptureAttribute("fill");

        rect.TrySetAnimationValue("fill", "blue");
        Assert.Equal(SvgColor.Blue, Assert.IsType<SvgColorServer>(rect.Fill).ColorValue);
        rect.RestoreAttribute(snapshot);

        Assert.Same(original, rect.Fill);
    }

    [Fact]
    public void RestoreAttribute_PropertyWithABackingField_RestoresTheGeometry()
    {
        var circle = Load("""<circle id="c" r="5" />""").GetElementById<SvgCircle>("c");
        var radius = circle.CaptureAttribute("r");
        var centerX = circle.CaptureAttribute("cx");

        circle.TrySetAnimationValue("r", "12");
        circle.TrySetAnimationValue("cx", "30");
        circle.RestoreAttribute(radius);
        circle.RestoreAttribute(centerX);

        Assert.Equal(new SvgUnit(5f), circle.Radius);
        Assert.Equal(new SvgUnit(0f), circle.CenterX);
        Assert.False(circle.ContainsAttribute("cx"));
        Assert.DoesNotContain("cx=", circle.GetXML());
        Assert.Contains("r=\"5\"", circle.GetXML());
    }

    [Fact]
    public void RestoreAttribute_AttributeThatWasInherited_InheritsAgain()
    {
        var rect = Load("""<g fill="green"><rect id="r" width="10" height="10" /></g>""").GetElementById<SvgRectangle>("r");
        var snapshot = rect.CaptureAttribute("fill");

        rect.TrySetAnimationValue("fill", "blue");
        rect.RestoreAttribute(snapshot);

        Assert.False(rect.ContainsAttribute("fill"));
        Assert.Equal(SvgColor.Green, Assert.IsType<SvgColorServer>(rect.Fill).ColorValue);
    }

    [Fact]
    public void RestoreAttribute_AfterClearAnimationValue_StillRestoresTheBackingField()
    {
        var circle = Load("""<circle id="c" />""").GetElementById<SvgCircle>("c");
        var snapshot = circle.CaptureAttribute("r");

        circle.TrySetAnimationValue("r", "12");
        circle.ClearAnimationValue("r");
        circle.RestoreAttribute(snapshot);

        Assert.Equal(new SvgUnit(0f), circle.Radius);
        Assert.False(circle.ContainsAttribute("r"));
    }

    [Fact]
    public void RestoreAttribute_CustomAttribute_RestoresAndRemoves()
    {
        var rect = Load("""<rect id="r" data-x="1" />""").GetElementById<SvgRectangle>("r");
        var present = rect.CaptureAttribute("data-x");
        var absent = rect.CaptureAttribute("data-y");

        rect.CustomAttributes["data-x"] = "2";
        rect.CustomAttributes["data-y"] = "3";
        rect.RestoreAttribute(present);
        rect.RestoreAttribute(absent);

        Assert.True(present.IsPresent);
        Assert.Equal("1", present.Text);
        Assert.Equal("1", rect.CustomAttributes["data-x"]);
        Assert.False(rect.CustomAttributes.ContainsKey("data-y"));
    }

    [Fact]
    public void RestoreAttribute_CalledTwice_LeavesTheSameState()
    {
        var circle = Load("""<circle id="c" r="5" />""").GetElementById<SvgCircle>("c");
        var snapshot = circle.CaptureAttribute("r");

        circle.TrySetAnimationValue("r", "12");
        circle.RestoreAttribute(snapshot);
        circle.RestoreAttribute(snapshot);

        Assert.Equal(new SvgUnit(5f), circle.Radius);
    }

    [Fact]
    public void RestoreAttribute_SnapshotFromAnotherElement_ThrowsArgumentException()
    {
        var doc = Load("""<circle id="a" r="5" /><circle id="b" r="6" />""");
        var snapshot = doc.GetElementById("a").CaptureAttribute("r");

        Assert.Throws<ArgumentException>(() => doc.GetElementById("b").RestoreAttribute(snapshot));
    }

    [Fact]
    public void RestoreAttribute_NullSnapshot_ThrowsArgumentNullException()
        => Assert.Throws<ArgumentNullException>(() => new SvgCircle().RestoreAttribute(null));

    [Fact]
    public void RestoreAttribute_Transform_RestoresTheTransformList()
    {
        var rect = Load("""<rect id="r" transform="translate(1,2)" />""").GetElementById<SvgRectangle>("r");
        var snapshot = rect.CaptureAttribute("transform");

        rect.TrySetAnimationValue("transform", "scale(3)");
        rect.RestoreAttribute(snapshot);

        Assert.Equal("translate(1, 2)", rect.Transforms.ToString());
    }

    [Fact]
    public void ClearAnimationValue_PropertyWithABackingField_OnlyRemovesTheAttribute()
    {
        // The documented difference from RestoreAttribute: the attribute is no longer set, but the property
        // keeps reporting the last value assigned.
        var circle = Load("""<circle id="c" r="5" />""").GetElementById<SvgCircle>("c");

        circle.TrySetAnimationValue("r", "12");
        var removed = circle.ClearAnimationValue("r");

        Assert.True(removed);
        Assert.False(circle.ContainsAttribute("r"));
        Assert.Equal(new SvgUnit(12f), circle.Radius);
    }
}
