using System.Globalization;

namespace ForeverExiled.Core.Formatting;

/// <summary>
/// How a number is printed. It lived beside the DPS text parser that read "1.2M dps" out of a page;
/// that parser is gone with the crawler, and this is what the screens still need from the file.
/// </summary>
public static class DpsFormatter
{
    public static string Format(double dps)
    {
        if (dps <= 0)
        {
            return "–";
        }

        return dps switch
        {
            >= 1_000_000_000d => Trim(dps / 1_000_000_000d) + "B",
            >= 1_000_000d => Trim(dps / 1_000_000d) + "M",
            >= 1_000d => Trim(dps / 1_000d) + "K",
            _ => dps.ToString("0", CultureInfo.InvariantCulture),
        };
    }

    public static string FormatWithUnit(double dps) => dps <= 0 ? "–" : Format(dps) + " DPS";

    public static string Percent(double value, int decimals = 1)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "–";
        }

        return value.ToString(decimals <= 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>
    /// A share of builds, as both apps print it: a whole number from ten up, one decimal below it.
    ///
    /// The rule is the browser preview's (`pctText` in preview/atrium.js), where a 34% class and an
    /// 8.4% class are both common and only the first wants the rounding. It lives here because three
    /// places print a share now — the class chips, the notables ranking, the unique combos — and they
    /// cannot disagree about it.
    /// </summary>
    public static string Share(double percent)
    {
        if (double.IsNaN(percent) || double.IsInfinity(percent))
        {
            return "–";
        }

        return percent.ToString(percent >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "%";
    }

    public static string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Trim(double value)
    {
        var text = value >= 100 ? value.ToString("0", CultureInfo.InvariantCulture)
            : value >= 10 ? value.ToString("0.0", CultureInfo.InvariantCulture)
            : value.ToString("0.00", CultureInfo.InvariantCulture);
        return text;
    }
}
