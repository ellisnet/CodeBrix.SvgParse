using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using CodeBrix.SvgParse;
using Xunit;

namespace CodeBrix.SvgParse.Tests;

public class SvgDocumentEncodingTests
{
    private static byte[] BuildDocument(string encodingName, Encoding encoding, string text)
    {
        return encoding.GetBytes(
            $"""<?xml version="1.0" encoding="{encodingName}"?><svg xmlns="http://www.w3.org/2000/svg"><text id="t">{text}</text></svg>""");
    }

    // A stream that cannot seek and returns one byte at a time, like a slow connection.
    private sealed class TrickleStream : MemoryStream
    {
        public TrickleStream(byte[] bytes) : base(bytes)
        {
        }

        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));

        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
    }

    private static void AssertEveryLoaderReads(byte[] bytes, string text)
    {
        var path = Path.Combine(Path.GetTempPath(), "svgparse-encoding-" + Guid.NewGuid().ToString("N") + ".svg");
        File.WriteAllBytes(path, bytes);
        try
        {
            var documents = new[]
            {
                SvgDocument.Open(path),
                SvgDocument.Open<SvgDocument>(new MemoryStream(bytes)),
                SvgDocument.Open<SvgDocument>(new TrickleStream(bytes)),
                SvgDocumentCompatibilityLoader.Open<SvgDocument>(path, new SvgOptions()),
                SvgDocumentCompatibilityLoader.Open<SvgDocument>(new MemoryStream(bytes), new SvgOptions()),
                SvgDocumentCompatibilityLoader.Open<SvgDocument>(new TrickleStream(bytes), new SvgOptions()),
            };

            foreach (var document in documents)
                Assert.Equal(text, document.GetElementById("t").Content);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("Windows-1251", "Привет мир")]
    [InlineData("windows-1252", "naïve €5")]
    [InlineData("cp1251", "Привет")]
    [InlineData("iso-8859-2", "Łódź")]
    [InlineData("koi8-r", "Привет")]
    [InlineData("shift_jis", "日本語")]
    [InlineData("gb2312", "中文")]
    public void Open_DocumentInACodePage_ReadsTheText(string name, string text)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(name == "cp1251" ? "windows-1251" : name);

        AssertEveryLoaderReads(BuildDocument(name, encoding, text), text);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("iso-8859-1")]
    public void Open_DocumentInAnEncodingDotNetAlwaysKnows_ReadsTheText(string name)
    {
        var encoding = Encoding.GetEncoding(name);
        var bytes = BuildDocument(name, encoding, "naïve");

        AssertEveryLoaderReads(name == "utf-16" ? encoding.GetPreamble().Concat(bytes).ToArray() : bytes, "naïve");
    }

    [Fact]
    public void Open_DocumentWithoutADeclaration_IsUtf8()
    {
        AssertEveryLoaderReads("""<svg xmlns="http://www.w3.org/2000/svg"><text id="t">Привет</text></svg>"""u8.ToArray(), "Привет");
    }

    [Fact]
    public void Open_DeclarationWithSingleQuotesAndSpaces_ReadsTheText()
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding("windows-1251");
        var bytes = encoding.GetBytes(
            """<?xml version='1.0'  encoding = 'windows-1251' standalone='yes' ?><svg xmlns="http://www.w3.org/2000/svg"><text id="t">Привет</text></svg>""");

        AssertEveryLoaderReads(bytes, "Привет");
    }

    [Fact]
    public void Open_Utf8ByteOrderMarkBeforeACodePageDeclaration_IsReadAsUtf8()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(BuildDocument("windows-1251", Encoding.UTF8, "Привет")).ToArray();

        AssertEveryLoaderReads(bytes, "Привет");
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("utf-7")]
    public void Open_UnknownEncoding_StillThrowsXmlException(string name)
    {
        var bytes = BuildDocument(name, Encoding.ASCII, "x");

        Assert.Throws<XmlException>(() => SvgDocument.Open<SvgDocument>(new MemoryStream(bytes)));
        Assert.Throws<XmlException>(() => SvgDocument.Open<SvgDocument>(new TrickleStream(bytes)));
    }

    [Theory]
    [InlineData("@charset \"windows-1251\";", "windows-1251")]
    [InlineData("@charset \"utf-8\";", "utf-8")]
    [InlineData("@charset \"nonsense\";", "utf-8")]
    [InlineData("@charset \"utf-16\";", "utf-8")]
    [InlineData("", "utf-8")]
    public void Import_StyleSheet_IsReadWithTheCharsetItNames(string rule, string encodingName)
    {
        var encoding = encodingName == "utf-8" ? new UTF8Encoding(false) : CodePagesEncodingProvider.Instance.GetEncoding(encodingName);
        var folder = Directory.CreateTempSubdirectory("svgparse-charset-").FullName;
        var sheet = Path.Combine(folder, "a.css");
        var svg = Path.Combine(folder, "a.svg");
        try
        {
            File.WriteAllBytes(sheet, encoding.GetBytes(rule + " text { font-family: Шрифт }"));
            File.WriteAllText(svg, """<svg xmlns="http://www.w3.org/2000/svg"><style>@import "a.css";</style><text id="t">x</text></svg>""");

            var doc = SvgDocumentCompatibilityLoader.Open<SvgDocument>(svg, new SvgOptions());

            Assert.Equal("Шрифт", doc.GetElementById("t").FontFamily);
        }
        finally
        {
            File.Delete(sheet);
            File.Delete(svg);
            Directory.Delete(folder);
        }
    }

    [Fact]
    public void FromSvg_DeclarationNamesACodePage_IsIgnoredForAString()
    {
        const string svg = """<?xml version="1.0" encoding="windows-1251"?><svg xmlns="http://www.w3.org/2000/svg"><text id="t">日本語</text></svg>""";

        Assert.Equal("日本語", SvgDocument.FromSvg<SvgDocument>(svg).GetElementById("t").Content);
        Assert.Equal("日本語", SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg).GetElementById("t").Content);
    }

    [Fact]
    public void Open_DocumentInACodePage_LeavesTheStreamOpenAndTheProcessUnchanged()
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding("windows-1251");
        using var stream = new MemoryStream(BuildDocument("windows-1251", encoding, "Привет"));

        SvgDocument.Open<SvgDocument>(stream);

        Assert.True(stream.CanRead);

        // The library must not register the code pages for the application.
        Assert.Throws<ArgumentException>(() => Encoding.GetEncoding("windows-1251"));
    }
}
