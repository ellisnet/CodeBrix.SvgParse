using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using CodeBrix.SvgParse.Helpers;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

internal sealed class SvgTextReader : XmlTextReader
{
    private readonly Dictionary<string, string> _entities;
    private string _value;
    private bool _customValue = false;

    // The bytes looked at to find the encoding an XML declaration names. A declaration is far shorter.
    private const int MaxDeclarationLength = 1024;

    // CodeBrix addition: opens a reader that honours every encoding .NET has, code pages included. XmlTextReader finds the
    // encoding itself, but knows the code pages (windows-1251, iso-8859-2, shift_jis, ...) only when the application
    // has registered their provider for the whole process, which a library must not do for it. So the declaration is
    // read first; only when it names a code page XmlTextReader would refuse, the text is decoded here. Every other
    // document takes the way it always took. The stream is not closed, as before.
    public static SvgTextReader Create(Stream stream, Dictionary<string, string> entities)
    {
        var prefix = ReadDeclaration(stream);
        if (stream.CanSeek)
            stream.Seek(-prefix.Length, SeekOrigin.Current);
        else
            stream = new PrefixedStream(prefix, stream);

        var encoding = FindUnregisteredCodePage(prefix);
        return encoding == null
            ? new SvgTextReader(stream, entities)
            : new SvgTextReader(new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, bufferSize: -1, leaveOpen: true), entities);
    }

    // Reads the XML declaration with a byte order mark in front of it (possibly with some of what follows), or, of a
    // document without one, the few bytes that show that.
    private static byte[] ReadDeclaration(Stream stream)
    {
        var buffer = new byte[MaxDeclarationLength];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = stream.Read(buffer, length, Math.Min(64, buffer.Length - length));
            if (read <= 0)
                break;

            length += read;
            var bytes = buffer.AsSpan(0, length);
            if (bytes.IndexOf((byte)'>') >= 0 || !MayBeDeclaration(bytes))
                break;
        }

        return buffer.AsSpan(0, length).ToArray();
    }

    // Whether the bytes are the start of an XML declaration as far as they go; a stream may deliver them one by one.
    private static bool MayBeDeclaration(ReadOnlySpan<byte> bytes)
    {
        return IsPrefixOrContinuation(bytes, "<?xml"u8) || IsPrefixOrContinuation(bytes, "\uFEFF<?xml"u8);

        static bool IsPrefixOrContinuation(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> expected)
            => expected.StartsWith(bytes.Slice(0, Math.Min(bytes.Length, expected.Length)));
    }

    private static int GetDeclarationStart(ReadOnlySpan<byte> bytes)
    {
        return bytes.StartsWith("\uFEFF"u8) ? 3 : 0;
    }

    // Returns the encoding the declaration names when it is a code page that is not registered; otherwise null.
    private static Encoding FindUnregisteredCodePage(ReadOnlySpan<byte> bytes)
    {
        var start = GetDeclarationStart(bytes);
        bytes = bytes.Slice(start);
        var end = bytes.IndexOf((byte)'>');
        if (end < 0 || !bytes.StartsWith("<?xml"u8))
            return null;

        var declaration = Encoding.ASCII.GetString(bytes.Slice(0, end));
        var name = GetPseudoAttribute(declaration, "encoding");
        if (name == null)
            return null;

        try
        {
            _ = Encoding.GetEncoding(name);
            return null;
        }
        catch (NotSupportedException)
        {
            return null; // utf-7: disabled in .NET; the reader reports it
        }
        catch (ArgumentException)
        {
            var encoding = EncodingFinder.FindCodePage(name);

            // A byte order mark says what the bytes are, whatever the declaration names.
            return encoding != null && start > 0 ? Encoding.UTF8 : encoding;
        }
    }

    private static string GetPseudoAttribute(string declaration, string name)
    {
        var index = declaration.IndexOf(name, StringComparison.Ordinal);
        if (index <= 0 || !char.IsWhiteSpace(declaration[index - 1]))
            return null;

        var value = declaration.AsSpan(index + name.Length).TrimStart();
        if (value.Length == 0 || value[0] != '=')
            return null;

        value = value.Slice(1).TrimStart();
        if (value.Length == 0 || (value[0] != '"' && value[0] != '\''))
            return null;

        var close = value.Slice(1).IndexOf(value[0]);
        return close > 0 ? value.Slice(1, close).ToString() : null;
    }

    // A stream that cannot seek, with the bytes already read from it put back in front.
    private sealed class PrefixedStream : Stream
    {
        private readonly byte[] _prefix;
        private readonly Stream _rest;
        private int _position;

        public PrefixedStream(byte[] prefix, Stream rest)
        {
            _prefix = prefix;
            _rest = rest;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var available = Math.Min(count, _prefix.Length - _position);
            if (available <= 0)
                return _rest.Read(buffer, offset, count);

            Array.Copy(_prefix, _position, buffer, offset, available);
            _position += available;
            return available;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    public SvgTextReader(Stream stream, Dictionary<string, string> entities)
        : base(stream)
    {
        if (entities == null)
            EntityHandling = EntityHandling.ExpandEntities;
        _entities = entities ?? new Dictionary<string, string>();
    }

    public SvgTextReader(TextReader reader, Dictionary<string, string> entities)
        : base(reader)
    {
        if (entities == null)
            EntityHandling = EntityHandling.ExpandEntities;
        _entities = entities ?? new Dictionary<string, string>();
    }

    /// <summary>
    /// Gets the text value of the current node.
    /// </summary>
    /// <value></value>
    /// <returns>The value returned depends on the <see cref="P:System.Xml.XmlTextReader.NodeType"/> of the node. The following table lists node types that have a value to return. All other node types return String.Empty.Node Type Value AttributeThe value of the attribute. CDATAThe content of the CDATA section. CommentThe content of the comment. DocumentTypeThe internal subset. ProcessingInstructionThe entire content, excluding the target. SignificantWhitespaceThe white space within an xml:space= 'preserve' scope. TextThe content of the text node. WhitespaceThe white space between markup. XmlDeclarationThe content of the declaration. </returns>
    public override string Value
    {
        get { return _customValue ? _value : base.Value; }
    }

    /// <summary>
    /// Reads the attribute.
    /// </summary>
    /// <returns>
    /// true if there is a attribute value; false if there are no attribute value.
    /// </returns>
    public override bool ReadAttributeValue()
    {
        _customValue = false;
        var read = base.ReadAttributeValue();

        if (read && NodeType == XmlNodeType.EntityReference)
            ResolveEntity();
        return read;
    }

    /// <summary>
    /// Reads the next node from the stream.
    /// </summary>
    /// <returns>
    /// true if the next node was read successfully; false if there are no more nodes to read.
    /// </returns>
    /// <exception cref="T:System.Xml.XmlException">An error occurred while parsing the XML. </exception>
    public override bool Read()
    {
        _customValue = false;
        bool read = base.Read();

        if (NodeType == XmlNodeType.DocumentType)
            ParseEntities();

        return read;
    }

    private void ParseEntities()
    {
        const string entityText = "<!ENTITY";
        var entities = Value.Split(new string[] { entityText }, StringSplitOptions.None);

        foreach (var entity in entities)
        {
            if (string.IsNullOrEmpty(entity.Trim()))
                continue;

            var name = entity.Trim();
            var quoteIndex = name.IndexOf(QuoteChar);
            if (quoteIndex > 0)
            {
                var value = name.Substring(quoteIndex + 1, name.LastIndexOf(QuoteChar) - quoteIndex - 1);
                name = name.Substring(0, quoteIndex).Trim();
                _entities.Add(name, value);
            }
        }
    }

    /// <summary>
    /// Resolves the entity reference for EntityReference nodes.
    /// </summary>
    public override void ResolveEntity()
    {
        if (NodeType == XmlNodeType.EntityReference)
        {
            if (_entities.ContainsKey(Name))
            {
                _value = _entities[Name];
            }
            else
            {
                _value = string.Empty;
            }

            _customValue = true;
        }
    }
}
