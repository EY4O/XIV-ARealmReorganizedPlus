using System;
using System.Collections.Generic;
using Dalamud.Game;
using Lumina.Excel.Sheets;

namespace ARealmReorganized.Automation.Game;

// The game's own words for a text the plugin knows in English.
//
// A few menu entries are found by their text. On an English client that text is the one
// the recordings showed. On another client the same entry reads differently, so the
// plugin looks in the game's text table for the rows that say it in English and takes
// what the client's own language has in those rows. When the table has no such row, the
// English text is all there is, and the entry is found on an English client only.
//
// Nothing here was tried on a client that is not English. Game thread only.
internal static class GameText
{
    private static readonly Dictionary<string, IReadOnlyList<string>> Known = new(StringComparer.Ordinal);

    // Every text the client may show for this one: the English, and the client's own.
    public static IReadOnlyList<string> Variants(string english)
    {
        if (Known.TryGetValue(english, out var known)) return known;

        var variants = new List<string> { english };
        if (Service.ClientState.ClientLanguage != ClientLanguage.English)
        {
            try
            {
                var local = Service.DataManager.GetExcelSheet<Addon>();
                foreach (var rowId in RowsSaying(english))
                {
                    var text = local?.GetRowOrDefault(rowId)?.Text.ExtractText().Trim();
                    if (!string.IsNullOrEmpty(text) && !variants.Contains(text)) variants.Add(text);
                }
            }
            catch (Exception ex)
            {
                Service.Log.Warning(ex, "Game text: could not look up \"{Text}\".", english);
            }
        }
        return Known[english] = variants;
    }

    public static bool Matches(string shown, string english)
    {
        foreach (var variant in Variants(english))
        {
            if (string.Equals(shown, variant, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // The rows of the game's text table whose English text is exactly this one. Several
    // rows can say the same thing; each of them counts.
    public static IReadOnlyList<uint> RowsSaying(string english)
    {
        var rows = new List<uint>();
        var sheet = Service.DataManager.GetExcelSheet<Addon>(ClientLanguage.English);
        if (sheet == null) return rows;
        foreach (var row in sheet)
        {
            if (string.Equals(row.Text.ExtractText().Trim(), english, StringComparison.OrdinalIgnoreCase)) rows.Add(row.RowId);
        }
        return rows;
    }
}
