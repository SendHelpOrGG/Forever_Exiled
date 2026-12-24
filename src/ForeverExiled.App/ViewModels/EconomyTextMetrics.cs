namespace ForeverExiled.App.ViewModels;

/// <summary>
/// Advance widths of the bundled InterSemiBold face. The Economy tables size their Item column
/// to the longest name across all tabs, and these values measure that text without a layout pass.
/// </summary>
public static class EconomyTextMetrics
{
    private const int UnitsPerEm = 2048;

    // Advance widths for printable ASCII (U+0020 to U+007E), read from Resources/Fonts/InterSemiBold.ttf.
    private static readonly short[] AsciiAdvances =
    {
        516, 658, 1071, 1318, 1332, 2057, 1357, 667, 764, 764, 1105, 1378, 653, 953, 653, 776,
        1351, 866, 1276, 1303, 1364, 1254, 1310, 1180, 1311, 1310, 653, 674, 1378, 1378, 1378,
        1113, 2046, 1490, 1350, 1509, 1479, 1240, 1204, 1534, 1527, 567, 1187, 1440, 1158, 1889,
        1555, 1574, 1321, 1583, 1336, 1332, 1352, 1507, 1490, 2089, 1474, 1461, 1336, 764, 776,
        764, 986, 961, 719, 1176, 1278, 1193, 1278, 1211, 796, 1281, 1254, 536, 536, 1166, 536,
        1844, 1253, 1247, 1278, 1278, 813, 1125, 723, 1254, 1202, 1719, 1165, 1205, 1159, 931,
        735, 931, 1378,
    };

    private static readonly Dictionary<char, short> SymbolAdvances = new()
    {
        ['×'] = 1378,
        ['→'] = 1954,
        ['↔'] = 2746,
        ['—'] = 2048,
        ['’'] = 602,
        ['·'] = 653,
    };

    /// <summary>Width in device-independent pixels for one line of InterSemiBold text.</summary>
    public static double MeasureSemiBold(string? text, double fontSize, double characterSpacingEm = 0)
    {
        if (string.IsNullOrEmpty(text) || fontSize <= 0)
        {
            return 0;
        }

        var advance = 0;
        foreach (var character in text)
        {
            advance += Advance(character);
        }

        var width = advance / (double)UnitsPerEm * fontSize;
        return characterSpacingEm != 0 ? width + characterSpacingEm * fontSize * text.Length : width;
    }

    private static int Advance(char character)
    {
        if (character is >= (char)32 and <= (char)126)
        {
            return AsciiAdvances[character - 32];
        }

        return SymbolAdvances.TryGetValue(character, out var advance) ? advance : AsciiAdvances['?' - 32];
    }
}
