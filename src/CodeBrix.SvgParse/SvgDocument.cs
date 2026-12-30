using CodeBrix.StyleSheetParse;
using CodeBrix.SvgParse.Css;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// The class used to create and load SVG documents.
/// </summary>
public partial class SvgDocument : SvgFragment, ITypeDescriptorContext
{
    /// <summary>
    /// Skip the Dtd Processing for faster loading of svgs that have a DTD specified.
    /// For Example Adobe Illustrator svgs.
    /// </summary>
    public static bool DisableDtdProcessing { get; set; }

    /// <summary>
    /// Which types of XML external entities are allowed to be resolved. Defaults to <see cref="ExternalType.None"/> to prevent XXE.
    /// </summary>
    /// <see ref="https://owasp.org/www-community/vulnerabilities/XML_External_Entity_(XXE)_Processing"/>
    public static ExternalType ResolveExternalXmlEntities { get; set; } = ExternalType.None;

    /// <summary>
    /// Which types of external images are allowed to be resolved. Defaults to <see cref="ExternalType.Local"/> and <see cref="ExternalType.Remote"/>.
    /// </summary>
    public static ExternalType ResolveExternalImages { get; set; } = ExternalType.Local | ExternalType.Remote;

    /// <summary>
    /// Which types of external elements, for example text definitions, are allowed to be resolved. Defaults to <see cref="ExternalType.Local"/> and <see cref="ExternalType.Remote"/>.
    /// </summary>
    public static ExternalType ResolveExternalElements { get; set; } = ExternalType.Local | ExternalType.Remote;

    /// <summary>
    /// Library-wide default for named-color serialization. When <c>true</c>, colors that match
    /// a W3C/CSS3 named color (e.g. <c>#ff0000</c>) are written out using the name
    /// (<c>fill="red"</c>). When <c>false</c> (the default), all colors are written as hex.
    /// <para>
    /// This value is snapshotted into a new <see cref="SvgDocument"/>'s
    /// <see cref="EnableEmitNamedColorsOnSerialization"/> property at construction time.
    /// Changing this static later does not update existing documents.
    /// </para>
    /// </summary>
    public static bool EmitNamedColorsOnSerialization { get; set; } = false;

    /// <summary>
    /// Whether colors are read exactly as CSS defines them, as a browser does. Defaults to <c>false</c>, which is more
    /// tolerant, for legacy content.
    /// <para>
    /// When <c>true</c>, an alpha greater than 1 in <c>rgb()</c> and <c>rgba()</c> is opaque; by default it is a number on
    /// the 0-255 scale, so that <c>rgba(0, 127, 0, 2)</c> is almost invisible and <c>rgba(255, 0, 0, 128)</c> is half
    /// transparent. An alpha from 0 to 1 and an alpha in percent mean the same either way.
    /// </para>
    /// <para>
    /// When <c>true</c>, values CSS does not have are invalid, and so count as not written: <c>rgb(1/2/3)</c> and
    /// <c>rgb(1 2 3 0.5)</c> (separators), <c>rgbx(1, 2, 3)</c> and <c>rgb(1, 2, 3) x</c> (text around a function),
    /// <c>hsl(120, 100, 25)</c> (no percent signs), <c>hsl(120, 100%, 25%, x)</c> (unusable, further or empty values),
    /// <c>rgb(1., 2, 3)</c> (a number that ends with a point), an empty value, and <c>none</c> or <c>url()</c> in a property
    /// that takes a color only. A few forms that only CSS has are read, such as <c>rgb(none 2 3)</c>, and <c>initial</c> is
    /// the initial value of the property. The guide of the package has the full table.
    /// </para>
    /// <para>
    /// The setting applies to the whole process and is read at the moment a color is parsed; colors that have been
    /// parsed keep their value. Set it once, before the first document is loaded: some colors (those reached through
    /// <c>inherit</c>) are parsed only when a property is read, and it is not meant to be changed while documents are
    /// being parsed on any thread.
    /// </para>
    /// </summary>
    public static bool CssCompliantColors { get; set; } = false;

    private static int? pointsPerInch;

    /// <summary>Gets or sets the PointsPerInch.</summary>
    public static int PointsPerInch
    {
        get { return pointsPerInch ?? (int)(pointsPerInch = GetSystemDpi()); }
        set { pointsPerInch = value; }
    }

    private SvgElementIdManager _idManager;

    private Dictionary<string, IEnumerable<SvgFontFace>> _fontDefns = null;

    /// <summary>Gets or sets the X.</summary>
    public override SvgUnit X
    {
        get { return 0f; }
    }

    /// <summary>Gets or sets the Y.</summary>
    public override SvgUnit Y
    {
        get { return 0f; }
    }

    /// <summary>Gets or sets the Overflow.</summary>
    public override SvgOverflow Overflow
    {
        get { return GetAttribute("overflow", false, SvgOverflow.Visible); }
    }

    private static int GetSystemDpi()
    {
        bool isWindows;

        isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        if (isWindows)
        {
            return GetWin32SystemDpi();
        }
        else
        {
            // hack for macOS and Linux
            return 96;
        }
    }

    internal Dictionary<string, IEnumerable<SvgFontFace>> FontDefns()
    {
        if (_fontDefns == null)
        {
            _fontDefns = (from f in Descendants().OfType<SvgFontFace>()
                          group f by f.FontFamily into family
                          select family).ToDictionary(f => f.Key, f => (IEnumerable<SvgFontFace>)f);
        }
        return _fontDefns;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgDocument"/> class.
    /// </summary>
    /// <summary>
    /// Per-document override for named-color serialization. Initialized from the
    /// library-wide <see cref="EmitNamedColorsOnSerialization"/> value at construction
    /// time. Later changes to the static property do not propagate to existing documents.
    /// </summary>
    public bool EnableEmitNamedColorsOnSerialization { get; set; }

    /// <summary>Gets or sets the SvgDocument().</summary>
    /// <summary>Initializes a new instance of the <see cref="SvgDocument"/> class.</summary>
    public SvgDocument()
    {
        Ppi = PointsPerInch;
        EnableEmitNamedColorsOnSerialization = EmitNamedColorsOnSerialization;

        Namespaces.Add(string.Empty, SvgNamespaces.SvgNamespace);
        Namespaces.Add(SvgNamespaces.XLinkPrefix, SvgNamespaces.XLinkNamespace);
        Namespaces.Add(SvgNamespaces.XmlPrefix, SvgNamespaces.XmlNamespace);
    }

    private Uri baseUri;

    /// <summary>Gets or sets the BaseUri.</summary>
    public Uri BaseUri
    {
        get { return baseUri; }
        set
        {
            if (value != null && !value.IsAbsoluteUri)
                throw new ArgumentException("BaseUri is not absolute.");
            baseUri = value;
        }
    }

    /// <summary>
    /// Gets an <see cref="SvgElementIdManager"/> for this document.
    /// </summary>
    protected internal virtual SvgElementIdManager IdManager
    {
        get
        {
            if (_idManager == null)
            {
                _idManager = new SvgElementIdManager(this);
            }

            return _idManager;
        }
    }

    /// <summary>
    /// Overwrites the current IdManager with a custom implementation.
    /// Be careful with this: If elements have been inserted into the document before,
    /// you have to take care that the new IdManager also knows of them.
    /// </summary>
    /// <param name="manager"></param>
    public void OverwriteIdManager(SvgElementIdManager manager)
    {
        _idManager = manager;
    }

    /// <summary>
    /// Gets or sets the Pixels Per Inch of the rendered image.
    /// </summary>
    public int Ppi { get; set; }

    /// <summary>
    /// Gets or sets an external Cascading Style Sheet (CSS)
    /// </summary>
    public string ExternalCSSHref { get; set; }

    #region ITypeDescriptorContext Members

    IContainer ITypeDescriptorContext.Container
    {
        get { throw new NotImplementedException(); }
    }

    object ITypeDescriptorContext.Instance
    {
        get { return this; }
    }

    void ITypeDescriptorContext.OnComponentChanged()
    {
        throw new NotImplementedException();
    }

    bool ITypeDescriptorContext.OnComponentChanging()
    {
        throw new NotImplementedException();
    }

    PropertyDescriptor ITypeDescriptorContext.PropertyDescriptor
    {
        get { throw new NotImplementedException(); }
    }

    object IServiceProvider.GetService(Type serviceType)
    {
        throw new NotImplementedException();
    }

    #endregion

    /// <summary>
    /// Retrieves the <see cref="SvgElement"/> with the specified ID.
    /// </summary>
    /// <param name="id">A <see cref="string"/> containing the ID of the element to find.</param>
    /// <returns>An <see cref="SvgElement"/> if one exists with the specified ID; otherwise null.</returns>
    public virtual SvgElement GetElementById(string id)
    {
        return IdManager.GetElementById(id);
    }

    /// <summary>
    /// Retrieves the <see cref="SvgElement"/> with the specified ID.
    /// </summary>
    /// <param name="id">A <see cref="string"/> containing the ID of the element to find.</param>
    /// <returns>An <see cref="SvgElement"/> if one exists with the specified ID; otherwise null.</returns>
    public virtual TSvgElement GetElementById<TSvgElement>(string id) where TSvgElement : SvgElement
    {
        return (this.GetElementById(id) as TSvgElement);
    }

    /// <summary>
    /// Opens the document at the specified path and loads the SVG contents.
    /// </summary>
    /// <param name="path">A <see cref="string"/> containing the path of the file to open.</param>
    /// <returns>An <see cref="SvgDocument"/> with the contents loaded.</returns>
    /// <exception cref="FileNotFoundException">The document at the specified <paramref name="path"/> cannot be found.</exception>
    public static SvgDocument Open(string path)
    {
        return Open<SvgDocument>(path, new SvgOptions());
    }

    /// <summary>
    /// Opens the document at the specified path and loads the SVG contents.
    /// </summary>
    /// <param name="path">A <see cref="string"/> containing the path of the file to open.</param>
    /// <returns>An <see cref="SvgDocument"/> with the contents loaded.</returns>
    /// <exception cref="FileNotFoundException">The document at the specified <paramref name="path"/> cannot be found.</exception>
    public static T Open<T>(string path) where T : SvgDocument, new()
    {
        return Open<T>(path, new SvgOptions());
    }

    /// <summary>
    /// Opens the document at the specified path and loads the SVG contents.
    /// </summary>
    /// <param name="path">A <see cref="string"/> containing the path of the file to open.</param>
    /// <param name="entities">A dictionary of custom entity definitions to be used when resolving XML entities within the document.</param>
    /// <returns>An <see cref="SvgDocument"/> with the contents loaded.</returns>
    /// <exception cref="FileNotFoundException">The document at the specified <paramref name="path"/> cannot be found.</exception>
    [Obsolete("Use Open<T>(string path, SvgOptions svgOptions)")]
    public static T Open<T>(string path, Dictionary<string, string> entities) where T : SvgDocument, new()
    {
        return Open<T>(path, new SvgOptions(entities));
    }

    /// <summary>
    /// Opens the document at the specified path and loads the SVG contents.
    /// </summary>
    /// <param name="path">A <see cref="string"/> containing the path of the file to open.</param>
    /// <param name="svgOptions">A dictionary of custom entity definitions to be used when resolving XML entities within the document.</param>
    /// <returns>A <see cref="SvgDocument"/> with the contents loaded.</returns>
    /// <exception cref="FileNotFoundException">The document at the specified <paramref name="path"/> cannot be found.</exception>
    public static T Open<T>(string path, SvgOptions svgOptions) where T : SvgDocument, new()
    {
        if (string.IsNullOrEmpty(path))
        {
            throw new ArgumentNullException("path");
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The specified document cannot be found.", path);
        }

        using (var stream = File.OpenRead(path))
        {
            var doc = Open<T>(stream, svgOptions);
            doc.BaseUri = new Uri(System.IO.Path.GetFullPath(path));
            return doc;
        }
    }

    /// <summary>
    /// Attempts to open an SVG document from the specified <see cref="Stream"/>.
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/> containing the SVG document to open.</param>
    public static T Open<T>(Stream stream) where T : SvgDocument, new()
    {
        return Open<T>(stream, new SvgOptions());
    }

    /// <summary>
    /// Opens an SVG document from the specified <see cref="Stream"/> and adds the specified entities.
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/> containing the SVG document to open.</param>
    /// <param name="entities">Custom entity definitions.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="stream"/> parameter cannot be <c>null</c>.</exception>
    [Obsolete("Use Open<T>(Stream stream, SvgOptions svgOptions)")]
    public static T Open<T>(Stream stream, Dictionary<string, string> entities)
        where T : SvgDocument, new()
    {
        return Open<T>(stream, new SvgOptions(entities));
    }

    /// <summary>
    /// Opens an SVG document from the specified <see cref="Stream"/> and adds the specified entities.
    /// </summary>
    /// <param name="stream">The <see cref="Stream"/> containing the SVG document to open.</param>
    /// <param name="svgOptions">Css Style that will be applied to the Svg Document</param>
    /// <exception cref="ArgumentNullException">The <paramref name="stream"/> parameter cannot be <c>null</c>.</exception>
    public static T Open<T>(Stream stream, SvgOptions svgOptions) where T : SvgDocument, new()
    {
        if (stream == null)
        {
            throw new ArgumentNullException("stream");
        }

        // Don't close the stream via a dispose: that is the client's job.
        // CodeBrix change: SvgTextReader.Create honours an encoding declaration that names a code page.
        //was previously: var reader = new SvgTextReader(stream, svgOptions.Entities) { ... };
        var reader = SvgTextReader.Create(stream, svgOptions.Entities);
        reader.XmlResolver = new SvgDtdResolver();
        reader.WhitespaceHandling = WhitespaceHandling.All; //was previously: WhitespaceHandling.Significant
        reader.DtdProcessing = DisableDtdProcessing ? DtdProcessing.Ignore : DtdProcessing.Parse;
        return Create<T>(reader, svgOptions.Css);
    }

    /// <summary>
    /// Attempts to create an SVG document from the specified string data.
    /// </summary>
    /// <param name="svg">The SVG data.</param>
    public static T FromSvg<T>(string svg) where T : SvgDocument, new()
    {
        if (string.IsNullOrEmpty(svg))
        {
            throw new ArgumentNullException("svg");
        }

        using (var strReader = new StringReader(svg))
        {
            var reader = new SvgTextReader(strReader, null)
            {
                XmlResolver = new SvgDtdResolver(),
                WhitespaceHandling = WhitespaceHandling.All, //was previously: WhitespaceHandling.Significant
                DtdProcessing = DisableDtdProcessing ? DtdProcessing.Ignore : DtdProcessing.Parse,
            };
            return Create<T>(reader);
        }
    }

    /// <summary>
    /// Attempts to open an SVG document from the specified <see cref="XmlReader"/>.
    /// </summary>
    /// <param name="reader">The <see cref="XmlReader"/> containing the SVG document to open.</param>
    public static T Open<T>(XmlReader reader) where T : SvgDocument, new()
    {
        if (reader == null)
        {
            throw new ArgumentNullException("reader");
        }

        using (var svgReader = XmlReader.Create(reader, new XmlReaderSettings()
        {
            XmlResolver = new SvgDtdResolver(),
            DtdProcessing = DtdProcessing.Parse,
        }))
        {
            return Create<T>(svgReader);
        }
    }

    private static T Create<T>(XmlReader reader, string css = null) where T : SvgDocument, new()
    {
        var styles = new List<ISvgNode>();
        var elementFactory = new SvgElementFactory();

        var svgDocument = Create<T>(reader, elementFactory, styles);
        
        if (css != null) {
            styles.Add(new SvgUnknownElement() { Content = css });
        }

        if (styles.Any())
        {
            var cssTotal = string.Join(Environment.NewLine, styles.Select(s => s.Content).ToArray());
            var stylesheetParser = new StylesheetParser(true, true, tolerateInvalidValues: true, preserveDuplicateProperties: true);
            var stylesheet = stylesheetParser.Parse(cssTotal);

            foreach (var rule in stylesheet.StyleRules)
                try
                {
                    var rootNode = new NonSvgElement();
                    rootNode.Children.Add(svgDocument);

                    //was previously: var elemsToStyle = rootNode.QuerySelectorAll(rule.Selector, elementFactory);
                    foreach (var match in rootNode.MatchRule(rule.Selector, elementFactory))
                        foreach (var declaration in rule.Style)
                        {
                            var (name, value) = SvgElementFactory.ReadDeclaration(declaration);
                            if (match.KeepsItsSize && (name is "width" or "height"))
                                continue;

                            match.Element.AddStyle(name, value, match.GetSpecificity(declaration.IsImportant));
                        }
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning(ex.Message);
                }
        }

        svgDocument?.FlushStyles(true);
        return svgDocument;
    }

    /// <summary> Open Svg Document without applying Stylesheets. </summary>
    /// <typeparam name="T">SvgDocument to create</typeparam>
    /// <param name="reader">reader</param>
    /// <param name="elementFactory">elementFactory</param>
    /// <param name="styles">read svg StyleSheets</param>
    /// <returns>Created Svg Document</returns>
    internal static T Create<T>(XmlReader reader, SvgElementFactory elementFactory, List<ISvgNode> styles)
        where T : SvgDocument, new()
    {
        var elementStack = new Stack<SvgElement>();
        bool elementEmpty;
        SvgElement element = null;
        SvgElement parent;
        T svgDocument = null;

        while (reader.Read())
        {
            // CodeBrix change: a nesting limit, enforced outside the per-node try/catch below so it is not
            // swallowed. Everything that later walks the tree recursively (serialization here, and every
            // renderer built on this model) stays within a bounded depth.
            if (reader.NodeType == XmlNodeType.Element && elementStack.Count >= SvgLimits.MaxElementNestingDepth)
            {
                throw new SvgException(
                    "The document nests elements deeper than SvgLimits.MaxElementNestingDepth (" + SvgLimits.MaxElementNestingDepth + ").");
            }

            try
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        // Does this element have a value or children
                        // (Must do this check here before we progress to another node)
                        elementEmpty = reader.IsEmptyElement;
                        // Create element
                        if (elementStack.Count > 0)
                        {
                            element = elementFactory.CreateElement(reader, svgDocument);
                        }
                        else
                        {
                            svgDocument = elementFactory.CreateDocument<T>(reader);
                            element = svgDocument;
                        }

                        // Add to the parents children
                        if (elementStack.Count > 0)
                        {
                            parent = elementStack.Peek();
                            if (parent != null && element != null)
                            {
                                parent.Children.Add(element);
                                parent.Nodes.Add(element);
                            }
                        }

                        // Push element into stack
                        elementStack.Push(element);

                        // Need to process if the element is empty
                        if (elementEmpty)
                        {
                            goto case XmlNodeType.EndElement;
                        }

                        break;
                    case XmlNodeType.EndElement:

                        // Pop the element out of the stack
                        element = elementStack.Pop();

                        if (element.Nodes.OfType<SvgContentNode>().Any())
                        {
                            element.Content = string.Concat((from n in element.Nodes select n.Content).ToArray());
                        }
                        else
                        {
                            element.Nodes.Clear(); // No sense wasting the space where it isn't needed
                        }

                        var unknown = element as SvgUnknownElement;
                        if (unknown != null && unknown.ElementName == "style")
                        {
                            styles.Add(unknown);
                        }
                        break;
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Text:
                    case XmlNodeType.SignificantWhitespace:
                        element = elementStack.Peek();
                        element.Nodes.Add(new SvgContentNode() { Content = reader.Value });
                        break;
                    case XmlNodeType.Whitespace:
                        // CodeBrix change: upstream dropped all white space that stands alone, so the space of
                        // <tspan>A</tspan> <tspan>B</tspan> was lost, also when the document was written again.
                        if (elementStack.Count > 0 && SvgTextBase.HoldsText(elementStack.Peek()))
                        {
                            elementStack.Peek().Nodes.Add(new SvgContentNode() { Content = reader.Value });
                        }
                        break;
                    case XmlNodeType.EntityReference:
                        reader.ResolveEntity();
                        element = elementStack.Peek();
                        element.Nodes.Add(new SvgContentNode() { Content = reader.Value });
                        break;
                }
            }
            catch (Exception exc)
            {
                Trace.TraceError(exc.Message);
            }
        }

        return svgDocument;
    }

    /// <summary>
    /// Opens an SVG document from the specified <see cref="XmlDocument"/>.
    /// </summary>
    /// <param name="document">The <see cref="XmlDocument"/> containing the SVG document XML.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="document"/> parameter cannot be <c>null</c>.</exception>
    public static SvgDocument Open(XmlDocument document)
    {
        if (document == null)
        {
            throw new ArgumentNullException("document");
        }

        var reader = new SvgNodeReader(document.DocumentElement, null);
        return Create<SvgDocument>(reader);
    }

    /// <summary>
    /// If both or one of raster height and width is not given (0), calculate that missing value from original SVG size
    /// while keeping original SVG size ratio
    /// </summary>
    /// <param name="size"></param>
    /// <param name="rasterWidth"></param>
    /// <param name="rasterHeight"></param>
    public virtual void RasterizeDimensions(ref SvgSizeF size, int rasterWidth, int rasterHeight)
    {
        if (size.Width == 0)
            return;

        // Ratio of height/width of the original SVG size, to be used for scaling transformation
        float ratio = size.Height / size.Width;

        size.Width = rasterWidth > 0 ? rasterWidth : size.Width;
        size.Height = rasterHeight > 0 ? rasterHeight : size.Height;

        if (rasterHeight == 0 && rasterWidth > 0)
        {
            size.Height = (int)(rasterWidth * ratio);
        }
        else if (rasterHeight > 0 && rasterWidth == 0)
        {
            size.Width = (int)(rasterHeight / ratio);
        }
    }

    /// <summary>Gets or sets the Write(XmlWriter).</summary>
    /// <inheritdoc />
    public override void Write(XmlWriter writer)
    {
        // Save previous culture and switch to invariant for writing
        var previousCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            base.Write(writer);
        }
        finally
        {
            // Make sure to set back the old culture even an error occurred.
            // Switch culture back
            Thread.CurrentThread.CurrentCulture = previousCulture;
        }
    }

    /// <summary>Gets or sets the Write(Stream, bool).</summary>
    /// <summary>Performs the Write(Stream, bool) operation.</summary>
    public void Write(Stream stream, bool useBom = true)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = useBom ? Encoding.UTF8 : new UTF8Encoding(false),
            Indent = true
        };

        using var xmlWriter = XmlWriter.Create(stream, settings);
        xmlWriter.WriteStartDocument();
        xmlWriter.WriteDocType("svg", "-//W3C//DTD SVG 1.1//EN", "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd", null);

        if (!string.IsNullOrEmpty(this.ExternalCSSHref))
            xmlWriter.WriteProcessingInstruction("xml-stylesheet", string.Format("type=\"text/css\" href=\"{0}\"", this.ExternalCSSHref));

        this.Write(xmlWriter);

        xmlWriter.Flush();
    }

    /// <summary>Gets or sets the Write(string, bool).</summary>
    /// <summary>Performs the Write(string, bool) operation.</summary>
    public void Write(string path, bool useBom = true)
    {
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        {
            this.Write(fs, useBom);
        }
    }

    /// <summary>Gets or sets the WriteAttributes(XmlWriter).</summary>
    protected override void WriteAttributes(XmlWriter writer)
    {
        writer.WriteAttributeString("version", "1.1");
        base.WriteAttributes(writer);
    }
}
