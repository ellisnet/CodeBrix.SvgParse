using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Xml;
using CodeBrix.SvgParse.Transforms;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// The base class of which all SVG elements are derived from.
/// </summary>
public abstract partial class SvgElement : ISvgElement, ISvgTransformable, ICloneable, ISvgNode
{
    internal const int StyleSpecificity_PresAttribute = 0;
    internal const int StyleSpecificity_InlineStyle = 1 << 16;
    // CodeBrix addition: added to the specificity of a declaration with !important, which so wins over every one without.
    internal const int StyleSpecificity_Important = 1 << 24;
    internal SvgElement _parent;
    private string _elementName;
    private SvgAttributeCollection _attributes;
    private EventHandlerList _eventHandlers;
    private SvgElementCollection _children;
    private static readonly object _loadEventKey = new object();
    private SvgCustomAttributeCollection _customAttributes;
    private List<ISvgNode> _nodes = new List<ISvgNode>();

    private Dictionary<string, SortedDictionary<int, string>> _styles = new Dictionary<string, SortedDictionary<int, string>>();

    /// <summary>
    /// Add style.
    /// </summary>
    /// <param name="name">The style name.</param>
    /// <param name="value">The style value.</param>
    /// <param name="specificity">The specificity value.</param>
    public void AddStyle(string name, string value, int specificity)
    {
        if (!_styles.TryGetValue(name, out SortedDictionary<int, string> rules))
        {
            rules = new SortedDictionary<int, string>();
            _styles[name] = rules;
        }
        while (rules.ContainsKey(specificity)) ++specificity;
        rules[specificity] = value;
    }

    /// <summary>
    /// Flush styles.
    /// </summary>
    /// <param name="children">If true, flush styles to the children.</param>
    public void FlushStyles(bool children = false)
    {
        FlushStyles();
        if (children)
        {
            // CodeBrix change: upstream recursed (child.FlushStyles(children)) once per nesting level. The same
            // depth-first, document-order walk now uses an explicit stack so deep trees cannot overflow it.
            var pending = new Stack<SvgElement>();
            PushChildrenReversed(pending, this);
            while (pending.Count > 0)
            {
                var element = pending.Pop();
                element.FlushStyles();
                PushChildrenReversed(pending, element);
            }
        }
    }

    private static void PushChildrenReversed(Stack<SvgElement> pending, SvgElement element)
    {
        var children = element.Children;
        for (var i = children.Count - 1; i >= 0; i--)
            pending.Push(children[i]);
    }

    private void FlushStyles()
    {
        if (_styles.Any())
        {
            var styles = new Dictionary<string, SortedDictionary<int, string>>();
            foreach (var s in _styles)
                if (!SvgElementFactory.SetPropertyValue(this, string.Empty, s.Key, SelectDeclaration(s.Key, s.Value), OwnerDocument, true)) //was previously: s.Value.Last().Value
                    styles.Add(s.Key, s.Value);
            _styles = styles;
        }
    }

    // CodeBrix addition: the declaration that applies: the one that wins the cascade among those with a valid value. CSS
    // drops an invalid declaration while it reads the style, so the one it would have hidden counts; upstream took the
    // winner and then dropped the property. When none is valid the winner is returned, and setting it fails as before.
    private string SelectDeclaration(string name, SortedDictionary<int, string> rules)
    {
        if (rules.Count == 1)
            return rules.First().Value;

        ISvgPropertyDescriptor descriptor = null;
        foreach (var text in rules.Values.Reverse())
        {
            descriptor ??= FindPropertyDescriptor(name);
            if (descriptor?.Converter == null || IsValidWithoutConversion(text) || TryConvert(descriptor, text, out _))
                return text;
        }

        return rules.Last().Value;
    }

    // The words every property takes, and var(), whose value CSS learns too late to fall back to another declaration.
    private static bool IsValidWithoutConversion(string text)
    {
        return text != null
            && (text.Trim().ToLowerInvariant() is "inherit" or "initial" or "unset" or "revert" or "revert-layer"
                || text.Contains("var(", StringComparison.OrdinalIgnoreCase));
    }

    private bool TryConvert(ISvgPropertyDescriptor descriptor, string text, out object value)
    {
        try
        {
            value = descriptor.ConvertValue(OwnerDocument, CultureInfo.InvariantCulture, text);
            return value != null;
        }
        catch (Exception)
        {
            value = null;
            return false;
        }
    }

    /// <summary>Gets or sets the ContainsAttribute(string).</summary>
    /// <summary>Determines whether the collection contains the specified item.</summary>
    public bool ContainsAttribute(string name)
    {
        return (this.Attributes.ContainsKey(name) || this.CustomAttributes.ContainsKey(name) ||
            _styles.ContainsKey(name));
        //was previously: (_styles.TryGetValue(name, out SortedDictionary<int, string> rules))
        //    && (rules.ContainsKey(StyleSpecificity_InlineStyle) || rules.ContainsKey(StyleSpecificity_PresAttribute)));
    }
    /// <summary>Gets or sets the TryGetAttribute(string, out string).</summary>
    /// <summary>Attempts to perform the TryGetAttribute(string, out string) operation.</summary>
    public bool TryGetAttribute(string name, out string value)
    {
        if (this.Attributes.TryGetValue(name, out object objValue))
        {
            value = objValue?.ToString(); //was previously: objValue.ToString(); (threw NullReferenceException for an attribute stored as null)
            return true;
        }
        if (this.CustomAttributes.TryGetValue(name, out value)) return true;
        // CodeBrix change: the declaration that wins the cascade, wherever it comes from. Upstream returned only what the style
        // attribute or a presentation attribute says, so a property without a member here (mask, writing-mode) had no
        // effect when a style sheet set it. Attribute selectors still see the element's own only: TryGetOwnAttribute.
        if (_styles.TryGetValue(name, out SortedDictionary<int, string> rules) && rules.Count > 0)
        {
            value = rules.Last().Value;
            return true;
        }
        return false;
    }

    // What an attribute selector of a style sheet sees: the attributes of the element and its own style, not what a style
    // sheet has set. A style attribute can hold several declarations of a property and ones with !important; the winner counts.
    internal bool TryGetOwnAttribute(string name, out string value)
    {
        if (!_styles.TryGetValue(name, out var rules)
            || this.Attributes.ContainsKey(name)
            || this.CustomAttributes.ContainsKey(name))
        {
            return TryGetAttribute(name, out value);
        }

        var found = rules.TryGetValue(StyleSpecificity_PresAttribute, out value);
        foreach (var rule in rules)
        {
            if ((rule.Key & StyleSpecificity_InlineStyle) != 0)
            {
                value = rule.Value;
                found = true;
            }
        }

        return found;
    }

    // CodeBrix addition: the text of a style or presentation attribute this element keeps because it has no property of
    // that name (or keeps the word "inherit" of), taken from the declaration with the highest specificity.
    internal bool TryGetStagedStyle(string name, out string value)
    {
        value = null;
        if (!_styles.TryGetValue(name, out var rules) || rules.Count == 0)
            return false;

        value = rules.Last().Value;
        return !string.IsNullOrWhiteSpace(value);
    }

    // CodeBrix addition: converts text the way assigning the attribute would, without assigning it.
    internal bool TryConvertAttribute(string attributeName, string text, out object value)
    {
        value = null;
        var descriptor = FindPropertyDescriptor(attributeName);
        return descriptor?.Converter != null && TryConvert(descriptor, text, out value);
    }

    /// <summary>Gets or sets the HttpClient.</summary>
    protected internal static HttpClient HttpClient { get; } = new HttpClient();

    /// <summary>
    /// Gets the namespaces that element has.
    /// </summary>
    /// <value>Key is prefix and value is namespace.</value>
    public Dictionary<string, string> Namespaces { get; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets the elements namespace as a string.
    /// </summary>
    protected internal string ElementNamespace { get; protected set; } = SvgNamespaces.SvgNamespace;

    /// <summary>
    /// Gets the name of the element.
    /// </summary>
    protected internal string ElementName
    {
        get
        {
            if (string.IsNullOrEmpty(this._elementName))
            {
                // There is special case for SvgDocument as valid attribute is only set on SvgFragment.
                if (SvgElements.ElementNames.TryGetValue(this.GetType(), out var elementName))
                {
                    this._elementName = elementName;
                }
                else if (this is SvgDocument)
                {
                    // The SvgDocument does not have SvgElement attribute set, instead the attitude is used on SvgFragment so there would be duplicate im dictionary.
                    // The SvgDocument is not valid Svg element (that is SvgFragment) and is mainly used as abstraction for document reading and writing.
                    // The ElementName for SvgDocument is set explicitly here as that is the exception to attribute convention used across the codebase.
                    this._elementName = "svg";
                }
            }

            return this._elementName;
        }
        internal set { this._elementName = value; }
    }

    /// <summary>
    /// Gets or sets the color <see cref="SvgPaintServer"/> of this element which drives the currentColor property.
    /// </summary>
    [SvgAttribute("color")]
    public virtual SvgPaintServer Color
    {
        get { return GetAttribute("color", true, SvgPaintServer.NotSet); }
        set { Attributes["color"] = value; }
    }

    /// <summary>
    /// Gets or sets the content of the element.
    /// </summary>
    private string _content;
    /// <summary>Gets or sets the Content.</summary>
    public virtual string Content
    {
        get
        {
            return _content;
        }
        set
        {
            if (_content != null)
            {
                var oldVal = _content;
                _content = value;
                if (_content != oldVal)
                    OnContentChanged(new ContentEventArgs { Content = value });
            }
            else
            {
                _content = value;
                OnContentChanged(new ContentEventArgs { Content = value });
            }
        }
    }

    /// <summary>
    /// Gets an <see cref="EventHandlerList"/> of all events belonging to the element.
    /// </summary>
    protected virtual EventHandlerList Events
    {
        get { return this._eventHandlers; }
    }

    /// <summary>
    /// Occurs when the element is loaded.
    /// </summary>
    public event EventHandler Load
    {
        add { this.Events.AddHandler(_loadEventKey, value); }
        remove { this.Events.RemoveHandler(_loadEventKey, value); }
    }

    /// <summary>
    /// Gets a collection of all child <see cref="SvgElement"/> objects.
    /// </summary>
    public virtual SvgElementCollection Children
    {
        get { return this._children; }
    }

    /// <summary>Gets or sets the Nodes.</summary>
    /// <summary>Performs the Nodes operation.</summary>
    public IList<ISvgNode> Nodes
    {
        get { return this._nodes; }
    }

    /// <summary>Gets or sets the Descendants().</summary>
    /// <summary>Performs the Descendants() operation.</summary>
    public IEnumerable<SvgElement> Descendants()
    {
        return this.AsEnumerable().Descendants();
    }
    private IEnumerable<SvgElement> AsEnumerable()
    {
        yield return this;
    }

    /// <summary>
    /// Gets a value to determine whether the element has children.
    /// </summary>
    public virtual bool HasChildren()
    {
        return (this.Children.Count > 0);
    }

    /// <summary>
    /// Gets the parent <see cref="SvgElement"/>.
    /// </summary>
    /// <value>An <see cref="SvgElement"/> if one exists; otherwise null.</value>
    public virtual SvgElement Parent
    {
        get { return this._parent; }
    }

    /// <summary>Gets or sets the Parents.</summary>
    /// <summary>Performs the Parents operation.</summary>
    public IEnumerable<SvgElement> Parents
    {
        get
        {
            var curr = this;
            while (curr.Parent != null)
            {
                curr = curr.Parent;
                yield return curr;
            }
        }
    }
    /// <summary>Gets or sets the ParentsAndSelf.</summary>
    /// <summary>Performs the ParentsAndSelf operation.</summary>
    public IEnumerable<SvgElement> ParentsAndSelf
    {
        get
        {
            var curr = this;
            yield return curr;
            while (curr.Parent != null)
            {
                curr = curr.Parent;
                yield return curr;
            }
        }
    }

    /// <summary>
    /// Gets the owner <see cref="SvgDocument"/>.
    /// </summary>
    public virtual SvgDocument OwnerDocument
    {
        get
        {
            // CodeBrix change: upstream recursed (Parent.OwnerDocument) once per ancestor, which cost stack in
            // proportion to the nesting depth on every child added while parsing. The same ancestor walk is now a
            // loop, bounded by SvgLimits.MaxParentChainLength so a parent chain that loops back on itself throws
            // instead of overflowing the stack.
            var steps = 0;
            for (var current = this; current != null; current = current.Parent)
            {
                if (current is SvgDocument document)
                    return document;
                if (++steps > SvgLimits.MaxParentChainLength)
                    throw SvgLimits.CreateParentChainTooLongException();
            }

            return null;
        }
    }

    /// <summary>
    /// Gets a collection of element attributes.
    /// </summary>
    protected internal virtual SvgAttributeCollection Attributes
    {
        get
        {
            if (this._attributes == null)
            {
                this._attributes = new SvgAttributeCollection(this);
            }

            return this._attributes;
        }
    }

    /// <summary>Gets or sets the Writing.</summary>
    protected bool Writing { get; set; }

    /// <summary>Gets or sets the GetAttribute.</summary>
    protected internal TAttributeType GetAttribute<TAttributeType>(string attributeName, bool inherited, TAttributeType defaultValue = default(TAttributeType))
    {
        if (Writing)
            return Attributes.GetAttribute(attributeName, defaultValue);
        else
            return Attributes.GetInheritedAttribute(attributeName, inherited, defaultValue);
    }

    /// <summary>
    /// Gets a collection of custom attributes
    /// </summary>
    public SvgCustomAttributeCollection CustomAttributes
    {
        get { return this._customAttributes; }
    }

    /// <summary>
    /// Gets or sets the element transforms.
    /// </summary>
    /// <value>The transforms.</value>
    [SvgAttribute("transform")]
    public SvgTransformCollection Transforms
    {
        get { return GetAttribute<SvgTransformCollection>("transform", false); }
        set
        {
            var old = Transforms;
            if (old != null)
                old.TransformChanged -= Attributes_AttributeChanged;
            value.TransformChanged += Attributes_AttributeChanged;
            Attributes["transform"] = value;
        }
    }

    /// <summary>
    /// Gets or sets the ID of the element.
    /// </summary>
    /// <exception cref="SvgException">The ID is already used within the <see cref="SvgDocument"/>.</exception>
    [SvgAttribute("id")]
    public string ID
    {
        get { return GetAttribute<string>("id", false); }
        set { SetAndForceUniqueID(value, false); }
    }

    /// <summary>
    /// Gets or sets the space handling.
    /// </summary>
    /// <value>The space handling.</value>
    [SvgAttribute("space", SvgAttributeAttribute.XmlNamespace)]
    public virtual XmlSpaceHandling SpaceHandling
    {
        get { return GetAttribute("space", true, XmlSpaceHandling.Inherit); }
        set { Attributes["space"] = value; }
    }

    /// <summary>Gets or sets the SetAndForceUniqueID(string, bool, Action.</summary>
    /// <summary>Sets the AndForceUniqueID(string, bool, Action.</summary>
    public void SetAndForceUniqueID(string value, bool autoForceUniqueID = true, Action<SvgElement, string, string> logElementOldIDNewID = null)
    {
        // Don't do anything if it hasn't changed
        if (string.Compare(ID, value) == 0)
        {
            return;
        }

        if (OwnerDocument != null)
        {
            OwnerDocument.IdManager.Remove(this);
        }

        Attributes["id"] = value;

        if (OwnerDocument != null)
        {
            OwnerDocument.IdManager.AddAndForceUniqueID(this, null, autoForceUniqueID, logElementOldIDNewID);
        }
    }

    /// <summary>
    /// Only used by the ID Manager
    /// </summary>
    /// <param name="newID"></param>
    internal void ForceUniqueID(string newID)
    {
        Attributes["id"] = newID;
    }

    /// <summary>
    /// Called by the underlying <see cref="SvgElement"/> when an element has been added to the
    /// <see cref="Children"/> collection.
    /// </summary>
    /// <param name="child">The <see cref="SvgElement"/> that has been added.</param>
    /// <param name="index">An <see cref="int"/> representing the index where the element was added to the collection.</param>
    protected virtual void AddElement(SvgElement child, int index)
    {
    }

    /// <summary>
    /// Fired when an Element was added to the children of this Element
    /// </summary>
    public event EventHandler<ChildAddedEventArgs> ChildAdded;

    /// <summary>
    /// Calls the <see cref="AddElement"/> method with the specified parameters.
    /// </summary>
    /// <param name="child">The <see cref="SvgElement"/> that has been added.</param>
    /// <param name="index">An <see cref="int"/> representing the index where the element was added to the collection.</param>
    internal void OnElementAdded(SvgElement child, int index)
    {
        this.AddElement(child, index);
        SvgElement sibling = null;
        if (index < (Children.Count - 1))
        {
            sibling = Children[index + 1];
        }
        var handler = ChildAdded;
        if (handler != null)
        {
            handler(this, new ChildAddedEventArgs { NewChild = child, BeforeSibling = sibling });
        }
    }

    /// <summary>
    /// Called by the underlying <see cref="SvgElement"/> when an element has been removed from the
    /// <see cref="Children"/> collection.
    /// </summary>
    /// <param name="child">The <see cref="SvgElement"/> that has been removed.</param>
    protected virtual void RemoveElement(SvgElement child)
    {
    }

    /// <summary>
    /// Calls the <see cref="RemoveElement"/> method with the specified <see cref="SvgElement"/> as the parameter.
    /// </summary>
    /// <param name="child">The <see cref="SvgElement"/> that has been removed.</param>
    internal void OnElementRemoved(SvgElement child)
    {
        this.RemoveElement(child);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SvgElement"/> class.
    /// </summary>
    public SvgElement()
    {
        this._children = new SvgElementCollection(this);
        this._eventHandlers = new EventHandlerList();
        this._elementName = string.Empty;
        this._customAttributes = new SvgCustomAttributeCollection(this);

        //subscribe to attribute events
        Attributes.AttributeChanged += Attributes_AttributeChanged;
        CustomAttributes.AttributeChanged += Attributes_AttributeChanged;
    }

    //dispatch attribute event
    void Attributes_AttributeChanged(object sender, AttributeEventArgs e)
    {
        OnAttributeChanged(e);
    }

    /// <summary>Gets or sets the InitialiseFromXML(XmlReader, SvgDocument).</summary>
    /// <summary>Performs the InitialiseFromXML(XmlReader, SvgDocument) operation.</summary>
    public virtual void InitialiseFromXML(XmlReader reader, SvgDocument document)
    {
        throw new NotImplementedException();
    }

    /// <summary>Derived classes may decide that the element should not be written. For example, the text element shouldn't be written if it's empty.</summary>
    public virtual bool ShouldWriteElement()
    {
        //Write any element who has a name.
        return !string.IsNullOrEmpty(this.ElementName);
    }

    /// <summary>Gets or sets the WriteStartElement(XmlWriter).</summary>
    protected virtual void WriteStartElement(XmlWriter writer)
    {
        if (!string.IsNullOrEmpty(this.ElementName))
        {
            if (string.IsNullOrEmpty(this.ElementNamespace))
                writer.WriteStartElement(this.ElementName);
            else
            {
                var prefix = writer.LookupPrefix(this.ElementNamespace);
                if (prefix == null && !this.ElementNamespace.Equals(SvgNamespaces.SvgNamespace))
                {
                    foreach (var kvp in this.Namespaces)
                    {
                        if (kvp.Value.Equals(this.ElementNamespace) && !string.IsNullOrEmpty(kvp.Key))
                        {
                            prefix = kvp.Key;
                            break;
                        }
                    }
                }
                if (prefix == null)
                    writer.WriteStartElement(this.ElementName, this.ElementNamespace);
                else
                    writer.WriteStartElement(prefix, this.ElementName, this.ElementNamespace);
            }
        }

        this.WriteAttributes(writer);
    }

    /// <summary>Gets or sets the WriteEndElement(XmlWriter).</summary>
    protected virtual void WriteEndElement(XmlWriter writer)
    {
        if (!string.IsNullOrEmpty(this.ElementName))
        {
            writer.WriteEndElement();
        }
    }

    /// <summary>Gets or sets the WriteAttributes(XmlWriter).</summary>
    protected virtual void WriteAttributes(XmlWriter writer)
    {
        // namespaces
        foreach (var ns in Namespaces)
        {
            if (ns.Value.Equals(SvgNamespaces.SvgNamespace) && !string.IsNullOrEmpty(ns.Key))
                continue;
            writer.WriteAttributeString("xmlns", ns.Key, null, ns.Value);
        }

        // properties
        var styles = WritePropertyAttributes(writer);

        // events
        if (AutoPublishEvents)
        {
            foreach (var property in this.GetProperties().Where(x => x.DescriptorType == DescriptorType.Event))
            {
                var evt = property.GetValue(this);

                // if someone has registered publish the attribute
                if (evt != null && !string.IsNullOrEmpty(this.ID))
                {
                    string evtValue = this.ID + "/" + property.AttributeName;
                    WriteAttributeString(writer, property.AttributeName, null, evtValue);
                }
            }
        }

        // add the custom attributes
        var additionalStyleValue = string.Empty;
        foreach (var item in this._customAttributes)
        {
            if (item.Key.Equals("style") && styles.Any())
            {
                additionalStyleValue = item.Value;
                continue;
            }
            var index = item.Key.LastIndexOf(":");
            if (index >= 0)
            {
                var ns = item.Key.Substring(0, index);
                var localName = item.Key.Substring(index + 1);
                WriteAttributeString(writer, localName, ns, item.Value);
            }
            else
                WriteAttributeString(writer, item.Key, null, item.Value);
        }

        // write the style property
        if (styles.Any())
        {
            var styleValues = styles.Select(s => s.Key + ":" + s.Value)
                .Concat(Enumerable.Repeat(additionalStyleValue, 1));
            WriteAttributeString(writer, "style", null, string.Join(";", styleValues));
        }
    }

    private Dictionary<string, string> WritePropertyAttributes(XmlWriter writer)
    {
        var styles = _styles.ToDictionary(_styles => _styles.Key, _styles => _styles.Value.Last().Value);
        var opacityAttributes = new List<ISvgPropertyDescriptor>();
        var opacityValues = new Dictionary<string, float>();

        try
        {
            Writing = true;

            foreach (var property in this.GetProperties())
            {
                if (property.Converter == null)
                {
                    continue;
                }
                if (property.Converter.CanConvertTo(typeof(string)))
                {
                    if (property.AttributeName == "fill-opacity" || property.AttributeName == "stroke-opacity")
                    {
                        opacityAttributes.Add(property);
                        continue;
                    }

                    if (Attributes.ContainsKey(property.AttributeName))
                    {
                        var propertyValue = property.GetValue(this);

                        var forceWrite = false;
                        var writeStyle = property.AttributeName == "fill" || property.AttributeName == "stroke";

                        if (Parent != null)
                        {
                            if (writeStyle && propertyValue == SvgPaintServer.NotSet)
                                continue;

                            if (TryResolveParentAttributeValue(property.AttributeName, out object parentValue))
                            {
                                if ((parentValue == propertyValue)
                                    || ((parentValue != null) && parentValue.Equals(propertyValue)))
                                {
                                    if (writeStyle)
                                        continue;
                                }
                                else
                                    forceWrite = true;
                            }
                        }

                        var hasOpacity = writeStyle;
                        if (hasOpacity)
                        {
                            if (propertyValue is SvgColorServer && ((SvgColorServer)propertyValue).ColorValue.A < 255)
                            {
                                var opacity = ((SvgColorServer)propertyValue).ColorValue.A / 255f;
                                opacityValues.Add(property.AttributeName + "-opacity", opacity);
                            }
                        }

                        // dotnetcore throws exception if input is null
                        // CodeBrix change: paint servers are formatted according to the document being written.
                        //was previously: var value = propertyValue == null ? null : (string)property.Converter.ConvertTo(propertyValue, typeof(string));
                        var context = property.Converter is SvgPaintServerFactory ? OwnerDocument : null;
                        var value = propertyValue == null ? null : (string)property.Converter.ConvertTo(context, System.Globalization.CultureInfo.CurrentCulture, propertyValue, typeof(string));

                        if (propertyValue != null)
                        {
                            //Only write the attribute's value if it is not the default value, not null/empty, or we're forcing the write.
                            if (forceWrite || !string.IsNullOrEmpty(value))
                            {
                                if (writeStyle)
                                {
                                    styles[property.AttributeName] = value;
                                }
                                else
                                {
                                    WriteAttributeString(writer, property.AttributeName, property.AttributeNamespace, value);
                                }
                            }
                        }
                        else if (property.AttributeName == "fill") //if fill equals null, write 'none'
                        {
                            if (writeStyle)
                            {
                                styles[property.AttributeName] = value;
                            }
                            else
                            {
                                WriteAttributeString(writer, property.AttributeName, property.AttributeNamespace, value);
                            }
                        }
                    }
                }
            }

            foreach (var property in opacityAttributes)
            {
                var opacity = 1f;
                var write = false;

                var key = property.AttributeName;
                if (opacityValues.ContainsKey(key))
                {
                    opacity = opacityValues[key];
                    write = true;
                }
                if (Attributes.ContainsKey(key))
                {
                    opacity *= (float)property.GetValue(this);
                    write = true;
                }
                if (write)
                {
                    opacity = (float)Math.Round(opacity, 2, MidpointRounding.AwayFromZero);
                    var value = (string)property.Converter.ConvertTo(opacity, typeof(string));
                    if (!string.IsNullOrEmpty(value))
                        WriteAttributeString(writer, property.AttributeName, property.AttributeNamespace, value);
                }
            }
        }
        finally
        {
            Writing = false;
        }
        return styles;
    }

    private static void WriteAttributeString(XmlWriter writer, string name, string ns, string value)
    {
        if (string.IsNullOrEmpty(ns))
            writer.WriteAttributeString(name, value);
        else
        {
            var prefix = writer.LookupPrefix(ns);
            if (prefix != null)
                ns = null;
            writer.WriteAttributeString(prefix, name, ns, value);
        }
    }

    /// <summary>Gets or sets the AutoPublishEvents.</summary>
    public bool AutoPublishEvents = true;

    private bool TryResolveParentAttributeValue(string attributeKey, out object parentAttributeValue)
    {
        parentAttributeValue = null;

        //attributeKey = char.ToUpper(attributeKey[0]) + attributeKey.Substring(1);

        var currentParent = Parent;
        var resolved = false;
        while (currentParent != null)
        {
            if (currentParent.Attributes.ContainsKey(attributeKey))
            {
                resolved = true;
                parentAttributeValue = currentParent.Attributes[attributeKey];
                if (parentAttributeValue != null)
                    break;
            }
            currentParent = currentParent.Parent;
        }

        return resolved;
    }

    /// <summary>
    /// Write this SvgElement out using a given XmlWriter.
    /// </summary>
    /// <param name="writer">The XmlWriter to use.</param>
    /// <remarks>
    /// Recommendation is to create an XmlWriter by calling a factory method,<br/>
    /// e.g. <see cref="XmlWriter.Create(System.IO.Stream)"/>,
    /// as per <a href="https://docs.microsoft.com/dotnet/api/system.xml.xmltextwriter#remarks">Microsoft documentation</a>.<br/>
    /// <br/>
    /// However, unlike an <see cref="XmlTextWriter"/> created via 'new XmlTextWriter()',<br/>
    /// a factory-constructed XmlWriter will not flush output until it is closed<br/>
    /// (normally via a using statement), or unless the client explicitly calls <see cref="XmlWriter.Flush()"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The element tree being written is nested deeper than
    /// <see cref="SvgLimits.MaxElementNestingDepth"/>; only a tree built in code can be.</exception>
    public virtual void Write(XmlWriter writer)
    {
        if (ShouldWriteElement())
        {
            // CodeBrix change: writing recurses once per nesting level (Write -> WriteChildren -> Write), so the
            // depth is capped at the same limit the loaders enforce, failing with a normal exception rather than
            // a stack overflow for a tree built in code.
            if (_writeDepth >= SvgLimits.MaxElementNestingDepth)
            {
                throw new InvalidOperationException(
                    "The element tree is nested deeper than SvgLimits.MaxElementNestingDepth (" + SvgLimits.MaxElementNestingDepth + ") and cannot be written.");
            }

            _writeDepth++;
            try
            {
                this.WriteStartElement(writer);
                this.WriteChildren(writer);
                this.WriteEndElement(writer);
            }
            finally
            {
                _writeDepth--;
            }
        }
    }

    // How many elements are being written on this thread, outermost to innermost.
    [ThreadStatic]
    private static int _writeDepth;

    /// <summary>Gets or sets the WriteChildren(XmlWriter).</summary>
    protected virtual void WriteChildren(XmlWriter writer)
    {
        // CodeBrix change: a writer that indents puts line breaks between child elements until it has seen text, and
        // in a text element they are white space of the text. Empty text tells the writer to leave the content alone.
        if (this is SvgTextBase && this.HasChildren())
        {
            if (writer.Settings?.Indent == true)
                writer.WriteString(string.Empty);
            else if (writer is XmlTextWriter { Formatting: Formatting.Indented })
                writer.WriteRaw(string.Empty); // the older writer takes no notice of an empty string
        }

        if (this.Nodes.Any())
        {
            SvgContentNode content;
            foreach (var node in this.Nodes)
            {
                content = node as SvgContentNode;
                if (content == null)
                {
                    ((SvgElement)node).Write(writer);
                }
                else if (!string.IsNullOrEmpty(content.Content))
                {
                    writer.WriteString(content.Content);
                }
            }
        }
        else
        {
            //write the content
            if (!String.IsNullOrEmpty(this.Content))
                writer.WriteString(this.Content);

            //write all children
            foreach (SvgElement child in this.Children)
            {
                child.Write(writer);
            }
        }
    }

    /// <summary>
    /// Creates a new object that is a copy of the current instance.
    /// </summary>
    /// <returns>
    /// A new object that is a copy of this instance.
    /// </returns>
    public virtual object Clone()
    {
        return DeepCopy();
    }

    /// <summary>Gets or sets the DeepCopy().</summary>
    /// <summary>Performs the DeepCopy() operation.</summary>
    public abstract SvgElement DeepCopy();

    ISvgNode ISvgNode.DeepCopy()
    {
        return DeepCopy();
    }

    // The elements whose children still have to be copied by the deep copy running on this thread; null when
    // no deep copy is running. The outermost DeepCopy<T> call owns and drains it.
    [ThreadStatic]
    private static Queue<KeyValuePair<SvgElement, SvgElement>> _pendingChildCopies;

    /// <summary>Gets or sets the DeepCopy.</summary>
    /// <summary>Creates a deep copy of this element.</summary>
    public virtual SvgElement DeepCopy<T>() where T : SvgElement, new()
    {
        // CodeBrix change: upstream copied each child by calling child.DeepCopy() from inside this method, so a
        // deep copy recursed once per nesting level and a deeply nested document overflowed the stack. Each call
        // now copies only its own element; the children are queued and copied by the outermost call in a loop.
        // Subclass overrides keep working unchanged: they still post-process the copy their base call returns,
        // and the outermost call returns only after the whole subtree has been copied.
        var pending = _pendingChildCopies;
        var outermost = pending == null;
        if (outermost)
        {
            _pendingChildCopies = pending = new Queue<KeyValuePair<SvgElement, SvgElement>>();
        }

        try
        {
            var newObj = new T
            {
                Content = Content,
                ElementName = ElementName
            };

            //if (this.Parent != null)
            //    this.Parent.Children.Add(newObj);

            foreach (var attribute in Attributes)
            {
                var value = attribute.Value is ICloneable ? ((ICloneable)attribute.Value).Clone() : attribute.Value;
                newObj.Attributes.Add(attribute.Key, value);
            }

            //was previously: foreach (var child in Children) newObj.Children.Add(child.DeepCopy());
            pending.Enqueue(new KeyValuePair<SvgElement, SvgElement>(this, newObj));

            foreach (var property in this.GetProperties().Where(x => x.DescriptorType == DescriptorType.Event))
            {
                var evt = property.GetValue(this);

                // if someone has registered also register here
                if (evt != null)
                {
                    if (property.AttributeName == "MouseDown")
                        newObj.MouseDown += delegate { };
                    else if (property.AttributeName == "MouseUp")
                        newObj.MouseUp += delegate { };
                    else if (property.AttributeName == "MouseOver")
                        newObj.MouseOver += delegate { };
                    else if (property.AttributeName == "MouseOut")
                        newObj.MouseOut += delegate { };
                    else if (property.AttributeName == "MouseMove")
                        newObj.MouseMove += delegate { };
                    else if (property.AttributeName == "MouseScroll")
                        newObj.MouseScroll += delegate { };
                    else if (property.AttributeName == "Click")
                        newObj.Click += delegate { };
                    else if (property.AttributeName == "Change") // text element
                        (newObj as SvgText).Change += delegate { };
                }
            }
            foreach (var attribute in CustomAttributes)
                newObj.CustomAttributes.Add(attribute.Key, attribute.Value);

            //was previously: the Nodes copy ran here; it needs the copied children, so it now runs in CopyQueuedChildren.

            foreach (var style in _styles)
                foreach (var pair in style.Value)
                    newObj.AddStyle(style.Key, pair.Value, pair.Key);

            if (outermost)
            {
                while (pending.Count > 0)
                {
                    var queued = pending.Dequeue();
                    queued.Key.CopyQueuedChildren(queued.Value);
                }
            }

            return newObj;
        }
        finally
        {
            if (outermost)
            {
                _pendingChildCopies = null;
            }
        }
    }

    // Copies this element's children (each copy queues its own children) and then its mixed content nodes
    // into newObj - the part of DeepCopy<T> that upstream ran inline.
    private void CopyQueuedChildren(SvgElement newObj)
    {
        foreach (var child in Children)
            newObj.Children.Add(child.DeepCopy());

        foreach (var node in Nodes)
        {
            if (node is SvgElement)
            {
                var index = Children.IndexOf((SvgElement)node);
                if (index >= 0)
                {
                    newObj.Nodes.Add(newObj.Children[index]);
                    continue;
                }
            }
            newObj.Nodes.Add(node.DeepCopy());
        }
    }

    /// <summary>
    /// Fired when an Attribute of this Element has changed
    /// </summary>
    public event EventHandler<AttributeEventArgs> AttributeChanged;

    /// <summary>Gets or sets the OnAttributeChanged(AttributeEventArgs).</summary>
    protected void OnAttributeChanged(AttributeEventArgs args)
    {
        var handler = AttributeChanged;
        if (handler != null)
        {
            handler(this, args);
        }
    }

    /// <summary>
    /// Fired when an Attribute of this Element has changed
    /// </summary>
    public event EventHandler<ContentEventArgs> ContentChanged;

    /// <summary>Gets or sets the OnContentChanged(ContentEventArgs).</summary>
    protected void OnContentChanged(ContentEventArgs args)
    {
        var handler = ContentChanged;
        if (handler != null)
        {
            handler(this, args);
        }
    }

    #region graphical EVENTS

    /*
        onfocusin = "<anything>"
        onfocusout = "<anything>"
        onactivate = "<anything>"
        onclick = "<anything>"
        onmousedown = "<anything>"
        onmouseup = "<anything>"
        onmouseover = "<anything>"
        onmousemove = "<anything>"
        onmouseout = "<anything>"
     */

    /// <summary>
    /// Use this method to provide your implementation ISvgEventCaller which can register Actions
    /// and call them if one of the events occurs. Make sure, that your SvgElement has a unique ID.
    /// The SvgTextElement overwrites this and registers the Change event tor its text content.
    /// </summary>
    /// <param name="caller"></param>
    public virtual void RegisterEvents(ISvgEventCaller caller)
    {
        if (caller != null && !string.IsNullOrEmpty(this.ID))
        {
            var rpcID = this.ID + "/";

            caller.RegisterAction(rpcID + "onclick", CreateMouseEventAction(RaiseMouseClick));
            caller.RegisterAction(rpcID + "onmousedown", CreateMouseEventAction(RaiseMouseDown));
            caller.RegisterAction(rpcID + "onmouseup", CreateMouseEventAction(RaiseMouseUp));
            caller.RegisterAction(rpcID + "onmousemove", CreateMouseEventAction(RaiseMouseMove));
            caller.RegisterAction(rpcID + "onmouseover", CreateMouseEventAction(RaiseMouseOver));
            caller.RegisterAction(rpcID + "onmouseout", CreateMouseEventAction(RaiseMouseOut));
            caller.RegisterAction<int, bool, bool, bool, string>(rpcID + "onmousescroll", OnMouseScroll);
        }
    }

    /// <summary>
    /// Use this method to provide your implementation ISvgEventCaller to unregister Actions
    /// </summary>
    /// <param name="caller"></param>
    public virtual void UnregisterEvents(ISvgEventCaller caller)
    {
        if (caller != null && !string.IsNullOrEmpty(this.ID))
        {
            var rpcID = this.ID + "/";

            caller.UnregisterAction(rpcID + "onclick");
            caller.UnregisterAction(rpcID + "onmousedown");
            caller.UnregisterAction(rpcID + "onmouseup");
            caller.UnregisterAction(rpcID + "onmousemove");
            caller.UnregisterAction(rpcID + "onmousescroll");
            caller.UnregisterAction(rpcID + "onmouseover");
            caller.UnregisterAction(rpcID + "onmouseout");
        }
    }

    /// <summary>Gets or sets the Click.</summary>
    /// <summary>Occurs when the Click event is raised.</summary>
    [SvgAttribute("onclick")]
    public event EventHandler<MouseArg> Click;

    /// <summary>Gets or sets the MouseDown.</summary>
    /// <summary>Occurs when the MouseDown event is raised.</summary>
    [SvgAttribute("onmousedown")]
    public event EventHandler<MouseArg> MouseDown;

    /// <summary>Gets or sets the MouseUp.</summary>
    /// <summary>Occurs when the MouseUp event is raised.</summary>
    [SvgAttribute("onmouseup")]
    public event EventHandler<MouseArg> MouseUp;

    /// <summary>Gets or sets the MouseMove.</summary>
    /// <summary>Occurs when the MouseMove event is raised.</summary>
    [SvgAttribute("onmousemove")]
    public event EventHandler<MouseArg> MouseMove;

    /// <summary>Gets or sets the MouseScroll.</summary>
    /// <summary>Occurs when the MouseScroll event is raised.</summary>
    [SvgAttribute("onmousescroll")]
    public event EventHandler<MouseScrollArg> MouseScroll;

    /// <summary>Gets or sets the MouseOver.</summary>
    /// <summary>Occurs when the MouseOver event is raised.</summary>
    [SvgAttribute("onmouseover")]
    public event EventHandler<MouseArg> MouseOver;

    /// <summary>Gets or sets the MouseOut.</summary>
    /// <summary>Occurs when the MouseOut event is raised.</summary>
    [SvgAttribute("onmouseout")]
    public event EventHandler<MouseArg> MouseOut;

    /// <summary>Gets or sets the CreateMouseEventAction(Action.</summary>
    protected Action<float, float, int, int, bool, bool, bool, string> CreateMouseEventAction(Action<object, MouseArg> eventRaiser)
    {
        return (x, y, button, clickCount, altKey, shiftKey, ctrlKey, sessionID) =>
            eventRaiser(this, new MouseArg { x = x, y = y, Button = button, ClickCount = clickCount, AltKey = altKey, ShiftKey = shiftKey, CtrlKey = ctrlKey, SessionID = sessionID });
    }

    //click
    /// <summary>Gets or sets the RaiseMouseClick(object, MouseArg).</summary>
    protected void RaiseMouseClick(object sender, MouseArg e)
    {
        var handler = Click;
        if (handler != null)
        {
            handler(sender, e);
        }
    }

    //down
    /// <summary>Gets or sets the RaiseMouseDown(object, MouseArg).</summary>
    protected void RaiseMouseDown(object sender, MouseArg e)
    {
        var handler = MouseDown;
        if (handler != null)
        {
            handler(sender, e);
        }
    }

    //up
    /// <summary>Gets or sets the RaiseMouseUp(object, MouseArg).</summary>
    protected void RaiseMouseUp(object sender, MouseArg e)
    {
        var handler = MouseUp;
        if (handler != null)
        {
            handler(sender, e);
        }
    }

    /// <summary>Gets or sets the RaiseMouseMove(object, MouseArg).</summary>
    protected void RaiseMouseMove(object sender, MouseArg e)
    {
        var handler = MouseMove;
        if (handler != null)
        {
            handler(sender, e);
        }
    }

    //over
    /// <summary>Gets or sets the RaiseMouseOver(object, MouseArg).</summary>
    protected void RaiseMouseOver(object sender, MouseArg args)
    {
        var handler = MouseOver;
        if (handler != null)
        {
            handler(sender, args);
        }
    }

    //out
    /// <summary>Gets or sets the RaiseMouseOut(object, MouseArg).</summary>
    protected void RaiseMouseOut(object sender, MouseArg args)
    {
        var handler = MouseOut;
        if (handler != null)
        {
            handler(sender, args);
        }
    }

    //scroll
    /// <summary>Gets or sets the OnMouseScroll(int, bool, bool, bool, string).</summary>
    protected void OnMouseScroll(int scroll, bool ctrlKey, bool shiftKey, bool altKey, string sessionID)
    {
        RaiseMouseScroll(this, new MouseScrollArg { Scroll = scroll, AltKey = altKey, ShiftKey = shiftKey, CtrlKey = ctrlKey, SessionID = sessionID });
    }

    /// <summary>Gets or sets the RaiseMouseScroll(object, MouseScrollArg).</summary>
    protected void RaiseMouseScroll(object sender, MouseScrollArg e)
    {
        var handler = MouseScroll;
        if (handler != null)
        {
            handler(sender, e);
        }
    }

    #endregion graphical EVENTS
}

/// <summary>Gets or sets the SVGArg.</summary>
/// <summary>Represents the <see cref="SVGArg"/> class.</summary>
public class SVGArg : EventArgs
{
    /// <summary>Gets or sets the SessionID.</summary>
    public string SessionID;
}

/// <summary>
/// Describes the Attribute which was set
/// </summary>
public class AttributeEventArgs : SVGArg
{
    /// <summary>Gets or sets the Attribute.</summary>
    public string Attribute;
    /// <summary>Gets or sets the Value.</summary>
    public object Value;
}

/// <summary>
/// Describes the Content of this which was set
/// </summary>
public class ContentEventArgs : SVGArg
{
    /// <summary>Gets or sets the Content.</summary>
    public string Content;
}

/// <summary>
/// Describes the Attribute which was set
/// </summary>
public class ChildAddedEventArgs : SVGArg
{
    /// <summary>Gets or sets the NewChild.</summary>
    public SvgElement NewChild;
    /// <summary>Gets or sets the BeforeSibling.</summary>
    public SvgElement BeforeSibling;
}

//deriving class registers event actions and calls the actions if the event occurs
/// <summary>Gets or sets the ISvgEventCaller.</summary>
/// <summary>Defines the <see cref="ISvgEventCaller"/> interface.</summary>
public interface ISvgEventCaller
{
    /// <summary>Gets or sets the RegisterAction(string, Action).</summary>
    void RegisterAction(string rpcID, Action action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1>(string rpcID, Action<T1> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2>(string rpcID, Action<T1, T2> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2, T3>(string rpcID, Action<T1, T2, T3> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2, T3, T4>(string rpcID, Action<T1, T2, T3, T4> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2, T3, T4, T5>(string rpcID, Action<T1, T2, T3, T4, T5> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2, T3, T4, T5, T6>(string rpcID, Action<T1, T2, T3, T4, T5, T6> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2, T3, T4, T5, T6, T7>(string rpcID, Action<T1, T2, T3, T4, T5, T6, T7> action);
    /// <summary>Gets or sets the RegisterAction.</summary>
    void RegisterAction<T1, T2, T3, T4, T5, T6, T7, T8>(string rpcID, Action<T1, T2, T3, T4, T5, T6, T7, T8> action);
    /// <summary>Gets or sets the UnregisterAction(string).</summary>
    void UnregisterAction(string rpcID);
}

/// <summary>
/// Represents the state of the mouse at the moment the event occurred.
/// </summary>
public class MouseArg : SVGArg
{
    /// <summary>Gets or sets the x.</summary>
    public float x;
    /// <summary>Gets or sets the y.</summary>
    public float y;

    /// <summary>
    /// 1 = left, 2 = middle, 3 = right
    /// </summary>
    public int Button;

    /// <summary>
    /// Amount of mouse clicks, e.g. 2 for double click
    /// </summary>
    public int ClickCount = -1;

    /// <summary>
    /// Alt modifier key pressed
    /// </summary>
    public bool AltKey;

    /// <summary>
    /// Shift modifier key pressed
    /// </summary>
    public bool ShiftKey;

    /// <summary>
    /// Control modifier key pressed
    /// </summary>
    public bool CtrlKey;
}

/// <summary>
/// Represents a string argument
/// </summary>
public class StringArg : SVGArg
{
    /// <summary>Gets or sets the s.</summary>
    public string s;
}

/// <summary>Gets or sets the MouseScrollArg.</summary>
/// <summary>Represents the <see cref="MouseScrollArg"/> class.</summary>
public class MouseScrollArg : SVGArg
{
    /// <summary>Gets or sets the Scroll.</summary>
    public int Scroll;

    /// <summary>
    /// Alt modifier key pressed
    /// </summary>
    public bool AltKey;

    /// <summary>
    /// Shift modifier key pressed
    /// </summary>
    public bool ShiftKey;

    /// <summary>
    /// Control modifier key pressed
    /// </summary>
    public bool CtrlKey;
}

/// <summary>Gets or sets the ISvgNode.</summary>
/// <summary>Defines the <see cref="ISvgNode"/> interface.</summary>
public interface ISvgNode
{
    /// <summary>Gets or sets the Content.</summary>
    string Content { get; }

    /// <summary>
    /// Create a deep copy of this <see cref="ISvgNode"/>.
    /// </summary>
    /// <returns>A deep copy of this <see cref="ISvgNode"/></returns>
    ISvgNode DeepCopy();
}

/// <summary>This interface mostly indicates that a node is not to be drawn when rendering the SVG.</summary>
public interface ISvgDescriptiveElement
{
}

internal interface ISvgElement
{
    SvgElement Parent { get; }
    SvgElementCollection Children { get; }
    IList<ISvgNode> Nodes { get; }

}
