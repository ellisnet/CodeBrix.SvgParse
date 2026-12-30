using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeBrix.SvgParse.Css; //Was previously: namespace Svg.Css;

internal class ExSvgElementOps : IExCssSelectorOps<SvgElement>
{
    private readonly SvgElementFactory _elementFactory;
    private readonly bool _matchDocumentByName;

    // matchDocumentByName: false leaves the document element out of type selectors and :root, as upstream did; see
    // ExCssQuery.ReachesDocumentByNameOnly.
    public ExSvgElementOps(SvgElementFactory elementFactory, bool matchDocumentByName = true)
    {
        _elementFactory = elementFactory;
        _matchDocumentByName = matchDocumentByName;
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Type(string name)
    {
        if (_elementFactory.AvailableElementsDictionary.TryGetValue(name, out var types))
        {
            // CodeBrix change: the document element is an SvgDocument (or a class derived from it), a type that is not
            // in the table; its element is the svg element, SvgFragment. Upstream never matched it, so svg { },
            // svg rect and svg > rect did not reach the outermost svg element.
            //was previously: return nodes => nodes.Where(n => types.Contains(n.GetType()));
            return nodes => nodes.Where(n => types.Contains(_matchDocumentByName && n is SvgDocument ? typeof(SvgFragment) : n.GetType()));
        }
        return nodes => Enumerable.Empty<SvgElement>();
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Universal()
    {
        return nodes => nodes;
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Id(string id)
    {
        return nodes => nodes.Where(n => n.ID == id);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Class(string clazz)
    {
        return AttributeIncludes("class", clazz);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeExists(string name)
    {
        return nodes => nodes.Where(n => n.TryGetOwnAttribute(name, out _));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeExact(string name, string value)
    {
        return nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && val == value));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeNotMatch(string name, string value)
    {
        return nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && val != value));
    }

    // CodeBrix change: the four :nth- pseudo-classes. Upstream took the position as an index from 0, so :nth-child(1) picked the
    // second child, and did not reach the end of the children when a step was given.
    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> NthType(int step, int offset)
    {
        return nodes => nodes.Where(n => IsNth(n, step, offset, sameType: true, fromEnd: false));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> NthLastType(int step, int offset)
    {
        return nodes => nodes.Where(n => IsNth(n, step, offset, sameType: true, fromEnd: true));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> NthChild(int step, int offset)
    {
        return nodes => nodes.Where(n => IsNth(n, step, offset, sameType: false, fromEnd: false));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> NthLastChild(int step, int offset)
    {
        return nodes => nodes.Where(n => IsNth(n, step, offset, sameType: false, fromEnd: true));
    }

    // Whether the position of the element among its siblings, counted from 1, is step * k + offset for a k of 0 or more.
    private static bool IsNth(SvgElement element, int step, int offset, bool sameType, bool fromEnd)
    {
        if (element.Parent == null)
        {
            return false;
        }

        var siblings = element.Parent.Children;
        var position = 1;
        for (var i = fromEnd ? siblings.Count - 1 : 0; i >= 0 && i < siblings.Count; i += fromEnd ? -1 : 1)
        {
            if (ReferenceEquals(siblings[i], element))
            {
                break;
            }

            if (!sameType || siblings[i].ElementName == element.ElementName)
            {
                position++;
            }
        }

        var distance = position - offset;
        return step == 0 ? distance == 0 : distance % step == 0 && distance / step >= 0;
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeIncludes(string name, string value)
    {
        return nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && val != null && val.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Contains(value)));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeDashMatch(string name, string value)
    {
        return string.IsNullOrEmpty(value)
             ? (Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>>)(nodes => Enumerable.Empty<SvgElement>())
             : (nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && IsLanguagePrefix(val, value))));
    }

    // CodeBrix change: [lang|=en] matches en and en-US; upstream matched en in any place, as in x-en.
    private static bool IsLanguagePrefix(string text, string value)
    {
        return text != null
            && text.StartsWith(value, StringComparison.Ordinal)
            && (text.Length == value.Length || text[value.Length] == '-');
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributePrefixMatch(string name, string value)
    {
        return string.IsNullOrEmpty(value)
             ? (Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>>)(nodes => Enumerable.Empty<SvgElement>())
             : (nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && val?.StartsWith(value, StringComparison.Ordinal) == true)));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeSuffixMatch(string name, string value)
    {
        return string.IsNullOrEmpty(value)
             ? (Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>>)(nodes => Enumerable.Empty<SvgElement>())
             : (nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && val?.EndsWith(value, StringComparison.Ordinal) == true)));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> AttributeSubstring(string name, string value)
    {
        return string.IsNullOrEmpty(value)
             ? (Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>>)(nodes => Enumerable.Empty<SvgElement>())
             : (nodes => nodes.Where(n => (n.TryGetOwnAttribute(name, out var val) && val?.Contains(value) == true)));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> FirstChild()
    {
        return nodes => nodes.Where(n => n.Parent == null || n.Parent.Children.First() == n);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> LastChild()
    {
        return nodes => nodes.Where(n => n.Parent == null || n.Parent.Children.Last() == n);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> OnlyChild()
    {
        return nodes => nodes.Where(n => n.Parent == null || n.Parent.Children.Count == 1);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Empty()
    {
        return nodes => nodes.Where(n => n.Children.Count == 0);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Child()
    {
        return nodes => nodes.SelectMany(n => n.Children);
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Descendant()
    {
        return nodes => nodes.SelectMany(Descendants);
    }

    private IEnumerable<SvgElement> Descendants(SvgElement elem)
    {
        foreach (var child in elem.Children)
        {
            yield return child;
            foreach (var descendant in child.Descendants())
            {
                yield return descendant;
            }
        }
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Adjacent()
    {
        return nodes => nodes.SelectMany(n => ElementsAfterSelf(n).Take(1));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GeneralSibling()
    {
        return nodes => nodes.SelectMany(ElementsAfterSelf);
    }

    private IEnumerable<SvgElement> ElementsAfterSelf(SvgElement self)
    {
        return (self.Parent == null ? Enumerable.Empty<SvgElement>() : self.Parent.Children.Skip(self.Parent.Children.IndexOf(self) + 1));
    }

    public Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> Root()
    {
        // CodeBrix change: the root element is the document element. Upstream returned the outermost parent of the first
        // candidate, which is the nameless element the loaders put around the document while they match selectors, so
        // :root matched nothing; it also returned it for candidates that are not the root (rect:root).
        return nodes => nodes.Where(n => _matchDocumentByName && n is SvgDocument || n.Parent == null);
    }
}
