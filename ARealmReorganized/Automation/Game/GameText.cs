using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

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

    private static readonly Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> KnownFixedWords =
        new(StringComparer.Ordinal);

    // The fixed words, in the client's own language, of a game message that has a
    // changing part in it, such as an item's name.
    //
    // englishWithoutParts is the message as the English client writes it with the
    // changing parts left out; spaces do not count: "Discard ?" for "Discard <item>?".
    // There is one entry for each row of the text table that reads so in English, and the
    // entry is that row's fixed words in the order the client shows them. Empty when the
    // table has no such row.
    public static IReadOnlyList<IReadOnlyList<string>> FixedWords(string englishWithoutParts)
    {
        if (KnownFixedWords.TryGetValue(englishWithoutParts, out var known)) return known;

        var found = new List<IReadOnlyList<string>>();
        try
        {
            var wanted = Squeeze(englishWithoutParts);
            var english = Service.DataManager.GetExcelSheet<Addon>(ClientLanguage.English);
            var local = Service.DataManager.GetExcelSheet<Addon>();
            if (english != null && local != null)
            {
                foreach (var row in english)
                {
                    var parts = FixedParts(row.Text, out var hasChangingPart);
                    if (!hasChangingPart || parts.Count == 0) continue;
                    if (!string.Equals(Squeeze(string.Concat(parts)), wanted, StringComparison.OrdinalIgnoreCase)) continue;

                    var localRow = local.GetRowOrDefault(row.RowId);
                    if (localRow is null) continue;
                    var words = FixedParts(localRow.Value.Text, out _)
                        .Select(part => part.Trim())
                        .Where(part => part.Length > 0)
                        .ToList();
                    if (words.Count > 0) found.Add(words);
                }
            }
        }
        catch (Exception ex)
        {
            Service.Log.Warning(ex, "Game text: could not look up the fixed words of \"{Text}\".", englishWithoutParts);
        }
        return KnownFixedWords[englishWithoutParts] = found;
    }

    // The plain text of a game string, cut where the game puts something in.
    private static List<string> FixedParts(ReadOnlySeString text, out bool hasChangingPart)
    {
        hasChangingPart = false;
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var payload in text)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                current.Append(payload.ToString());
                continue;
            }
            hasChangingPart = true;
            if (current.Length == 0) continue;
            parts.Add(current.ToString());
            current.Clear();
        }
        if (current.Length > 0) parts.Add(current.ToString());
        return parts;
    }

    private static string Squeeze(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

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
