namespace ARealmReorganized.Logic;

// Where the player stands with an item they are looking at, for its tooltip.
// None: nothing to say. InArmoire: the armoire holds it. OwnedElsewhere: it is owned,
// in a place that is not the armoire. NotOwned: not owned anywhere the plugin can see.
public enum OwnKind { None, InArmoire, OwnedElsewhere, NotOwned }

// The kind, and the line the tooltip gets for it.
public sealed record OwnMark(OwnKind Kind, string Text)
{
    public static readonly OwnMark Nothing = new(OwnKind.None, "");
}

public static class OwnMarks
{
    // Every line starts with this, so a tooltip that has one already is left alone.
    public const string Prefix = "A Realm Reorganized+: ";

    // tracked: the item is one a glamour collection is made of: the armoire can hold it,
    // or it is a piece of an outfit set. Other items get no line.
    // whereOwned: the places outside the armoire where it is, in words; null when none.
    public static OwnMark Of(bool tracked, bool armoireKnown, bool armoireCanHold, bool armoireHolds, string? whereOwned)
    {
        if (!tracked) return OwnMark.Nothing;

        if (armoireCanHold && armoireKnown && armoireHolds)
            return new OwnMark(OwnKind.InArmoire, $"{Prefix}in the armoire.");

        if (whereOwned != null)
            return new OwnMark(OwnKind.OwnedElsewhere,
                $"{Prefix}owned, in {whereOwned}." + (armoireCanHold && armoireKnown ? " Not in the armoire yet." : ""));

        // With the armoire not read, "not owned" could be wrong for an item it may hold.
        if (armoireCanHold && !armoireKnown) return OwnMark.Nothing;

        return new OwnMark(OwnKind.NotOwned,
            $"{Prefix}not owned." + (armoireCanHold ? " The armoire can hold it." : ""));
    }

    // The item a tooltip is about, from the number the game gives for it: 0 when it is
    // not a plain item. The game adds 1,000,000 for high quality and 500,000 for a
    // collectable, and numbers event items from 2,000,000.
    public static uint ItemIdOf(ulong hovered)
    {
        if (hovered == 0 || hovered >= 2_000_000) return 0;
        if (hovered >= 1_000_000) return (uint)(hovered - 1_000_000);
        if (hovered >= 500_000) return (uint)(hovered - 500_000);
        return (uint)hovered;
    }
}
