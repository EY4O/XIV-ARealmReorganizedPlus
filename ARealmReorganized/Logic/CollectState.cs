using System.Collections.Generic;

namespace ARealmReorganized.Logic;

// What the armoire has to do with an item, for the badge on its icon.
// None: the armoire cannot hold it, or what the armoire holds is not known yet.
// Collected: the armoire holds it. NotCollected: the armoire can hold it, and does not.
public enum CollectState { None, Collected, NotCollected }

public static class CollectStates
{
    // armoireKnown: the game has told the plugin what the armoire holds, now or in an
    // earlier session. Without that every item would count as not collected.
    public static CollectState Of(bool armoireKnown, bool armoireCanHold, bool armoireHolds)
    {
        if (!armoireKnown || !armoireCanHold) return CollectState.None;
        return armoireHolds ? CollectState.Collected : CollectState.NotCollected;
    }

    // The state of an outfit, from its pieces. An outfit only has one when the armoire
    // can hold every piece; then it is collected when the armoire holds them all.
    public static CollectState OfGroup(IEnumerable<CollectState> pieces)
    {
        var any = false;
        var allCollected = true;
        foreach (var piece in pieces)
        {
            if (piece == CollectState.None) return CollectState.None;
            any = true;
            if (piece != CollectState.Collected) allCollected = false;
        }
        if (!any) return CollectState.None;
        return allCollected ? CollectState.Collected : CollectState.NotCollected;
    }

    // Several items can share one icon. A window that only shows the icon gets a badge
    // when all of them agree; when they do not, no badge is better than a wrong one.
    public static CollectState Shared(IEnumerable<CollectState> itemsWithOneIcon)
    {
        var shared = CollectState.None;
        var first = true;
        foreach (var state in itemsWithOneIcon)
        {
            if (first) shared = state;
            else if (state != shared) return CollectState.None;
            first = false;
        }
        return shared;
    }

    public static string Tip(CollectState state) => state switch
    {
        CollectState.Collected => "The armoire holds this item.",
        CollectState.NotCollected => "The armoire can hold this item, but does not hold it yet.",
        _ => "",
    };

    public static string GroupTip(CollectState state) => state switch
    {
        CollectState.Collected => "The armoire holds every piece of this outfit.",
        CollectState.NotCollected => "The armoire can hold every piece of this outfit, but does not hold them all yet.",
        _ => "",
    };
}
