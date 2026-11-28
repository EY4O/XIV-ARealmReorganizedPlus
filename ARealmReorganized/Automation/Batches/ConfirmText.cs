using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Automation.Batches;

// Reads a game question by its fixed words.
//
// A question such as "Discard <item>?" has words that are always there and a part that
// changes. In another language the fixed words differ and can sit on the other side of
// the changing part. The game's text table gives them for the client's language; a text
// asks the question when it has all of them, in their order.
public static class ConfirmText
{
    public static bool Says(string shown, IReadOnlyList<string> fixedWords)
    {
        var at = 0;
        var matched = false;
        foreach (var word in fixedWords)
        {
            if (word.Length == 0) continue;
            var found = shown.IndexOf(word, at, StringComparison.OrdinalIgnoreCase);
            if (found < 0) return false;
            at = found + word.Length;
            matched = true;
        }
        return matched;
    }

    // True when the text asks the question in one of the ways the text table has for it.
    public static bool SaysAny(string shown, IEnumerable<IReadOnlyList<string>> ways) =>
        ways.Any(words => Says(shown, words));
}
