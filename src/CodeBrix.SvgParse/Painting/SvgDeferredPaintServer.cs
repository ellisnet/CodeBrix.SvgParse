using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// A wrapper for a paint server which isn't defined currently in the parse process,
/// but should be defined by the time the image needs to render.
///
/// Compared to the original upstream file, this Svg.Custom override keeps track of the
/// document that originally parsed the deferred paint server. The upstream implementation
/// resolved deferred <c>url(...)</c> paint servers through <c>styleOwner.OwnerDocument</c>
/// only, which is fine for direct rendering but breaks our retained-scene expansion of
/// external/internal <c>&lt;use&gt;</c> content because referenced elements are temporarily
/// reparented to inherit local styles. When that happens, the style owner can point at a
/// different document than the one that actually declared the gradient or pattern.
///
/// This override mirrors the old submodule fix from Svg.Custom instead: it captures the
/// source document during parsing, prefers that document during deferred resolution, and
/// preserves it across deep copies so the original paint server lookup stays stable.
/// </summary>
[TypeConverter(typeof(SvgDeferredPaintServerFactory))]
public partial class SvgDeferredPaintServer : SvgPaintServer
{
    private bool _serverLoaded;

    // The currentColor servers being resolved on this thread (CodeBrix: guards color="currentColor").
    [ThreadStatic]
    private static HashSet<SvgDeferredPaintServer> _currentColorServersResolving;

    private SvgPaintServer _concreteServer;
    private SvgPaintServer _fallbackServer;

    // TODO: In the future, consider refactoring deferred paint server resolution so that
    // the source document is threaded through the resolution pipeline (e.g. via EnsureServer)
    // rather than stored directly on each paint server instance. This would eliminate the
    // need to carry and clone a Document reference on every SvgDeferredPaintServer.
    /// <summary>Gets or sets the Document.</summary>
    public SvgDocument Document { get; set; }

    /// <summary>Gets or sets the DeferredId.</summary>
    public string DeferredId { get; set; }

    /// <summary>Gets or sets the FallbackServer.</summary>
    public SvgPaintServer FallbackServer { get; private set; }

    /// <summary>Gets or sets the SvgDeferredPaintServer().</summary>
    /// <summary>Initializes a new instance of the <see cref="SvgDeferredPaintServer"/> class.</summary>
    public SvgDeferredPaintServer()
    {
    }

    // TODO: In the future, consider consolidating this constructor with the
    // (SvgDocument, string, SvgPaintServer) overload so there is a single constructor
    // path that captures the source document and supports fallback servers.
    /// <summary>Gets or sets the SvgDeferredPaintServer(SvgDocument, string).</summary>
    /// <summary>Initializes a new instance of the <see cref="SvgDeferredPaintServer"/> class with the specified parameters.</summary>
    public SvgDeferredPaintServer(SvgDocument document, string id)
    {
        Document = document;
        DeferredId = id;
    }

    // The original SVG file only preserved the source document for the
    // (SvgDocument, string) overload. We also need it for url(...) values that include a
    // fallback paint server, otherwise deferred resolution loses the original document as
    // soon as the node is cloned or temporarily reparented under a <use> host.
    /// <summary>Gets or sets the SvgDeferredPaintServer(SvgDocument, string, SvgPaintServer).</summary>
    /// <summary>Initializes a new instance of the <see cref="SvgDeferredPaintServer"/> class with the specified parameters.</summary>
    public SvgDeferredPaintServer(SvgDocument document, string id, SvgPaintServer fallbackServer)
        : this(id, fallbackServer)
    {
        Document = document;
    }

    /// <summary>
    /// Initializes new instance of <see cref="SvgDeferredPaintServer"/> class.
    /// </summary>
    /// <param name="id">&lt;FuncIRI&gt;, &lt;IRI&gt; or &quot;currentColor&quot;.</param>
    public SvgDeferredPaintServer(string id)
        : this(id, null)
    {
    }

    /// <summary>
    /// Initializes new instance of <see cref="SvgDeferredPaintServer"/> class.
    /// </summary>
    /// <param name="id">&lt;FuncIRI&gt;, &lt;IRI&gt; or &quot;currentColor&quot;.</param>
    /// <param name="fallbackServer">&quot;none&quot;, &quot;currentColor&quot; or <see cref="SvgColorServer"/> server.</param>
    public SvgDeferredPaintServer(string id, SvgPaintServer fallbackServer)
    {
        DeferredId = id;
        FallbackServer = fallbackServer;
    }

    /// <summary>Gets or sets the EnsureServer(SvgElement).</summary>
    /// <summary>Performs the EnsureServer(SvgElement) operation.</summary>
    public void EnsureServer(SvgElement styleOwner)
    {
        if (!_serverLoaded && styleOwner != null)
        {
            if (DeferredId == "currentColor")
            {
                // CodeBrix change: color="currentColor" makes the color property's own value this deferred
                // server, so reading e.Color below re-entered EnsureServer on the same instance until the
                // stack overflowed. A re-entered resolution now reports "inherit" (see TryGet), which is what
                // currentColor means on the color property itself.
                var resolving = _currentColorServersResolving ??= new HashSet<SvgDeferredPaintServer>(ReferenceEqualityComparer.Instance);
                if (!resolving.Add(this))
                {
                    return;
                }

                try
                {
                    var colorElement = styleOwner.ParentsAndSelf.OfType<SvgElement>().FirstOrDefault(
                        e => e.Color != None && e.Color != NotSet && e.Color != Inherit);

                    _concreteServer = colorElement?.Color;

                    // A color property that is itself currentColor resolves to the inherited color; hand out that
                    // color rather than the nested deferred server.
                    if (_concreteServer is SvgDeferredPaintServer nested && string.Equals(nested.DeferredId, "currentColor", StringComparison.Ordinal))
                    {
                        _concreteServer = TryGet<SvgPaintServer>(nested, colorElement);
                    }

                    // CodeBrix change: where no element sets color, currentColor is the initial value of color: black, as in
                    // browsers. Upstream left the server unresolved (null), so a gradient stop that uses it was lost.
                    _concreteServer ??= new SvgColorServer(SvgColor.Black);
                }
                finally
                {
                    resolving.Remove(this);
                }
            }
            else
            {
                // Prefer the document captured when the paint server was parsed. The
                // original upstream code always used styleOwner.OwnerDocument, but our
                // retained scene compiler intentionally changes the temporary parent to let
                // inherited styles come from the <use> host. Paint server lookup must stay
                // anchored to the document that defined the referenced gradient/pattern.
                var document = Document ?? styleOwner.OwnerDocument;
                _concreteServer = document?.IdManager.GetElementById(DeferredId) as SvgPaintServer;

                _fallbackServer = FallbackServer;
                if (_fallbackServer == null)
                    _fallbackServer = None;
                else if (!(_fallbackServer is SvgColorServer ||
                    (_fallbackServer is SvgDeferredPaintServer && string.Equals(((SvgDeferredPaintServer)_fallbackServer).DeferredId, "currentColor"))))
                    _fallbackServer = Inherit;
            }
            _serverLoaded = true;
        }
    }

    /// <summary>Gets or sets the DeepCopy().</summary>
    /// <inheritdoc />
    public override SvgElement DeepCopy()
    {
        return DeepCopy<SvgDeferredPaintServer>();
    }

    /// <summary>Gets or sets the DeepCopy.</summary>
    /// <inheritdoc />
    public override SvgElement DeepCopy<T>()
    {
        var newObj = base.DeepCopy<T>() as SvgDeferredPaintServer;

        // The original source copied the deferred identifier and fallback server only.
        // We also carry the captured document forward so cloned retained nodes keep
        // resolving deferred paint servers against the same source document.
        newObj.Document = Document;
        newObj.DeferredId = DeferredId;
        newObj.FallbackServer = FallbackServer?.DeepCopy() as SvgPaintServer;
        return newObj;
    }

    /// <summary>Gets or sets the Equals(object).</summary>
    /// <inheritdoc />
    public override bool Equals(object obj)
    {
        var other = obj as SvgDeferredPaintServer;
        if (other == null)
            return false;

        return DeferredId == other.DeferredId;
    }

    /// <summary>Gets or sets the GetHashCode().</summary>
    /// <inheritdoc />
    public override int GetHashCode()
    {
        return DeferredId == null ? 0 : DeferredId.GetHashCode();
    }

    /// <summary>Gets or sets the ToString().</summary>
    /// <inheritdoc />
    public override string ToString()
    {
        return ToString(null);
    }

    // CodeBrix addition: the fallback color is formatted with the setting of the document being written.
    internal string ToString(SvgDocument document)
    {
        if (string.IsNullOrEmpty(DeferredId))
            return string.Empty;
        if (FallbackServer == null)
            return DeferredId;
        var fallback = FallbackServer switch
        {
            SvgColorServer color => color.ToString(document),
            SvgDeferredPaintServer deferred => deferred.ToString(document),
            _ => FallbackServer.ToString()
        };
        return new StringBuilder(DeferredId).Append(" ").Append(fallback).ToString();
    }

    /// <summary>Gets or sets the TryGet.</summary>
    /// <summary>Attempts to perform the TryGet operation.</summary>
    public static T TryGet<T>(SvgPaintServer server, SvgElement parent) where T : SvgPaintServer
    {
        if (!(server is SvgDeferredPaintServer))
            return server as T;

        var deferred = (SvgDeferredPaintServer)server;
        deferred.EnsureServer(parent);
        if (!deferred._serverLoaded && _currentColorServersResolving?.Contains(deferred) == true)
        {
            // Re-entered while this currentColor server is being resolved (color="currentColor"): inherit.
            return Inherit as T;
        }

        return (deferred._concreteServer ?? deferred._fallbackServer) as T;
    }
}
