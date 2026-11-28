using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Automation.Batches;

namespace ARealmReorganized.Logic;

// Where one piece of an outfit stands for the collection.
public enum PieceState
{
    // The armoire holds it: collected.
    InArmoire,

    // Owned, but somewhere else: the dresser, the bags, the Armoury Chest or a retainer.
    OwnedElsewhere,

    // Not owned anywhere the plugin can see.
    Missing,
}

// One piece of an outfit, and for a piece owned elsewhere, where.
public sealed record CollectionPiece(uint ItemId, PieceState State, string Where);

// One outfit the armoire can hold in full, with its pieces in the set's own order.
public sealed record CollectionOutfit(uint SetItemId, string Name, string Category, IReadOnlyList<CollectionPiece> Pieces)
{
    public int InArmoire => Pieces.Count(p => p.State == PieceState.InArmoire);
    public int OwnedElsewhere => Pieces.Count(p => p.State == PieceState.OwnedElsewhere);
    public int Missing => Pieces.Count(p => p.State == PieceState.Missing);

    // Collected means the armoire holds every piece, as the player chose. Owning a piece
    // somewhere else is a step on the way, not the end of it.
    public bool Collected => InArmoire == Pieces.Count;

    // Every piece is owned and at least one is not in the armoire yet: the batches can
    // finish this one with no piece left to find.
    public bool ReadyToStore => Missing == 0 && !Collected;
}

// Builds the collection: every outfit of which the armoire can hold all pieces, and where
// each of its pieces stands. A set with even one piece the armoire cannot hold is not in
// it, since that outfit could never be collected there.
public static class OutfitCollection
{
    public static IReadOnlyList<CollectionOutfit> Build(
        IEnumerable<SetDefinition> sets,
        Func<uint, bool> armoireCanHold,
        Func<uint, bool> armoireHolds,
        Func<uint, string?> whereOwned,
        Func<uint, string> nameOf,
        Func<uint, string> categoryOf)
    {
        var result = new List<CollectionOutfit>();
        foreach (var set in sets)
        {
            var pieceIds = set.PieceIds.Where(id => id != 0).Distinct().ToList();
            if (pieceIds.Count == 0 || !pieceIds.All(armoireCanHold)) continue;

            var pieces = new List<CollectionPiece>(pieceIds.Count);
            foreach (var itemId in pieceIds)
            {
                if (armoireHolds(itemId))
                {
                    pieces.Add(new CollectionPiece(itemId, PieceState.InArmoire, ""));
                    continue;
                }
                var where = whereOwned(itemId);
                pieces.Add(where == null
                    ? new CollectionPiece(itemId, PieceState.Missing, "")
                    : new CollectionPiece(itemId, PieceState.OwnedElsewhere, where));
            }

            result.Add(new CollectionOutfit(set.SetItemId, nameOf(set.SetItemId), categoryOf(pieceIds[0]), pieces));
        }

        return result
            .OrderBy(o => o.Category, StringComparer.Ordinal)
            .ThenBy(o => o.Name, StringComparer.Ordinal)
            .ThenBy(o => o.SetItemId)
            .ToList();
    }
}
