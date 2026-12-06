using System;

namespace CodeBrix.SvgParse;

/// <summary>
/// The robustness limits that keep a malformed or hostile document from exhausting the stack.
/// A stack overflow cannot be caught and ends the host process, so every place in this library
/// that follows a reference or walks a tree either works without recursion, detects cycles, or
/// stops at one of these limits.
/// </summary>
/// <remarks>
/// The values are far beyond anything a real document needs; they exist only to turn a pathological
/// document into a normal, catchable outcome.
/// </remarks>
public static class SvgLimits
{
    /// <summary>
    /// The deepest element nesting the loaders accept, counting the root &lt;svg&gt; element as depth 1.
    /// A document nested deeper fails to load with an <see cref="SvgException"/>. Serializing an element
    /// tree built in code that is nested deeper than this throws <see cref="InvalidOperationException"/>.
    /// The value matches the default nesting limit of the resvg/usvg SVG parser.
    /// </summary>
    public const int MaxElementNestingDepth = 1024;

    /// <summary>
    /// The longest <c>xlink:href</c> chain followed when a gradient property falls back to the gradient it
    /// references. Beyond this length, and wherever the chain returns to a gradient that is already being
    /// resolved (a reference cycle), the reference is ignored and the gradient uses its own or default value,
    /// as the SVG specification prescribes for an invalid reference. The same limit caps nested CSS
    /// <c>@import</c> chains in the browser-compatibility loader.
    /// </summary>
    public const int MaxReferenceChainLength = 128;

    /// <summary>
    /// The longest <see cref="SvgElement.Parent"/> chain the library walks when it resolves inherited
    /// attributes or the owner document, or adds a child. Only a corrupted tree (a parent chain that loops
    /// back on itself) or a tree built in code to an absurd depth can reach it; the walk then throws
    /// <see cref="InvalidOperationException"/> instead of running forever.
    /// </summary>
    public const int MaxParentChainLength = 65536;

    internal static InvalidOperationException CreateParentChainTooLongException()
    {
        return new InvalidOperationException(
            "An element's parent chain is longer than SvgLimits.MaxParentChainLength (" + MaxParentChainLength
            + "): it loops back on itself, or the tree is nested unreasonably deep.");
    }
}
