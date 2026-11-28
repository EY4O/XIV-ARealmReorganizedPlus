using System.Collections.Generic;

namespace ARealmReorganized.Logic;

// The items the player locked: no batch moves or discards them.
//
// An entry is an item id. For a set or an outfit it is the outfit's own item id, which
// the Sets tab and the Dresser to Armoire tab share. The list lives in the settings, so
// it holds across sessions; this class is the one way in and out of it.
public sealed class KeepList(ISet<uint> items)
{
    public int Count => items.Count;

    public IEnumerable<uint> Items => items;

    public bool Holds(uint itemId) => items.Contains(itemId);

    // The first of these items that is on the list, or 0 when none is.
    public uint FirstHeld(IEnumerable<uint> itemIds)
    {
        foreach (var itemId in itemIds)
        {
            if (items.Contains(itemId)) return itemId;
        }
        return 0;
    }

    // Puts the item on the list, or takes it off. True when it is on the list afterwards.
    public bool Toggle(uint itemId)
    {
        if (items.Remove(itemId)) return false;
        items.Add(itemId);
        return true;
    }

    public bool Remove(uint itemId) => items.Remove(itemId);
}
