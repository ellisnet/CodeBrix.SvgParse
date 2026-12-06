using System;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

public abstract partial class SvgElement
{
    /// <summary>
    /// Runs <paramref name="factory"/> while this element's <see cref="Parent"/> temporarily is
    /// <paramref name="temporaryParent"/>, then puts the original parent back (also when
    /// <paramref name="factory"/> throws). Inherited properties, <c>currentColor</c> and
    /// <see cref="OwnerDocument"/> resolve through <paramref name="temporaryParent"/> meanwhile; the
    /// children collections of both parents are not changed.
    /// </summary>
    /// <remarks>
    /// A renderer uses this to give the element a <c>&lt;use&gt;</c> references the <c>&lt;use&gt;</c> element's
    /// inherited styles while it compiles the referenced content. The call is not thread-safe with respect to
    /// other readers of the same element.
    /// </remarks>
    /// <typeparam name="TResult">The type <paramref name="factory"/> returns.</typeparam>
    /// <param name="temporaryParent">The parent to use while <paramref name="factory"/> runs.</param>
    /// <param name="factory">The work to run with the temporary parent.</param>
    /// <returns>What <paramref name="factory"/> returns.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="temporaryParent"/> or <paramref name="factory"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="temporaryParent"/> is this element or one of its
    /// descendants, so the parent chain would loop back on itself (for example a <c>&lt;use&gt;</c> that references
    /// its own ancestor).</exception>
    public TResult WithTemporaryParent<TResult>(SvgElement temporaryParent, Func<TResult> factory)
    {
        if (temporaryParent is null)
        {
            throw new ArgumentNullException(nameof(temporaryParent));
        }

        if (factory is null)
        {
            throw new ArgumentNullException(nameof(factory));
        }

        // CodeBrix change: a parent chain that loops back on itself made every later inherited-attribute lookup
        // recurse forever; refuse it up front.
        ThrowIfParentWouldCreateCycle(temporaryParent);

        var originalParent = _parent;
        try
        {
            _parent = temporaryParent;
            return factory();
        }
        finally
        {
            _parent = originalParent;
        }
    }

    /// <summary>
    /// Sets the <see cref="Parent"/> of an element that is not in any <see cref="Children"/> collection, without
    /// adding it to <paramref name="parent"/>'s children. Inherited properties, <c>currentColor</c> and
    /// <see cref="OwnerDocument"/> then resolve through <paramref name="parent"/>. Pass null to detach it again.
    /// </summary>
    /// <remarks>
    /// Meant for helper elements a renderer creates for itself (for example a style source scoped to an
    /// <c>&lt;a&gt;</c> element); such an element is not part of the document tree, is not registered with the
    /// document's id manager and is never serialized.
    /// </remarks>
    /// <param name="parent">The parent to resolve inheritance through, or null.</param>
    /// <exception cref="InvalidOperationException">This element is a child in its current parent's
    /// <see cref="Children"/> collection (remove it from there first), or <paramref name="parent"/> is this element
    /// or one of its descendants.</exception>
    public void SetDetachedParent(SvgElement parent)
    {
        if (_parent != null && _parent.Children.Contains(this))
        {
            throw new InvalidOperationException("The element is in its parent's Children collection; remove it from there before giving it a detached parent.");
        }

        if (parent != null)
        {
            ThrowIfParentWouldCreateCycle(parent);
        }

        _parent = parent;
    }

    private void ThrowIfParentWouldCreateCycle(SvgElement parent)
    {
        var steps = 0;
        for (var current = parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, this))
            {
                throw new InvalidOperationException("The element cannot be given this parent: the element is the parent itself or one of its ancestors, so the parent chain would loop back on itself.");
            }

            if (++steps > SvgLimits.MaxParentChainLength)
            {
                throw SvgLimits.CreateParentChainTooLongException();
            }
        }
    }
}
