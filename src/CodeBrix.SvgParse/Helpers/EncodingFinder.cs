using System;
using System.Globalization;
using System.Text;

namespace CodeBrix.SvgParse.Helpers;

/// <summary>
/// Finds encodings by the names documents use, code pages included, without registering anything for the process.
/// </summary>
internal static class EncodingFinder
{
    /// <summary>Finds an encoding by name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The encoding, or null when .NET does not have it.</returns>
    public static Encoding Find(string name)
    {
        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (NotSupportedException)
        {
            return null; // utf-7: disabled in .NET
        }
        catch (ArgumentException)
        {
            return FindCodePage(name);
        }
    }

    /// <summary>Finds a code page by name, whether or not the application has registered the code pages.</summary>
    /// <param name="name">The name, for example <c>windows-1251</c>, <c>shift_jis</c> or <c>cp1251</c>.</param>
    /// <returns>The encoding, or null when there is no code page of that name.</returns>
    public static Encoding FindCodePage(string name)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(name);
        if (encoding == null
            && name.StartsWith("cp", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number is > 0 and <= ushort.MaxValue)
        {
            // .NET knows cp1251 and its kin only by other names or by their number.
            encoding = CodePagesEncodingProvider.Instance.GetEncoding(number);
        }

        return encoding;
    }
}
