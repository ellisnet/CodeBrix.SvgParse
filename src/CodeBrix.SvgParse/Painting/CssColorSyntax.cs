using System;
using System.Collections.Generic;
using System.Text;

namespace CodeBrix.SvgParse;

/// <summary>
/// The syntax of CSS for a color, without the tolerances <see cref="SvgColorConverter"/> has by default. Used when
/// <see cref="SvgDocument.CssCompliantColors"/> is set.
/// </summary>
/// <remarks>
/// The level is CSS Color Level 4 for <c>rgb()</c>, <c>rgba()</c>, <c>hsl()</c> and <c>hsla()</c>, where the names with and
/// without the <c>a</c> are the same function: the legacy form with commas, which is that of Level 3, and the form with
/// white space and <c>/</c>. Tokens are those of CSS Syntax Level 3. Not covered: math functions such as <c>calc()</c>,
/// <c>var()</c>, relative colors (<c>from</c>) and escapes.
/// </remarks>
internal static class CssColorSyntax
{
    private static readonly char[] WhiteSpace = { ' ', '\t', '\r', '\n', '\f' };

    private enum TokenKind
    {
        Number,
        Percentage,
        Angle,
        None,
        Comma,
        Slash,
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    /// <summary>Removes comments, except from a url(), and the white space of CSS around the text.</summary>
    public static string Normalize(string text)
    {
        text = text.Trim(WhiteSpace);
        if (!text.Contains("/*", StringComparison.Ordinal) || text.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            return text;

        // A comment separates what stands around it, as a space does.
        var builder = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length;)
        {
            var start = text.IndexOf("/*", index, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(text, index, text.Length - index);
                break;
            }

            builder.Append(text, index, start - index).Append(' ');
            var end = text.IndexOf("*/", start + 2, StringComparison.Ordinal);
            index = end < 0 ? text.Length : end + 2;
        }

        return builder.ToString().Trim(WhiteSpace);
    }

    /// <summary>Whether the text is a number of CSS and nothing else.</summary>
    public static bool IsNumber(string text)
    {
        return text.Length > 0 && ReadNumber(text, 0) == text.Length;
    }

    /// <summary>
    /// Reads a color function into its values: three, or four with an alpha, each a number with the percent sign or angle
    /// unit it has. A component <c>none</c> is returned as 0, its value where no colors are mixed.
    /// </summary>
    /// <param name="text">The normalized text.</param>
    /// <param name="isHsl">Whether the function is hsl() or hsla().</param>
    /// <param name="values">The values.</param>
    /// <returns>False when the text is not valid.</returns>
    public static bool TryReadFunction(string text, out bool isHsl, out string[] values)
    {
        isHsl = false;
        values = null;

        // The name and the bracket are one token: nothing stands between them.
        var open = text.IndexOf('(');
        if (open < 0)
            return false;

        var name = text.Substring(0, open).ToLowerInvariant();
        isHsl = name is "hsl" or "hsla";
        if (!isHsl && name is not ("rgb" or "rgba"))
            return false;

        // The end of the text closes an open bracket.
        var close = text.IndexOf(')', open);
        if (close >= 0 && close != text.Length - 1)
            return false;

        var end = close < 0 ? text.Length : close;
        return TryReadTokens(text.Substring(open + 1, end - open - 1), out var tokens)
            && (tokens.Exists(static token => token.Kind == TokenKind.Comma)
                ? TryMatchLegacyForm(tokens, isHsl, out values)
                : TryMatchModernForm(tokens, isHsl, out values));
    }

    // a, b, c or a, b, c, alpha. The channels of rgb() are all numbers or all percentages; saturation and lightness are
    // percentages.
    private static bool TryMatchLegacyForm(List<Token> tokens, bool isHsl, out string[] values)
    {
        values = null;
        if (tokens.Count != 5 && tokens.Count != 7)
            return false;

        for (var i = 1; i < tokens.Count; i += 2)
        {
            if (tokens[i].Kind != TokenKind.Comma)
                return false;
        }

        var valid = isHsl
            ? tokens[0].Kind is TokenKind.Number or TokenKind.Angle
                && tokens[2].Kind == TokenKind.Percentage
                && tokens[4].Kind == TokenKind.Percentage
            : tokens[0].Kind is TokenKind.Number or TokenKind.Percentage
                && tokens[2].Kind == tokens[0].Kind
                && tokens[4].Kind == tokens[0].Kind;
        if (!valid || (tokens.Count == 7 && tokens[6].Kind is not (TokenKind.Number or TokenKind.Percentage)))
            return false;

        values = tokens.Count == 5
            ? new[] { tokens[0].Text, tokens[2].Text, tokens[4].Text }
            : new[] { tokens[0].Text, tokens[2].Text, tokens[4].Text, tokens[6].Text };
        return true;
    }

    // a b c or a b c / alpha. Numbers and percentages may be mixed.
    private static bool TryMatchModernForm(List<Token> tokens, bool isHsl, out string[] values)
    {
        values = null;
        if (tokens.Count != 3 && (tokens.Count != 5 || tokens[3].Kind != TokenKind.Slash))
            return false;

        if (!(isHsl ? tokens[0].Kind is TokenKind.Number or TokenKind.Angle or TokenKind.None : IsValue(tokens[0]))
            || !IsValue(tokens[1])
            || !IsValue(tokens[2])
            || (tokens.Count == 5 && !IsValue(tokens[4])))
        {
            return false;
        }

        values = tokens.Count == 3
            ? new[] { tokens[0].Text, tokens[1].Text, tokens[2].Text }
            : new[] { tokens[0].Text, tokens[1].Text, tokens[2].Text, tokens[4].Text };
        return true;

        static bool IsValue(Token token) => token.Kind is TokenKind.Number or TokenKind.Percentage or TokenKind.None;
    }

    private static bool TryReadTokens(string text, out List<Token> tokens)
    {
        tokens = new List<Token>(7);
        for (var index = 0; index < text.Length;)
        {
            var current = text[index];
            if (Array.IndexOf(WhiteSpace, current) >= 0)
            {
                index++;
                continue;
            }

            if (current is ',' or '/')
            {
                tokens.Add(new Token(current == ',' ? TokenKind.Comma : TokenKind.Slash, null));
                index++;
                continue;
            }

            var end = ReadNumber(text, index);
            if (end == index)
            {
                // The only word a value can be.
                end = ReadWord(text, index);
                if (!text.AsSpan(index, end - index).Equals("none", StringComparison.OrdinalIgnoreCase))
                    return false;

                tokens.Add(new Token(TokenKind.None, "0"));
                index = end;
                continue;
            }

            var kind = TokenKind.Number;
            if (end < text.Length && text[end] == '%')
            {
                kind = TokenKind.Percentage;
                end++;
            }
            else if (StartsWord(text, end))
            {
                var unit = end;
                end = ReadWord(text, end);
                if (text.Substring(unit, end - unit).ToLowerInvariant() is not ("deg" or "grad" or "rad" or "turn"))
                    return false;

                kind = TokenKind.Angle;
            }

            tokens.Add(new Token(kind, text.Substring(index, end - index)));
            index = end;
        }

        return true;
    }

    // Returns the end of the number that starts at the index, or the index when there is none.
    private static int ReadNumber(string text, int index)
    {
        var end = index;
        if (end < text.Length && (text[end] is '+' or '-'))
            end++;

        var digits = end;
        end = ReadDigits(text, end);
        var hasDigits = end > digits;
        if (end < text.Length && text[end] == '.')
        {
            // A point belongs to the number only with a digit behind it.
            var fraction = ReadDigits(text, end + 1);
            if (fraction > end + 1)
            {
                end = fraction;
                hasDigits = true;
            }
        }

        if (!hasDigits)
            return index;

        if (end < text.Length && (text[end] is 'e' or 'E'))
        {
            var exponent = end + 1;
            if (exponent < text.Length && (text[exponent] is '+' or '-'))
                exponent++;

            var exponentEnd = ReadDigits(text, exponent);
            if (exponentEnd > exponent)
                end = exponentEnd;
        }

        return end;
    }

    private static int ReadDigits(string text, int index)
    {
        while (index < text.Length && char.IsAsciiDigit(text[index]))
            index++;

        return index;
    }

    private static bool StartsWord(string text, int index)
    {
        if (index < text.Length && text[index] == '-')
            return index + 1 < text.Length && (text[index + 1] == '-' || IsWordStart(text[index + 1]));

        return index < text.Length && IsWordStart(text[index]);
    }

    private static bool IsWordStart(char value)
    {
        return char.IsAsciiLetter(value) || value is '_' or '\\' || value >= '\u0080';
    }

    private static int ReadWord(string text, int index)
    {
        while (index < text.Length && (IsWordStart(text[index]) || char.IsAsciiDigit(text[index]) || text[index] == '-'))
            index++;

        return index;
    }
}
