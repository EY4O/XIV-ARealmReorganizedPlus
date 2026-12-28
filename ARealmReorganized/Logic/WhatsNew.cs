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
        new(new Version(1, 2, 2),
        [
            "Item icons and the large icons of empty lists are sharp now.",
        ]),
        new(new Version(1, 2, 1),
        [
            "The large numbers in the run summary and the name on the About tab are sharp now.",
        ]),
        new(new Version(1, 2, 0),
        [
            "Storing, discarding and making outfits check the dyes, materia, glamour and quality of a copy, and check again right before Yes.",
            "When a plain copy is beside a more valuable one in the same place, neither is ticked for you, because the game picks which one it takes.",
            "Items that a gear set uses stay in the dresser.",
            "Copies with materia, dye or a glamour start without a tick in Discard copies, and Tidy all never discards them.",
            "A new outfit with only one usable piece is skipped.",
            "Each character has its own dresser, armoire and retainer data.",
            "Logs and exports are saved in the plugin's settings folder, so an update does not remove them.",
            "An item's tooltip says if it is in the armoire, owned or not owned. A setting turns this off.",
            "The windows have a new look, with a progress bar during a run.",
        ]),
        new(new Version(1, 1, 0),
        [
            "A keep list: the lock at the end of a row keeps that item out of every batch and plan.",
            "A unique item that you carry has no tick after the scan, and its row says where the other copy is.",
            "Discard copies opens the Inventory window itself and sets the game's tick for unique or untradable items.",
            "Retrieve materia opens the Inventory window itself too.",
            "An outfit that the game refuses is asked for again. If its pieces were in your bags, the set is then skipped and the batch goes on.",
            "After a run with a problem, the plugin saves the log of that run to a file by itself.",
            "The run summary shows a game message only as the reason for an item that did not move.",
            "This window shows the changes one time after an update. The About tab opens it again.",
            "The Ko-fi button is now at the right end of the tab row.",
            "On a client that is not English, the discard confirmation is read with the game's own text. This is not tested.",
        ]),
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
