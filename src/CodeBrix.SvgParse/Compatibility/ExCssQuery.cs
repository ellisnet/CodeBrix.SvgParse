using CodeBrix.StyleSheetParse;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace CodeBrix.SvgParse.Css; //Was previously: namespace Svg.Css;

/// <summary>
/// Svg.Custom override of the upstream ExCSS selector adapter.
///
/// The base project only needs enough selector support to apply stylesheet rules onto an SVG
/// DOM. The browser-backed W3C rows exposed a few gaps where the generic ExCSS behavior is too
/// optimistic for a static renderer:
///
/// 1. Interactive pseudo-classes such as <c>:hover</c> and <c>:active</c> should never match,
///    because Svg.Skia does not execute an interaction runtime while loading a document.
/// 2. <c>:link</c> in SVG needs to style both the anchor node and, for text content, the
///    surrounding text container that actually owns the rendered glyph paint.
/// 3. <c>:lang(...)</c> must honor inherited <c>xml:lang</c>/<c>lang</c> values the same way a
///    browser does, even though those attributes can be stored in a few different forms inside
///    the Svg DOM model.
///
/// Everything else stays on the upstream selector pipeline so that we only diverge where the
/// browser-compatibility tests proved we needed to.
/// </summary>
internal static class ExCssQuery
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    public static IEnumerable<SvgElement> QuerySelectorAll(this SvgElement elem, ISelector selector, SvgElementFactory elementFactory)
    {
        return QuerySelectorAll(elem, selector, new ExSvgElementOps(elementFactory));
    }

    /// <summary>
    /// CodeBrix addition: an element a rule applies to.
    /// </summary>
    internal readonly struct RuleMatch
    {
        private readonly int _specificity;

        public RuleMatch(SvgElement element, int specificity, bool keepsItsSize)
        {
            Element = element;
            _specificity = specificity;
            KeepsItsSize = keepsItsSize;
        }

        public SvgElement Element { get; }

        /// <summary>
        /// Whether the width and height of the rule do not apply: the element is the document element, and the rule reaches
        /// it only by its name (<c>svg</c>) or as <c>:root</c>. SVG 1.1 has the two as attributes, not as style properties,
        /// and documents that carry a rule like <c>svg { width: 100% }</c> for the web page around them keep the size
        /// they declare. A rule that reaches the document by class, id or <c>*</c> sets its size, as it always has.
        /// </summary>
        public bool KeepsItsSize { get; }

        public int GetSpecificity(bool isImportant)
        {
            return isImportant ? _specificity + SvgElement.StyleSpecificity_Important : _specificity;
        }
    }

    /// <summary>
    /// CodeBrix addition: the elements the rule of a selector applies to. The members of a list (<c>a, .b</c>) are selectors of
    /// their own, as CSS defines it: each has its specificity (upstream added them up, so a long list beat a class
    /// or an id), and one that is not supported does not take the others with it. An element that several members match
    /// has the highest of their specificities.
    /// </summary>
    public static IReadOnlyCollection<RuleMatch> MatchRule(this SvgElement elem, ISelector selector, SvgElementFactory elementFactory)
    {
        var matches = new Dictionary<SvgElement, RuleMatch>(ReferenceEqualityComparer.Instance);
        foreach (var member in selector is ListSelector list ? list : Enumerable.Repeat(selector, 1))
        {
            try
            {
                var specificity = member.GetSpecificity();
                foreach (var element in elem.QuerySelectorAll(member, elementFactory).ToList())
                {
                    var keepsItsSize = element is SvgDocument && ReachesDocumentByNameOnly(elem, member, elementFactory);
                    if (matches.TryGetValue(element, out var other))
                    {
                        keepsItsSize &= other.KeepsItsSize;
                    }

                    matches[element] = new RuleMatch(element, Math.Max(specificity, other.GetSpecificity(false)), keepsItsSize);
                }
            }
            catch (Exception exception)
            {
                Trace.TraceWarning(exception.Message);
            }
        }

        return matches.Values;
    }

    private static bool ReachesDocumentByNameOnly(SvgElement elem, ISelector selector, SvgElementFactory elementFactory)
    {
        return !QuerySelectorAll(elem, selector, new ExSvgElementOps(elementFactory, matchDocumentByName: false)).Any(static n => n is SvgDocument);
    }

    private static IEnumerable<SvgElement> QuerySelectorAll(SvgElement elem, ISelector selector, ExSvgElementOps ops)
    {
        var input = Enumerable.Repeat(elem, 1);

        var func = GetFunc(selector, ops, ops.Universal());
        var descendants = ops.Descendant();
        var func1 = func;
        func = f => func1(descendants(f));
        return func(input).Distinct();
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        CompoundSelector selector,
        ExSvgElementOps ops,
        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> inFunc)
    {
        foreach (var it in selector)
        {
            inFunc = GetFunc(it, ops, inFunc);
        }

        return inFunc;
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        FirstChildSelector selector,
        ExSvgElementOps ops)
    {
        RefuseOfClause(selector);
        //was previously: an offset of 0, as in :nth-child(even), was taken for :first-child
        return ops.NthChild(selector.Step, selector.Offset);
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        FirstTypeSelector selector,
        ExSvgElementOps ops)
    {
        var step = selector.Step;
        var offset = selector.Offset;

        return ops.NthType(step, offset);
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        LastTypeSelector selector,
        ExSvgElementOps ops)
    {
        var step = selector.Step;
        var offset = selector.Offset;

        return ops.NthLastType(step, offset);
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        LastChildSelector selector,
        ExSvgElementOps ops)
    {
        RefuseOfClause(selector);
        //was previously: an offset of 0 was taken for :last-child
        return ops.NthLastChild(selector.Step, selector.Offset);
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        ListSelector listSelector,
        ExSvgElementOps ops,
        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> inFunc)
    {
        List<Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>>> results = new();

        foreach (var selector in listSelector)
        {
            results.Add(GetFunc(selector, ops, null));
        }

        return f =>
        {
            var svgElements = inFunc(f);
            var nodes = results[0](svgElements);
            for (var i = 1; i < results.Count; i++)
            {
                nodes = nodes.Union(results[i](svgElements));
            }

            return nodes;
        };
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        PseudoClassSelector selector,
        ExSvgElementOps ops,
        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> inFunc)
    {
        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> pseudoFunc;
        if (selector.Class == PseudoClassNames.FirstChild)
        {
            pseudoFunc = ops.FirstChild();
        }
        else if (selector.Class == PseudoClassNames.LastChild)
        {
            pseudoFunc = ops.LastChild();
        }
        else if (selector.Class == PseudoClassNames.Empty)
        {
            pseudoFunc = ops.Empty();
        }
        else if (selector.Class == PseudoClassNames.OnlyChild)
        {
            pseudoFunc = ops.OnlyChild();
        }
        else if (string.Equals(selector.Class, "hover", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(selector.Class, "active", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(selector.Class, "focus", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(selector.Class, "visited", StringComparison.OrdinalIgnoreCase))
        {
            // Svg.Skia applies CSS during document load without a live DOM/event loop. Treating
            // these as matches would permanently style content as if the user were interacting
            // with it, so the browser-compatible behavior for this renderer is "never matches".
            pseudoFunc = NoMatches();
        }
        else if (string.Equals(selector.Class, "link", StringComparison.OrdinalIgnoreCase))
        {
            // :link is still a pseudo-class filter, so it must narrow the current candidate set
            // instead of widening it to ancestor text containers. Styling then flows through the
            // normal SVG inheritance path from the matched anchor to its text content.
            pseudoFunc = nodes => nodes.Where(IsLinkAnchor);
        }
        else
        {
            if (selector.Class.StartsWith(PseudoClassNames.Not, StringComparison.Ordinal))
            {
                // CodeBrix change: the elements to leave out are looked for in the whole tree. Upstream looked among the
                // descendants of the candidates, so rect:not(.a) left out nothing.
                var func = GetFunc(ParseNotArgument(selector), ops, ops.Universal());
                var descendants = ops.Descendant();

                pseudoFunc = f =>
                {
                    var candidates = f.ToList();
                    if (candidates.Count == 0)
                    {
                        return candidates;
                    }

                    var top = candidates[0];
                    while (top.Parent != null)
                    {
                        top = top.Parent;
                    }

                    var tree = Enumerable.Repeat(top, 1);
                    var notElements = func(tree.Concat(descendants(tree))).ToHashSet<SvgElement>(ReferenceEqualityComparer.Instance);
                    return candidates.Where(e => !notElements.Contains(e));
                };
            }
            else if (TryGetPseudoArgument(selector.Class, "lang", out var languageRange))
            {
                // :lang() participates in the normal selector pipeline, but the language value
                // itself comes from inherited xml:lang/lang attributes. Resolve that explicitly
                // so selectors see the effective language, not just attributes declared on the
                // leaf element.
                pseudoFunc = nodes => nodes.Where(element => MatchesLanguage(element, languageRange));
            }
            else if (selector.Class.StartsWith(PseudoClassNames.Root, StringComparison.Ordinal))
            {
                pseudoFunc = ops.Root();
            }
            else
            {
                throw new NotImplementedException();
            }
        }

        if (inFunc == null)
        {
            return pseudoFunc;
        }

        return f => pseudoFunc(inFunc(f));
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        ComplexSelector selector,
        ExSvgElementOps ops,
        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> inFunc)
    {
        List<Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>>> results = new();

        foreach (var it in selector)
        {
            results.Add(GetFunc(it.Selector, ops, null));

            Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> combinatorFunc;
            if (it.Delimiter == Combinator.Child.Delimiter)
            {
                combinatorFunc = ops.Child();
            }
            else if (it.Delimiter == Combinators.Descendent)
            {
                combinatorFunc = ops.Descendant();
            }
            else if (it.Delimiter == Combinator.Deep.Delimiter)
            {
                throw new NotImplementedException();
            }
            else if (it.Delimiter == Combinators.Adjacent)
            {
                combinatorFunc = ops.Adjacent();
            }
            else if (it.Delimiter == Combinators.Sibling)
            {
                combinatorFunc = ops.GeneralSibling();
            }
            else if (it.Delimiter == Combinators.Pipe)
            {
                throw new NotImplementedException();
            }
            else if (it.Delimiter == Combinators.Column)
            {
                throw new NotImplementedException();
            }
            else if (it.Delimiter == null)
            {
                combinatorFunc = null;
            }
            else
            {
                throw new NotImplementedException();
            }

            if (combinatorFunc != null)
            {
                results.Add(combinatorFunc);
            }
        }

        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> result = inFunc;
        foreach (var it in results)
        {
            if (result == null)
            {
                result = it;
            }
            else
            {
                var temp = result;
                result = f => it(temp(f));
            }
        }

        return result;
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> GetFunc(
        ISelector selector,
        ExSvgElementOps ops,
        Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> inFunc)
    {
        var func = selector switch
        {
            AllSelector allSelector => ops.Universal(),
            AttrAvailableSelector attrAvailableSelector => ops.AttributeExists(attrAvailableSelector.Attribute),
            AttrBeginsSelector attrBeginsSelector => ops.AttributePrefixMatch(attrBeginsSelector.Attribute, attrBeginsSelector.Value),
            AttrContainsSelector attrContainsSelector => ops.AttributeSubstring(attrContainsSelector.Attribute, attrContainsSelector.Value),
            AttrEndsSelector attrEndsSelector => ops.AttributeSuffixMatch(attrEndsSelector.Attribute, attrEndsSelector.Value),
            AttrHyphenSelector attrHyphenSelector => ops.AttributeDashMatch(attrHyphenSelector.Attribute, attrHyphenSelector.Value),
            AttrListSelector attrListSelector => ops.AttributeIncludes(attrListSelector.Attribute, attrListSelector.Value),
            AttrMatchSelector attrMatchSelector => ops.AttributeExact(attrMatchSelector.Attribute, attrMatchSelector.Value),
            AttrNotMatchSelector attrNotMatchSelector => ops.AttributeNotMatch(attrNotMatchSelector.Attribute, attrNotMatchSelector.Value),
            ClassSelector classSelector => ops.Class(classSelector.Class),
            ComplexSelector complexSelector => GetFunc(complexSelector, ops, inFunc),
            CompoundSelector compoundSelector => GetFunc(compoundSelector, ops, inFunc),
            FirstChildSelector firstChildSelector => GetFunc(firstChildSelector, ops),
            LastChildSelector lastChildSelector => GetFunc(lastChildSelector, ops),
            FirstColumnSelector => throw new NotImplementedException(),
            LastColumnSelector => throw new NotImplementedException(),
            FirstTypeSelector firstTypeSelector => GetFunc(firstTypeSelector, ops),
            LastTypeSelector lastTypeSelector => GetFunc(lastTypeSelector, ops),
            ChildSelector => ops.Child(),
            ListSelector listSelector => GetFunc(listSelector, ops, inFunc),
            NamespaceSelector => throw new NotImplementedException(),
            PseudoClassSelector pseudoClassSelector => GetFunc(pseudoClassSelector, ops, inFunc),
            PseudoElementSelector => throw new NotImplementedException(),
            TypeSelector typeSelector => ops.Type(typeSelector.Name),
            UnknownSelector => throw new NotImplementedException(),
            IdSelector idSelector => ops.Id(idSelector.Id),
            PageSelector => throw new NotImplementedException(),
            _ => throw new NotImplementedException(),
        };

        if (inFunc == null)
        {
            return func;
        }

        return f => func(inFunc(f));
    }

    private static Func<IEnumerable<SvgElement>, IEnumerable<SvgElement>> NoMatches()
    {
        return static _ => Enumerable.Empty<SvgElement>();
    }

    private static bool IsLinkAnchor(SvgElement element)
    {
        return element is SvgAnchor anchor && !string.IsNullOrWhiteSpace(anchor.Href);
    }

    private static bool TryGetPseudoArgument(string selectorClass, string pseudoName, out string argument)
    {
        argument = string.Empty;
        var prefix = pseudoName + "(";
        if (!selectorClass.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !selectorClass.EndsWith(")", StringComparison.Ordinal))
        {
            return false;
        }

        argument = selectorClass.Substring(prefix.Length, selectorClass.Length - prefix.Length - 1);
        return !string.IsNullOrWhiteSpace(argument);
    }

    private static bool MatchesLanguage(SvgElement element, string languageRange)
    {
        if (string.IsNullOrWhiteSpace(languageRange))
        {
            return false;
        }

        var language = GetEffectiveLanguage(element);
        if (string.IsNullOrWhiteSpace(language))
        {
            return false;
        }

        // CSS :lang() matches either the exact language tag or one of its subtags, so "en"
        // should match both "en" and "en-US".
        var normalizedRange = languageRange.Trim().ToLowerInvariant();
        var normalizedLanguage = language.Trim().ToLowerInvariant();
        return normalizedLanguage == normalizedRange ||
               normalizedLanguage.StartsWith(normalizedRange + "-", StringComparison.Ordinal);
    }

    private static string GetEffectiveLanguage(SvgElement element)
    {
        for (var current = element; current != null; current = current.Parent)
        {
            if (TryGetLanguage(current, out var language))
            {
                return language;
            }
        }

        return string.Empty;
    }

    private static bool TryGetLanguage(SvgElement element, out string language)
    {
        if (element.TryGetAttribute("xml:lang", out language) && !string.IsNullOrWhiteSpace(language))
        {
            return true;
        }

        if (element.TryGetAttribute("lang", out language) && !string.IsNullOrWhiteSpace(language))
        {
            return true;
        }

        if (element.CustomAttributes.TryGetValue($"{XmlNamespace}:lang", out language) &&
            !string.IsNullOrWhiteSpace(language))
        {
            return true;
        }

        // Older parser paths and foreign-namespace handling can surface xml:lang under a raw
        // qualified-name key instead of the normalized lookup above. Probe those fallbacks so
        // :lang() still sees the same effective language a browser would inherit.
        foreach (var attribute in element.CustomAttributes)
        {
            if (attribute.Key.EndsWith(":lang", StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(attribute.Value))
            {
                language = attribute.Value;
                return true;
            }
        }

        language = string.Empty;
        return false;
    }

    // CodeBrix addition: :nth-child(1 of .a) is not supported. Read without its second part it would match other elements.
    private static void RefuseOfClause(ChildSelector selector)
    {
        if (selector.Text.Contains(" of ", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("The selector '" + selector.Text + "' is not supported.");
        }
    }

    // The selector inside :not(...). The style sheet parser hands the pseudo-class over as text.
    private static ISelector ParseNotArgument(PseudoClassSelector selector)
    {
        var argument = selector.Class.Substring(PseudoClassNames.Not.Length + 1, selector.Class.Length - 2 - PseudoClassNames.Not.Length);
        var parser = new StylesheetParser(true, true, tolerateInvalidValues: true);
        return parser.Parse(argument + "{}").StyleRules.First().Selector;
    }

    public static int GetSpecificity(this ISelector selector)
    {
        var specificity = 0x0;
        specificity |= (1 << 12) * selector.Specificity.Ids;
        specificity |= (1 << 8) * selector.Specificity.Classes;
        specificity |= (1 << 4) * selector.Specificity.Tags;
        return specificity;
    }
}
