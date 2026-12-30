using System;
using System.Globalization;
using CodeBrix.SvgParse;
using CodeBrix.SvgParse.FilterEffects;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

// These tests change SvgDocument.CssCompliantColors, which every color that is parsed reads, so
// they must not run while other tests are parsing documents.
[CollectionDefinition(nameof(SvgCssCompliantColorsTests), DisableParallelization = true)]
public class SvgCssCompliantColorsCollection
{
}

[Collection(nameof(SvgCssCompliantColorsTests))]
public class SvgCssCompliantColorsTests
{
    private static T WithMode<T>(bool cssCompliant, Func<T> action)
    {
        var previous = SvgDocument.CssCompliantColors;
        try
        {
            SvgDocument.CssCompliantColors = cssCompliant;
            return action();
        }
        finally
        {
            SvgDocument.CssCompliantColors = previous;
        }
    }

    private static int ParseAlpha(bool cssCompliant, string color)
    {
        return WithMode(cssCompliant, () => ((SvgColor)new SvgColorConverter().ConvertFrom(null, CultureInfo.InvariantCulture, color)).A);
    }

    private static int AlphaOf(SvgPaintServer server)
    {
        return Assert.IsType<SvgColorServer>(server).ColorValue.A;
    }

    [Fact]
    public void CssCompliantColors_ByDefault_IsFalse()
    {
        Assert.False(SvgDocument.CssCompliantColors);
    }

    [Theory]
    [InlineData("rgba(255, 0, 0, 128)", 128)]
    [InlineData("rgba(0, 127, 0, 2)", 2)]
    [InlineData("rgba(0, 0, 0, 1.5)", 2)]
    [InlineData("rgba(255, 0, 0, 255)", 255)]
    [InlineData("rgba(255, 0, 0, 256)", 255)]
    [InlineData("rgb(0, 127, 0, 2)", 2)]
    [InlineData("rgb(0 127 0 / 2)", 2)]
    [InlineData("RGBA(0%, 50%, 0%, 2)", 2)]
    public void AlphaAboveOne_IsAByteByDefault_AndOpaqueInTheCssMode(string color, int byDefault)
    {
        Assert.Equal(byDefault, ParseAlpha(false, color));
        Assert.Equal(255, ParseAlpha(true, color));
    }

    [Theory]
    [InlineData("rgba(255, 0, 0, 0)", 0)]
    [InlineData("rgba(255, 0, 0, .25)", 64)]
    [InlineData("rgba(255, 0, 0, 0.5)", 128)]
    [InlineData("rgba(255, 0, 0, 1)", 255)]
    [InlineData("rgba(255, 0, 0, -1)", 0)]
    [InlineData("rgba(255, 0, 0, 50%)", 128)]
    [InlineData("rgba(255, 0, 0, 150%)", 255)]
    [InlineData("rgb(255, 0, 0)", 255)]
    [InlineData("hsla(120, 100%, 25%, 0.5)", 128)]
    [InlineData("hsla(120, 100%, 25%, 2)", 255)]
    [InlineData("#ff000080", 128)]
    [InlineData("transparent", 0)]
    public void OtherColors_AreTheSameInBothModes(string color, int alpha)
    {
        Assert.Equal(alpha, ParseAlpha(false, color));
        Assert.Equal(alpha, ParseAlpha(true, color));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 255)]
    public void AlphaAboveOne_WhereverAColorIsRead_FollowsTheMode(bool cssCompliant, int alpha)
    {
        const string svg =
            """
            <svg xmlns="http://www.w3.org/2000/svg">
              <style>.sheet { fill: rgba(0, 127, 0, 2) }</style>
              <rect id="attribute" fill="rgba(0, 127, 0, 2)" stroke="rgba(0, 127, 0, 2)" color="rgba(0, 127, 0, 2)" />
              <rect id="style" style="fill: rgba(0, 127, 0, 2)" />
              <rect id="sheet" class="sheet" />
              <rect id="fallback" fill="url(#missing) rgba(0, 127, 0, 2)" />
              <linearGradient><stop id="stop" stop-color="rgba(0, 127, 0, 2)" /></linearGradient>
              <filter flood-color="rgba(0, 127, 0, 2)">
                <feFlood id="flood" flood-color="rgba(0, 127, 0, 2)" />
                <feFlood id="inherited" flood-color="inherit" />
                <feDiffuseLighting id="light" lighting-color="rgba(0, 127, 0, 2)" />
              </filter>
            </svg>
            """;

        WithMode(cssCompliant, () =>
        {
            foreach (var doc in new[] { SvgDocument.FromSvg<SvgDocument>(svg), SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg) })
            {
                var rect = doc.GetElementById<SvgRectangle>("attribute");
                Assert.Equal(alpha, AlphaOf(rect.Fill));
                Assert.Equal(alpha, AlphaOf(rect.Stroke));
                Assert.Equal(alpha, AlphaOf(rect.Color));
                Assert.Equal(alpha, AlphaOf(doc.GetElementById("style").Fill));
                Assert.Equal(alpha, AlphaOf(doc.GetElementById("sheet").Fill));
                Assert.Equal(alpha, AlphaOf(Assert.IsType<SvgDeferredPaintServer>(doc.GetElementById("fallback").Fill).FallbackServer));
                Assert.Equal(alpha, AlphaOf(doc.GetElementById<SvgGradientStop>("stop").StopColor));
                Assert.Equal(alpha, AlphaOf(doc.GetElementById<SvgFlood>("flood").FloodColor));
                Assert.Equal(alpha, AlphaOf(doc.GetElementById<SvgFlood>("inherited").FloodColor));
                Assert.Equal(alpha, AlphaOf(doc.GetElementById<SvgDiffuseLighting>("light").LightingColor));

                rect.TrySetAnimationValue("fill", "rgba(0, 0, 127, 2)");
                Assert.Equal(alpha, AlphaOf(rect.Fill));
            }

            return true;
        });
    }

    private static string Read(bool cssCompliant, string color)
    {
        return WithMode(cssCompliant, () =>
        {
            try
            {
                return ((SvgColor)new SvgColorConverter().ConvertFrom(null, CultureInfo.InvariantCulture, color)).ToHex();
            }
            catch (SvgException)
            {
                return "invalid";
            }
        });
    }

    // Each is read by default and invalid in CSS.
    public static TheoryData<string, string> Tolerances => new()
    {
        // The separators of rgb().
        { "rgb(1/2/3)", "#010203" },
        { "rgb(1 2/3)", "#010203" },
        { "rgb(1 2 3 0.5)", "#01020380" },
        { "rgb(1 2 3 4)", "#01020304" },
        { "rgb(/1 2 3)", "#010203" },
        { "rgb(1 2 3 /)", "#010203" },
        { "rgb(1 2 3 // 0.5)", "#01020380" },

        // What stands around a function.
        { "rgbx(1, 2, 3)", "#010203" },
        { "rgb (1, 2, 3)", "#010203" },
        { "rgb/**/(1, 2, 3)", "#010203" },
        { "hslx(120, 100%, 25%)", "#008000" },
        { "hsl (120, 100%, 25%)", "#008000" },
        { "rgb(1, 2, 3) x", "#010203" },
        { "hsl(120, 100%, 25%) x", "#008000" },
        { "hsl(120, 100%, 25%) icc-color(a)", "#008000" },
        { "\u00A0red", "#ff0000" },

        // The percent signs of the comma form of hsl().
        { "hsl(120, 100, 25)", "#008000" },
        { "hsl(120, 100%, 25)", "#008000" },
        { "hsla(120, 100, 25%, 0.5)", "#00800080" },
        { "hsl(120, 100%%, 25%)", "#008000" },

        // Values hsl() cannot have, and its separators.
        { "hsl(120, 100%, 25%, x)", "#008000" },
        { "hsl(120, 100%, 25%, )", "#008000" },
        { "hsl(120, 100%, 25%, 1, 2)", "#008000" },
        { "hsl(120 100% 25% 1 2)", "#008000" },
        { "hsl(120,, 100%, 25%)", "#008000" },
        { "hsl(120 100%, 25%)", "#008000" },
        { "hsl(120 100% 25% 0.5)", "#00800080" },
        { "hsl(120, 100%, 25% / 0.5)", "#00800080" },
        { "hsl(120 100% 25% / x)", "#008000" },
        { "hsl(120 100% 25% /)", "#008000" },

        // White space in front of a percent sign.
        { "rgb(100 %, 0%, 0%)", "#ff0000" },

        // Numbers that end with a point.
        { "rgb(1., 2, 3)", "#010203" },
        { "rgb(100.%, 0%, 0%)", "#ff0000" },
        { "rgba(1, 2, 3, 1.)", "#010203" },
        { "hsl(120., 100%, 25%)", "#008000" },
        { "hsl(120, 100.%, 25%)", "#008000" },
        { "hsl(120.deg, 100%, 25%)", "#008000" },
        { "green icc-color(a, 1.)", "#008000" },
    };

    [Theory]
    [MemberData(nameof(Tolerances))]
    public void Tolerance_IsReadByDefault_AndInvalidInTheCssMode(string color, string byDefault)
    {
        Assert.Equal(byDefault, Read(false, color));
        Assert.Equal("invalid", Read(true, color));
    }

    [Theory]
    [MemberData(nameof(Tolerances))]
    public void Tolerance_InAnAttributeOrAStyle_IsDroppedInTheCssMode(string color, string byDefault)
    {
        var svg =
            $$"""
            <svg xmlns="http://www.w3.org/2000/svg">
              <style>#sheet { fill: {{color}} } #fallback { fill: blue; fill: {{color}} }</style>
              <g fill="blue">
                <rect id="attribute" fill="{{color}}" />
                <rect id="style" style="fill: {{color}}" />
                <rect id="sheet" />
                <rect id="fallback" fill="red" />
              </g>
            </svg>
            """;

        foreach (var cssCompliant in new[] { false, true })
        {
            WithMode(cssCompliant, () =>
            {
                foreach (var doc in new[] { SvgDocument.FromSvg<SvgDocument>(svg), SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg) })
                {
                    // An invalid color leaves the declaration below it, or the inherited value.
                    foreach (var id in new[] { "attribute", "style", "sheet", "fallback" })
                        Assert.Equal((id, cssCompliant ? "#0000ff" : byDefault), (id, HexOf(doc.GetElementById(id).Fill)));
                }

                return true;
            });
        }
    }

    [Theory]
    [InlineData("rgb(0, 128, 0")]
    [InlineData("hsl(120, 100%, 25%")]
    [InlineData("hsl(120, 100%, 25% ")]
    [InlineData("hsl(120 100% 25% / 1")]
    public void UnfinishedFunction_IsReadInTheCssModeOnly(string color)
    {
        // The end of the value closes the bracket in CSS; the block of a style attribute ends there too.
        var svg =
            $"""
            <svg xmlns="http://www.w3.org/2000/svg">
              <g fill="blue"><rect id="attribute" fill="{color}" /><rect id="style" style="stroke: red; fill: {color}" /></g>
            </svg>
            """;

        foreach (var cssCompliant in new[] { false, true })
        {
            foreach (var id in new[] { "attribute", "style" })
            {
                Assert.Equal(
                    (id, cssCompliant ? "#008000" : "#0000ff"),
                    (id, WithMode(cssCompliant, () => HexOf(SvgDocument.FromSvg<SvgDocument>(svg).GetElementById(id).Fill))));
            }
        }
    }

    [Fact]
    public void Tolerance_ReachedThroughInherit_IsDroppedInTheCssMode()
    {
        const string svg =
            """
            <svg xmlns="http://www.w3.org/2000/svg">
              <filter flood-color="rgbx(1, 2, 3)"><feFlood id="flood" flood-color="inherit" /></filter>
              <g stop-color="rgbx(1, 2, 3)"><linearGradient stop-color="inherit"><stop id="stop" stop-color="inherit" /></linearGradient></g>
            </svg>
            """;

        WithMode(false, () =>
        {
            var doc = SvgDocument.FromSvg<SvgDocument>(svg);
            Assert.Equal("#010203", HexOf(doc.GetElementById<SvgFlood>("flood").FloodColor));
            Assert.Equal("#010203", HexOf(doc.GetElementById<SvgGradientStop>("stop").StopColor));
            return true;
        });
        WithMode(true, () =>
        {
            var doc = SvgDocument.FromSvg<SvgDocument>(svg);
            Assert.Same(SvgPaintServer.NotSet, doc.GetElementById<SvgFlood>("flood").FloodColor);
            Assert.Equal("#000000", HexOf(doc.GetElementById<SvgGradientStop>("stop").StopColor));
            return true;
        });
    }

    // Everything CSS accepts, with what the default makes of it.
    [Theory]
    [InlineData("red", "#ff0000", "#ff0000")]
    [InlineData(" ReD\t", "#ff0000", "#ff0000")]
    [InlineData("#F00", "#ff0000", "#ff0000")]
    [InlineData("#ff000080", "#ff000080", "#ff000080")]
    [InlineData("rgb(1, 2, 3)", "#010203", "#010203")]
    [InlineData("RGBA( 1 ,2,3 )", "#010203", "#010203")]
    [InlineData("rgb(1,2,3,0.5)", "#01020380", "#01020380")]
    [InlineData("rgba(1, 2, 3, 50%)", "#01020380", "#01020380")]
    [InlineData("rgb(100%, 0%, 0%, .5)", "#ff000080", "#ff000080")]
    [InlineData("rgb(+1.5e1, -2, 300)", "#0f00ff", "#0f00ff")]
    [InlineData("rgb(1 2 3)", "#010203", "#010203")]
    [InlineData("rgb(1\n2\t3/50%)", "#01020380", "#01020380")]
    [InlineData("rgba(100% 0 0% / 1)", "#ff0000", "#ff0000")]
    [InlineData("rgb(100%0%0%)", "#ff0000", "invalid")]
    [InlineData("rgb(1+2+3)", "#010203", "invalid")]
    [InlineData("rgb(none 2 3 / none)", "#00020300", "invalid")]
    [InlineData("rgb(1, 2, 3", "#010203", "invalid")]
    [InlineData("rgb(1, /* two */ 2, 3) /**/", "#010203", "invalid")]
    [InlineData("/**/ red", "#ff0000", "invalid")]
    [InlineData("hsl(120, 100%, 25%)", "#008000", "#008000")]
    [InlineData("hsla(480, 100%, 25%, 0.5)", "#00800080", "#00800080")]
    [InlineData("hsl(120deg 100% 25% / 50%)", "#00800080", "#00800080")]
    [InlineData("hsl(120 100 25)", "#008000", "#008000")]
    [InlineData("hsl(120 100% 25)", "#008000", "#008000")]
    [InlineData("HSL(120.0DEG, 200%, 25%)", "#008000", "#008000")]
    [InlineData("hsl(none 100% 25%)", "#800000", "invalid")]
    [InlineData("green icc-color(a, 1, .5)", "#008000", "#008000")]
    [InlineData("rgb(0, 128, 0) icc-color(a 1 2)", "#008000", "#008000")]
    public void Color_IsReadAsCssHasItInTheCssMode(string color, string cssCompliant, string byDefault)
    {
        Assert.Equal(cssCompliant, Read(true, color));
        Assert.Equal(byDefault, Read(false, color));
    }

    [Theory]
    [InlineData("rgb(1, 2, 3%)")]
    [InlineData("rgb(1 2, 3)")]
    [InlineData("rgb(1, 2 3)")]
    [InlineData("rgb(1, 2, 3 / 0.5)")]
    [InlineData("rgb(none, 2, 3)")]
    [InlineData("rgb(1deg 2 3)")]
    [InlineData("rgb(1e 2 3)")]
    [InlineData("rgb(1px 2 3)")]
    [InlineData("rgb(1--2 3)")]
    [InlineData("rgb(1 2 3 / 0.5 / 0.5)")]
    [InlineData("rgb()")]
    [InlineData("rgb")]
    [InlineData("hsl(120%, 100%, 25%)")]
    [InlineData("hsl(120 deg, 100%, 25%)")]
    [InlineData("hsl(120, 100deg, 25%)")]
    [InlineData("re/**/d")]
    [InlineData("rgb(NaN, 2, 3)")]
    [InlineData("rgb(calc(1), 2, 3)")]
    [InlineData("ButtonFace")]
    [InlineData("")]
    public void InvalidColor_IsInvalidInBothModes(string color)
    {
        Assert.Equal("invalid", Read(false, color));
        Assert.Equal("invalid", Read(true, color));
    }

    [Theory]
    [InlineData("color")]
    [InlineData("stop-color")]
    [InlineData("flood-color")]
    [InlineData("lighting-color")]
    public void PropertyThatTakesAColor_RefusesAPaintInTheCssMode(string property)
    {
        var svg =
            $"""
            <svg xmlns="http://www.w3.org/2000/svg">
              <{ElementFor(property)} id="none" {property}="green" style="{property}: none" />
              <{ElementFor(property)} id="url" {property}="green" style="{property}: url(#x) red" />
            </svg>
            """;

        foreach (var id in new[] { "none", "url" })
        {
            Assert.NotEqual("#008000", WithMode(false, () => HexOf((SvgPaintServer)SvgDocument.FromSvg<SvgDocument>(svg).GetElementById(id).GetAnimationValue(property))));
            Assert.Equal("#008000", WithMode(true, () => HexOf((SvgPaintServer)SvgDocument.FromSvg<SvgDocument>(svg).GetElementById(id).GetAnimationValue(property))));
        }
    }

    [Theory]
    [InlineData("fill", "#000000")]
    [InlineData("color", "#000000")]
    [InlineData("stop-color", "#000000")]
    [InlineData("flood-color", "#000000")]
    [InlineData("lighting-color", "#ffffff")]
    [InlineData("stroke", "none")]
    public void Initial_IsTheInitialValueInTheCssMode(string property, string expected)
    {
        var svg =
            $"""
            <svg xmlns="http://www.w3.org/2000/svg"><g {property}="green"><{ElementFor(property)} id="e" {property}="initial" /></g></svg>
            """;

        var value = WithMode(true, () => (SvgPaintServer)SvgDocument.FromSvg<SvgDocument>(svg).GetElementById("e").GetAnimationValue(property));

        Assert.Equal(expected, ReferenceEquals(value, SvgPaintServer.None) ? "none" : HexOf(value));
    }

    [Theory]
    [InlineData("fill=''", "not set")]
    [InlineData("fill=' '", "not set")]
    [InlineData("fill='red' style='fill: url(#a) url(#b)'", "#0000ff")]
    [InlineData("fill='red' style='fill: url(#a) inherit'", "#0000ff")]
    public void PaintCssDoesNotHave_IsDroppedInTheCssMode(string attributes, string byDefault)
    {
        var svg = $"""<svg xmlns="http://www.w3.org/2000/svg"><g fill="blue"><rect id="r" {attributes} /></g></svg>""";

        string ReadFill()
        {
            var fill = SvgDocument.FromSvg<SvgDocument>(svg).GetElementById("r").Fill;
            return ReferenceEquals(fill, SvgPaintServer.NotSet) ? "not set" : HexOf(fill);
        }

        // By default an empty value hides the inherited paint, and a wrong fallback the declaration below it.
        Assert.Equal(byDefault, WithMode(false, ReadFill));
        Assert.Equal(attributes.Contains("red") ? "#ff0000" : "#0000ff", WithMode(true, ReadFill));
    }

    [Fact]
    public void Paint_InTheCssMode_StillTakesReferencesWithFallbacks()
    {
        const string svg =
            """
            <svg xmlns="http://www.w3.org/2000/svg">
              <rect id="a" fill="url(#g) rgb(0 128 0 / 50%)" />
              <rect id="b" fill="url(#g) none" />
              <rect id="c" fill="url(#g) currentColor" />
              <rect id="d" fill="none" />
            </svg>
            """;

        WithMode(true, () =>
        {
            var doc = SvgDocument.FromSvg<SvgDocument>(svg);
            Assert.Equal("#00800080", HexOf(((SvgDeferredPaintServer)doc.GetElementById("a").Fill).FallbackServer));
            Assert.Same(SvgPaintServer.None, ((SvgDeferredPaintServer)doc.GetElementById("b").Fill).FallbackServer);
            Assert.Equal("currentColor", ((SvgDeferredPaintServer)((SvgDeferredPaintServer)doc.GetElementById("c").Fill).FallbackServer).DeferredId);
            Assert.Same(SvgPaintServer.None, doc.GetElementById("d").Fill);
            return true;
        });
    }

    private static string ElementFor(string property)
    {
        return property switch
        {
            "stop-color" => "stop",
            "flood-color" => "feFlood",
            "lighting-color" => "feDiffuseLighting",
            _ => "rect"
        };
    }

    private static string HexOf(SvgPaintServer server)
    {
        return server is SvgColorServer color ? color.ColorValue.ToHex() : server?.ToString();
    }

    [Fact]
    public void ChangingTheMode_ReadsTheSameTextAnew_AndKeepsParsedColors()
    {
        static SvgDocument Load() => SvgDocument.FromSvg<SvgDocument>(
            """<svg xmlns="http://www.w3.org/2000/svg"><rect id="r" fill="rgba(0, 127, 0, 2)" /></svg>""");

        // The same text under one mode after the other: nothing may be remembered from the first reading.
        var legacy = WithMode(false, Load);
        var compliant = WithMode(true, Load);
        var legacyAgain = WithMode(false, Load);

        Assert.Equal(2, AlphaOf(legacy.GetElementById("r").Fill));
        Assert.Equal(255, AlphaOf(compliant.GetElementById("r").Fill));
        Assert.Equal(2, AlphaOf(legacyAgain.GetElementById("r").Fill));

        // A color keeps the value it was parsed with, in copies too.
        Assert.Equal(2, WithMode(true, () => AlphaOf(((SvgDocument)legacy.DeepCopy()).GetElementById("r").Fill)));
    }
}
