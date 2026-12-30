using System;
using System.Globalization;

namespace CodeBrix.SvgParse.Helpers;

/// <summary>
/// Reads angles written with the units of SVG and CSS: <c>deg</c>, <c>grad</c>, <c>rad</c> and <c>turn</c>.
/// </summary>
internal static class AngleParser
{
    // "grad" stands before "rad", which it ends with.
    private static readonly (string Unit, double Degrees)[] Units =
    {
        ("deg", 1.0),
        ("grad", 360.0 / 400.0),
        ("rad", 180.0 / Math.PI),
        ("turn", 360.0),
    };

    /// <summary>
    /// Parses a number, or a number directly followed by an angle unit (in any case), into degrees. A number without a
    /// unit is a number of degrees.
    /// </summary>
    /// <param name="text">The text; white space around it is ignored.</param>
    /// <param name="degrees">The angle in degrees, not normalized to a single turn.</param>
    /// <returns>True when the text is an angle.</returns>
    public static bool TryParseDegrees(string text, out double degrees)
    {
        var number = text.AsSpan().Trim();
        var factor = 1.0;
        foreach (var (unit, unitDegrees) in Units)
        {
            if (!number.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
                continue;

            number = number.Slice(0, number.Length - unit.Length);
            if (number.Length == 0 || char.IsWhiteSpace(number[number.Length - 1]))
            {
                degrees = 0.0;
                return false;
            }

            factor = unitDegrees;
            break;
        }

        degrees = 0.0;
        if (StringParser.IsNumberWord(number)
            || !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out degrees)
            || !double.IsFinite(degrees))
        {
            return false;
        }

        degrees *= factor;
        return true;
    }
}
