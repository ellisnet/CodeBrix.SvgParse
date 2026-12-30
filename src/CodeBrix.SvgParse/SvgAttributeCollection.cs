using System;
using System.Collections.Generic;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

/// <summary>
/// Svg.Custom override of the upstream attribute collection.
///
/// The upstream implementation returns the exact same deferred paint server instance when an
/// inheritable property such as <c>fill="currentColor"</c> flows from a parent element to a
/// child. That is usually fine for concrete colors, but it breaks once the deferred server has
/// cached the parent's computed <c>color</c>: descendants that override <c>color</c> keep
/// rendering with the parent's color instead of resolving <c>currentColor</c> for themselves.
///
/// We keep the original inheritance logic intact and only clone inherited deferred
/// <c>currentColor</c> paint servers. Direct properties, such as filter primitives with
/// <c>lighting-color="currentColor"</c>, still resolve against the element that declared the
/// property, while inherited paint still gets a fresh per-consumer resolution context.
/// </summary>
public sealed class SvgAttributeCollection : Dictionary<string, object>
{
    private readonly SvgElement _owner;

    /// <summary>Gets or sets the SvgAttributeCollection(SvgElement).</summary>
    /// <summary>Initializes a new instance of the <see cref="SvgAttributeCollection"/> class with the specified parameters.</summary>
    public SvgAttributeCollection(SvgElement owner)
    {
        _owner = owner;
    }

    /// <summary>Gets or sets the GetAttribute.</summary>
    /// <summary>Gets the Attribute.</summary>
    public TAttributeType GetAttribute<TAttributeType>(string attributeName, TAttributeType defaultValue = default(TAttributeType))
    {
        if (ContainsKey(attributeName) && base[attributeName] != null)
            return (TAttributeType)base[attributeName];

        return defaultValue;
    }

    /// <summary>Gets or sets the GetInheritedAttribute.</summary>
    /// <summary>Gets the InheritedAttribute.</summary>
    public TAttributeType GetInheritedAttribute<TAttributeType>(string attributeName, bool inherited, TAttributeType defaultValue = default(TAttributeType))
    {
        var inherit = false;

        if (ContainsKey(attributeName))
        {
            var result = (TAttributeType)base[attributeName];

            if (IsInheritValue(result) && !IsName(attributeName))
                inherit = true;
            else
            {
                var deferred = result as SvgDeferredPaintServer;
                if (deferred == null)
                {
                    // Concrete values can be returned immediately. The bug we are correcting is
                    // specific to deferred paint servers whose final color depends on the
                    // consuming element's computed color.
                    return result;
                }
                else
                {
                    // Deferred paint can itself resolve to "inherit". We keep that upstream
                    // behavior intact so explicit inherit and inherited currentColor still share
                    // one code path after this branch.
                    var server = SvgDeferredPaintServer.TryGet<SvgPaintServer>(deferred, _owner);
                    if (server == SvgPaintServer.Inherit)
                        inherit = true;
                    else
                    {
                        // Directly declared paint stays bound to the declaring element. That is
                        // important for cases like lighting-color="currentColor" on filter
                        // primitives, where resolving against the consuming shape would be wrong.
                        return result;
                    }
                }
            }
        }

        if (inherited || inherit)
        {
            var parentAttribute = GetAncestorAttribute(attributeName, inherited, inherit); //was previously: _owner.Parent?.Attributes.GetInheritedAttribute<object>(attributeName, inherited);
            if (parentAttribute != null)
            {
                // Only inherited currentColor paint servers need to be cloned. The deep copy
                // gives each consumer its own deferred-resolution/cache instance, so a child
                // that overrides "color" no longer reuses the parent's already-resolved value.
                //was previously: return (TAttributeType)CloneInheritedCurrentColorPaintServer(parentAttribute);
                var inheritedValue = CloneInheritedCurrentColorPaintServer(parentAttribute);
                if (inherit && !ReferenceEquals(inheritedValue, parentAttribute))
                {
                    // CodeBrix change: an explicit "inherit" of currentColor takes the color of the element that says
                    // so. The caller may resolve against another element (a filtered shape for a filter primitive).
                    ((SvgDeferredPaintServer)inheritedValue).EnsureServer(_owner);
                }

                return (TAttributeType)inheritedValue;
            }
        }

        return defaultValue;
    }

    // CodeBrix change: upstream asked the parent's collection recursively (one call per ancestor), so reading an
    // inherited property deep in a tree used stack in proportion to the nesting depth, and a parent chain that
    // loops back on itself overflowed the stack. This walks the same ancestors in a loop and applies, at each
    // ancestor, exactly the rules GetInheritedAttribute applies to its own value: a concrete value ends the
    // walk, "inherit" (or a deferred paint server that resolves to inherit) continues it, and an absent value
    // continues it only when the attribute is an inherited property.
    //
    // CodeBrix change: an ancestor that does not model the attribute as a property (a filter has no FloodColor, a
    // group no Overflow) keeps it as text. Upstream did not look there, so flood-color="inherit" on a feFlood lost the
    // value of its filter. That text is read only while every element from the consumer up says "inherit"
    // (explicitInherit): these properties do not inherit by themselves.
    private object GetAncestorAttribute(string attributeName, bool inherited, bool explicitInherit)
    {
        var steps = 0;
        for (var ancestor = _owner.Parent; ancestor != null; ancestor = ancestor.Parent)
        {
            var attributes = ancestor.Attributes;
            var inherit = false;
            if (attributes.TryGetValue(attributeName, out var result))
            {
                if (attributes.IsInheritValue(result))
                {
                    inherit = true;
                }
                else if (result is SvgDeferredPaintServer deferred)
                {
                    var server = SvgDeferredPaintServer.TryGet<SvgPaintServer>(deferred, attributes._owner);
                    if (server == SvgPaintServer.Inherit)
                        inherit = true;
                    else
                        return result;
                }
                else
                {
                    return result;
                }
            }
            else if (explicitInherit && ancestor.TryGetStagedStyle(attributeName, out var text))
            {
                if (IsInheritValue(text))
                    inherit = true;
                else if (_owner.TryConvertAttribute(attributeName, text, out var converted))
                    return converted;
            }

            explicitInherit = explicitInherit && inherit;
            if (!(inherited || inherit))
            {
                return null;
            }

            if (++steps > SvgLimits.MaxParentChainLength)
            {
                throw SvgLimits.CreateParentChainTooLongException();
            }
        }

        return null;
    }

    private static object CloneInheritedCurrentColorPaintServer(object value)
    {
        if (value is SvgDeferredPaintServer deferred
            && string.Equals(deferred.DeferredId, "currentColor", StringComparison.Ordinal))
        {
            // DeepCopy preserves the deferred "resolve later" semantics while severing the
            // shared instance that caused parent and child elements to cache the same color.
            return deferred.DeepCopy();
        }

        return value;
    }

    // CodeBrix addition: attributes that hold a name an author has chosen. "inherit" is an ordinary name in them.
    private static bool IsName(string attributeName)
    {
        return attributeName is "id" or "href" or "in" or "in2" or "result";
    }

    private bool IsInheritValue(object value)
    {
        return string.Equals(value?.ToString().Trim(), "inherit", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets or sets the this[string].</summary>
    /// <summary>Gets or sets the element at the specified index.</summary>
    public new object this[string attributeName]
    {
        get { return GetInheritedAttribute<object>(attributeName, true); }
        set
        {
            if (ContainsKey(attributeName))
            {
                var oldVal = base[attributeName];
                if (TryUnboxedCheck(oldVal, value))
                {
                    base[attributeName] = value;
                    OnAttributeChanged(attributeName, value);
                }
            }
            else
            {
                base[attributeName] = value;
                OnAttributeChanged(attributeName, value);
            }
        }
    }

    private bool TryUnboxedCheck(object a, object b)
    {
        if (IsValueType(a))
        {
            if (a is SvgUnit)
                return UnboxAndCheck<SvgUnit>(a, b);
            else if (a is bool)
                return UnboxAndCheck<bool>(a, b);
            else if (a is int)
                return UnboxAndCheck<int>(a, b);
            else if (a is float)
                return UnboxAndCheck<float>(a, b);
            else if (a is SvgViewBox)
                return UnboxAndCheck<SvgViewBox>(a, b);
            else
                return true;
        }
        else
            return a != b;
    }

    private bool UnboxAndCheck<T>(object a, object b)
    {
        return !((T)a).Equals((T)b);
    }

    private bool IsValueType(object obj)
    {
        return obj != null && obj.GetType().IsValueType;
    }

    /// <summary>Gets or sets the AttributeChanged.</summary>
    /// <summary>Occurs when the AttributeChanged event is raised.</summary>
    public event EventHandler<AttributeEventArgs> AttributeChanged;

    private void OnAttributeChanged(string attribute, object value)
    {
        var handler = AttributeChanged;
        if (handler != null)
            handler(_owner, new AttributeEventArgs { Attribute = attribute, Value = value });
    }
}

/// <summary>Gets or sets the SvgCustomAttributeCollection.</summary>
/// <summary>Represents the <see cref="SvgCustomAttributeCollection"/> class.</summary>
public sealed class SvgCustomAttributeCollection : Dictionary<string, string>
{
    private readonly SvgElement _owner;

    /// <summary>Gets or sets the SvgCustomAttributeCollection(SvgElement).</summary>
    /// <summary>Initializes a new instance of the <see cref="SvgCustomAttributeCollection"/> class with the specified parameters.</summary>
    public SvgCustomAttributeCollection(SvgElement owner)
    {
        _owner = owner;
    }

    /// <summary>Gets or sets the this[string].</summary>
    /// <summary>Gets or sets the element at the specified index.</summary>
    public new string this[string attributeName]
    {
        get { return base[attributeName]; }
        set
        {
            if (ContainsKey(attributeName))
            {
                var oldVal = base[attributeName];
                base[attributeName] = value;
                if (oldVal != value)
                    OnAttributeChanged(attributeName, value);
            }
            else
            {
                base[attributeName] = value;
                OnAttributeChanged(attributeName, value);
            }
        }
    }

    /// <summary>Gets or sets the AttributeChanged.</summary>
    /// <summary>Occurs when the AttributeChanged event is raised.</summary>
    public event EventHandler<AttributeEventArgs> AttributeChanged;

    private void OnAttributeChanged(string attribute, string value)
    {
        var handler = AttributeChanged;
        if (handler != null)
            handler(_owner, new AttributeEventArgs { Attribute = attribute, Value = value });
    }
}
