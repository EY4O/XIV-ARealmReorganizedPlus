using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Models;

namespace ARealmReorganized.Automation.Batches;

// One piece inside an outfit. Position is where the piece sits in the set's own list of
// pieces, which is how the game tells the pieces of an outfit apart.
public sealed record OutfitPiece(uint ItemId, int Position, bool ArmoireHolds);

// An outfit in the dresser that the armoire can replace: every piece in it is one the
// armoire can hold, so taking the outfit apart frees its dresser slot.
public sealed record OutfitCandidate(
    uint SetItemId,
    string Name,
    ushort DresserSlot,
    IReadOnlyList<OutfitPiece> Pieces,
    bool SelectedByDefault,
    string Note)
{
    // Pieces that go into the armoire, and pieces the armoire holds already, which come
    // out as spare copies.
    public int ToStore => Pieces.Count(p => !p.ArmoireHolds);
    public int Spare => Pieces.Count(p => p.ArmoireHolds);
}

// Decides which outfits are offered for the move to the armoire.
//
// A piece in the armoire takes no dresser slot, and an outfit takes one however many
// pieces it holds. So an outfit is worth taking apart only when all of its pieces can go
// to the armoire: then the slot comes free. One piece the armoire cannot hold would keep
// the outfit, and its slot, in the dresser, so such an outfit is not offered. Whether the
// outfit is complete does not matter. Every outfit offered starts ticked, as the player
// chose.
public static class OutfitToArmoirePlan
{
    public static IReadOnlyList<OutfitCandidate> Candidates(
        IEnumerable<SetDefinition> sets,
        IEnumerable<DresserItem> dresserItems,
        Func<uint, bool> armoireCanHold,
        Func<uint, bool> armoireHolds,
        IReadOnlySet<uint> plateItemIds,
        Func<uint, string> nameOf)
    {
        var definitions = new Dictionary<uint, SetDefinition>();
        foreach (var set in sets) definitions.TryAdd(set.SetItemId, set);

        var result = new List<OutfitCandidate>();
        foreach (var outfit in dresserItems.Where(i => i.IsInOutfit).GroupBy(i => (i.OutfitItemId, i.SlotIndex)))
        {
            if (!definitions.TryGetValue(outfit.Key.OutfitItemId, out var definition)) continue;

            var pieces = new List<OutfitPiece>();
            var replaceable = true;
            foreach (var itemId in outfit.Select(i => i.ItemId).Distinct())
            {
                var position = IndexOf(definition.PieceIds, itemId);
                if (position < 0 || !armoireCanHold(itemId))
                {
                    replaceable = false;
                    break;
                }
                pieces.Add(new OutfitPiece(itemId, position, armoireHolds(itemId)));
            }
            if (!replaceable || pieces.Count == 0) continue;

            pieces.Sort((a, b) => a.Position.CompareTo(b.Position));
            result.Add(new OutfitCandidate(
                outfit.Key.OutfitItemId, nameOf(outfit.Key.OutfitItemId), outfit.Key.SlotIndex, pieces,
                SelectedByDefault: true,
                Note: Describe(pieces, plateItemIds)));
        }
        return result.OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.DresserSlot).ToList();
    }

    // The outfit's pieces as copies the dresser batch can take out, one at a time.
    public static IReadOnlyList<RestoreCandidate> Pieces(OutfitCandidate outfit) =>
        outfit.Pieces
            .Select(piece => new RestoreCandidate(
                piece.ItemId, outfit.DresserSlot, 0, 0, SelectedByDefault: true,
                Note: piece.ArmoireHolds
                    ? $"From the outfit {outfit.Name}. Spare copy: the armoire holds it already."
                    : $"From the outfit {outfit.Name}.",
                OutfitItemId: outfit.SetItemId, OutfitPosition: piece.Position))
            .ToList();

    private static string Describe(List<OutfitPiece> pieces, IReadOnlySet<uint> plateItemIds)
    {
        var toStore = pieces.Count(p => !p.ArmoireHolds);
        var spare = pieces.Count - toStore;
        var notes = new List<string>();
        if (toStore > 0) notes.Add($"{toStore} {Pieces(toStore)} to the armoire.");
        if (spare > 0)
        {
            var them = spare == 1 ? "it" : "them";
            notes.Add($"{spare} spare {Pieces(spare)}: the armoire holds {them} already, so the discard list gets {them}.");
        }
        if (pieces.Any(p => plateItemIds.Contains(p.ItemId))) notes.Add("Used in a glamour plate.");
        return string.Join(" ", notes);
    }

    private static int IndexOf(IReadOnlyList<uint> pieceIds, uint itemId)
    {
        for (var i = 0; i < pieceIds.Count; i++)
            if (pieceIds[i] == itemId) return i;
        return -1;
    }

    private static string Pieces(int count) => count == 1 ? "piece" : "pieces";
}
