using System.Collections.Generic;

namespace ARealmReorganized.Automation.Batches;

// The number the armoire window sends for an item when its row is clicked.
//
// The game keeps every row of its Cabinet sheet in one list sorted by the sheet's Order
// column, and the number is the row's position in that list, counted from zero. Rows that
// are only placeholders have Order 0 and no item, but they are in the list too, ahead of
// everything real, so they count. Rows with the same Order keep their sheet order.
//
// This was worked out from a store done by hand: the six numbers the window sent matched
// this rule exactly, and neither the row number nor the Order value itself matched.
public static class ArmoireStoreKeys
{
    public static IReadOnlyDictionary<uint, uint> Build(IEnumerable<(uint RowId, uint Order)> cabinetRows)
    {
        var sorted = new List<(uint RowId, uint Order)>(cabinetRows);
        sorted.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.RowId.CompareTo(b.RowId));

        var keys = new Dictionary<uint, uint>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++) keys[sorted[i].RowId] = (uint)i;
        return keys;
    }
}
