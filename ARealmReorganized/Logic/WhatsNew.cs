using System;
using System.Collections.Generic;
using System.Linq;

namespace ARealmReorganized.Logic;

// What changed for the player in one version.
public sealed record VersionNotes(Version Version, IReadOnlyList<string> Changes);

// The changes of each version, and the rule for when the plugin shows them by itself.
//
// A new version gets an entry at the top of All, in the same commit as the version
// number. tools/release.py reads this file: keep each change one string on one line.
public static class WhatsNew
{
    // Newest first.
    public static readonly IReadOnlyList<VersionNotes> All =
    [
        new(new Version(1, 0, 0),
        [
            "Batches move gear between the Glamour Dresser, the Armoire and your bags on one approval, with a preview first.",
            "Tidy all runs the full plan in one sequence.",
            "Sets go into outfits, and outfits that the Armoire can hold go there whole.",
            "A guarded discard of spare copies that the Armoire holds. Gear with a sell value is kept.",
            "In an inn room, the plugin opens and closes the dresser and the armoire itself.",
            "The Collection window shows each outfit the Armoire can hold, what you have, and where to get the rest.",
        ]),
    ];

    // A version as the player reads it: three numbers. The game-side fourth one is dropped.
    public static string Text(Version version) => $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

    // The versions up to the installed one, newest first. A later entry, written before
    // its version number is set, is left out.
    public static IReadOnlyList<VersionNotes> UpTo(Version installed, IReadOnlyList<VersionNotes>? all = null)
    {
        var limit = Version.Parse(Text(installed));
        return (all ?? All)
            .Where(notes => Version.Parse(Text(notes.Version)) <= limit)
            .OrderByDescending(notes => notes.Version)
            .ToList();
    }

    // True when the installed version has notes the player has not seen.
    // firstInstall: there was no settings file, so nothing is new to this player.
    // lastSeen: the version whose notes were shown last, as Text gives it; empty when none.
    public static bool IsDue(bool firstInstall, string? lastSeen, Version installed, IReadOnlyList<VersionNotes>? all = null)
    {
        if (firstInstall) return false;
        var current = Text(installed);
        if (string.Equals(lastSeen, current, StringComparison.Ordinal)) return false;
        return (all ?? All).Any(notes => Text(notes.Version) == current);
    }
}
