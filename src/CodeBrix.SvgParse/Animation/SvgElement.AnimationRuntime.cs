using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace CodeBrix.SvgParse; //Was previously: namespace Svg;

public abstract partial class SvgElement
{
    /// <summary>Gets or sets the GetAnimationValue(string).</summary>
    /// <summary>Gets the AnimationValue(string).</summary>
    public virtual object GetAnimationValue(string attributeName)
    {
        if (attributeName is null)
        {
            throw new ArgumentNullException(nameof(attributeName));
        }

        return GetValue(attributeName);
    }

    /// <summary>Gets or sets the TrySetAnimationValue(string, object).</summary>
    /// <summary>Attempts to perform the TrySetAnimationValue(string, object) operation.</summary>
    public virtual bool TrySetAnimationValue(string attributeName, object value)
    {
        return TrySetAnimationValue(attributeName, OwnerDocument, CultureInfo.InvariantCulture, value);
    }

    /// <summary>Gets or sets the TrySetAnimationValue(string, ITypeDescriptorContext, CultureInfo, object).</summary>
    /// <summary>Attempts to perform the TrySetAnimationValue(string, ITypeDescriptorContext, CultureInfo, object) operation.</summary>
    public virtual bool TrySetAnimationValue(string attributeName, ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (attributeName is null)
        {
            throw new ArgumentNullException(nameof(attributeName));
        }

        context ??= OwnerDocument;
        culture ??= CultureInfo.InvariantCulture;

        return SetValue(attributeName, context, culture, value);
    }

    /// <summary>
    /// Removes the attribute from the element's typed attribute collection, so that it is no longer set (and is not
    /// serialized). This does NOT restore the value the document had: use <see cref="CaptureAttribute(string)"/>
    /// before an override and <see cref="RestoreAttribute(SvgAttributeSnapshot)"/> after it for that. A property that
    /// keeps a backing field besides the collection (for example <see cref="SvgCircle.Radius"/>) keeps reporting the
    /// last value set.
    /// </summary>
    /// <param name="attributeName">The SVG attribute name, for example <c>"r"</c>.</param>
    /// <returns>True when the attribute was in the collection and has been removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="attributeName"/> is null.</exception>
    public virtual bool ClearAnimationValue(string attributeName)
    {
        if (attributeName is null)
        {
            throw new ArgumentNullException(nameof(attributeName));
        }

        return Attributes.Remove(attributeName);
    }

    /// <summary>
    /// Records the value <paramref name="attributeName"/> has on this element now - including whether the element
    /// sets it at all - so that <see cref="RestoreAttribute(SvgAttributeSnapshot)"/> can put it back exactly as it was
    /// after the value has been overridden (for example by <see cref="TrySetAnimationValue(string, object)"/>).
    /// </summary>
    /// <param name="attributeName">The SVG attribute name, for example <c>"r"</c> or <c>"fill"</c>.</param>
    /// <returns>The snapshot; <see cref="SvgAttributeSnapshot.IsPresent"/> and <see cref="SvgAttributeSnapshot.Text"/>
    /// describe the captured value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="attributeName"/> is null.</exception>
    public SvgAttributeSnapshot CaptureAttribute(string attributeName)
    {
        if (attributeName is null)
        {
            throw new ArgumentNullException(nameof(attributeName));
        }

        var hasTypedValue = Attributes.TryGetValue(attributeName, out var typedValue);
        var hasCustomValue = CustomAttributes.TryGetValue(attributeName, out var customValue);

        var hasAbsentValue = false;
        object absentValue = null;
        if (!hasTypedValue)
        {
            var descriptor = FindPropertyDescriptor(attributeName);
            if (descriptor != null && TryReadProperty(descriptor, out absentValue))
            {
                hasAbsentValue = true;
            }
        }

        return new SvgAttributeSnapshot(this, attributeName, hasTypedValue, typedValue, hasCustomValue, customValue, hasAbsentValue, absentValue);
    }

    /// <summary>
    /// Puts an attribute back exactly as <paramref name="snapshot"/> recorded it: a value the element set is stored
    /// again (the same instance, through the typed property so that geometry and other state the property keeps is
    /// updated too), and an attribute the element did not set is removed again, so that it inherits or defaults as
    /// before. Custom (unmodelled) attributes are restored the same way.
    /// </summary>
    /// <remarks>
    /// Restoring a value the element set raises <see cref="AttributeChanged"/> when the value differs from the
    /// current one; removing an attribute does not raise it, like <see cref="ClearAnimationValue(string)"/>.
    /// Restoring a snapshot more than once is allowed.
    /// </remarks>
    /// <param name="snapshot">A snapshot taken from this element by <see cref="CaptureAttribute(string)"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="snapshot"/> was taken from a different element.</exception>
    public void RestoreAttribute(SvgAttributeSnapshot snapshot)
    {
        if (snapshot is null)
        {
            throw new ArgumentNullException(nameof(snapshot));
        }

        if (!ReferenceEquals(snapshot.Element, this))
        {
            throw new ArgumentException("The snapshot was taken from a different element.", nameof(snapshot));
        }

        var attributeName = snapshot.AttributeName;
        var descriptor = FindPropertyDescriptor(attributeName);

        if (snapshot.HasTypedValue)
        {
            TrySetTypedProperty(descriptor, snapshot.TypedValue);

            // The setter may have stored a normalized copy; the collection gets the original instance back.
            Attributes[attributeName] = snapshot.TypedValue;
        }
        else
        {
            Attributes.Remove(attributeName);

            // A property that keeps a backing field besides the collection still reports the overriding value;
            // put back what it reported at capture time, then remove the collection entry its setter added.
            if (snapshot.HasAbsentValue
                && TryReadProperty(descriptor, out var currentValue)
                && !Equals(currentValue, snapshot.AbsentValue)
                && TrySetTypedProperty(descriptor, snapshot.AbsentValue))
            {
                Attributes.Remove(attributeName);
            }
        }

        if (snapshot.HasCustomValue)
        {
            CustomAttributes[attributeName] = snapshot.CustomValue;
        }
        else
        {
            CustomAttributes.Remove(attributeName);
        }
    }

    // The descriptors are the same objects for every element of a class, so the search is done once for each.
    private static readonly ConcurrentDictionary<(Type Class, string AttributeName), ISvgPropertyDescriptor> _propertyDescriptors = new();

    private ISvgPropertyDescriptor FindPropertyDescriptor(string attributeName)
    {
        var key = (GetType(), attributeName);
        if (_propertyDescriptors.TryGetValue(key, out var descriptor))
        {
            return descriptor;
        }

        descriptor = GetProperties().FirstOrDefault(p => p.DescriptorType == DescriptorType.Property && p.AttributeName == attributeName);
        if (descriptor != null)
        {
            // Names without a property are not kept: a document can have any number of them.
            _propertyDescriptors.TryAdd(key, descriptor);
        }

        return descriptor;
    }

    private bool TryReadProperty(ISvgPropertyDescriptor descriptor, out object value)
    {
        value = null;
        if (descriptor == null)
        {
            return false;
        }

        try
        {
            value = descriptor.GetValue(this);
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidCastException or NullReferenceException or ArgumentException)
        {
            // A property getter that cannot compute its default for this element (best effort only).
            return false;
        }
    }

    private bool TrySetTypedProperty(ISvgPropertyDescriptor descriptor, object value)
    {
        if (descriptor == null || (value == null ? descriptor.Type.IsValueType : !descriptor.Type.IsInstanceOfType(value)))
        {
            return false;
        }

        descriptor.SetTypedValue(this, value);
        return true;
    }
}
