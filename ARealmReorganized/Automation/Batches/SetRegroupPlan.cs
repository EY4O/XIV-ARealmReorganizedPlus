using System;
using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Models;

namespace ARealmReorganized.Automation.Batches;

// A set as the game defines it: the outfit's own item id, and its pieces in sheet order
// (0 where the set has no piece for a slot).
public sealed record SetDefinition(uint SetItemId, IReadOnlyList<uint> PieceIds);

// A piece sitting loose in the dresser.
public sealed record DresserPiece(uint ItemId, ushort DresserSlot, byte Stain0, byte Stain1)
{
    public bool IsDyed => Stain0 != 0 || Stain1 != 0;
}

// A piece carried in the bags or the armoury chest. Two readings of the same slot are
// equal only while the very same copy is in it.
public sealed record BagPiece(
    uint ItemId, int Container, int Slot, bool IsDyed, int MateriaCount, bool InGearSet, CopyDetails Details = default)
{
    public int Key => Container * 1000 + Slot;

    // Putting gear in the dresser strips materia and a glamour cast on it, and a gear set
    // would lose the piece.
    public bool IsSafe => MateriaCount == 0 && Details.GlamourId == 0 && !InGearSet;

    // One of the four inventory bags, as opposed to the Armoury Chest. Container is the
    // game's own number for the place, and the bags are the first four.
    public bool InInventoryBags => Container is >= 0 and <= 3;
}

// One set that can be made into an outfit, or have pieces added to the outfit it already
// is. Every piece listed here goes in, and each one costs a glamour prism.
public sealed record SetCandidate(
    uint SetItemId,
    string Name,
    int TotalPieces,
    ushort? OutfitSlot,
    int PiecesInOutfit,
    IReadOnlyList<DresserPiece> DresserPieces,
    IReadOnlyList<BagPiece> BagPieces,
    int BagPiecesLeftOut,
    bool SelectedByDefault,
    string Note)
{
    public int PrismCost => DresserPieces.Count + BagPieces.Count;
    public int PiecesAfter => PiecesInOutfit + PrismCost;
    public int DyedPieces => DresserPieces.Count(p => p.IsDyed) + BagPieces.Count(p => p.IsDyed);
}

// Decides which sets can be regrouped into outfits.
//
// The game builds an outfit only from pieces in the bags, so a loose dresser piece has to
// come out and go back in as part of the outfit; a piece already carried goes straight
// in. A set is offered when the dresser has something of it to tidy: a loose piece, or an
// outfit with room. A new outfit needs two pieces, since one piece alone frees nothing.
// A piece is only promised to one set.
//
// A set with nothing in the dresser is offered too, as a new outfit from what is carried,
// but more narrowly: only pieces in the inventory bags, since gear in the Armoury Chest
// may be there to be worn, and only pieces the armoire cannot hold, since those belong in
// the armoire, which costs no slot and no prism.
public static class SetRegroupPlan
{
    // The game's own outfit window hands over at most this many pieces at once.
    public const int MaxPiecesPerOutfit = 9;

    public static IReadOnlyList<SetCandidate> Candidates(
        IEnumerable<SetDefinition> sets,
        IEnumerable<DresserItem> dresserItems,
        IEnumerable<BagPiece> bagPieces,
        Func<uint, string> nameOf,
        Func<uint, bool>? isUnique = null,
        Func<uint, bool>? armoireCanHold = null)
    {
        isUnique ??= _ => false;
        armoireCanHold ??= _ => false;
        var dresser = dresserItems.ToList();
        var looseByItem = dresser
            .Where(i => !i.IsInOutfit)
            .GroupBy(i => i.ItemId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(i => i.Stain0 != 0 || i.Stain1 != 0).ThenBy(i => i.SlotIndex).ToList());
        var outfitBySet = dresser
            .Where(i => i.IsInOutfit)
            .GroupBy(i => i.OutfitItemId)
            .ToDictionary(g => g.Key, g => (Slot: g.First().SlotIndex, Pieces: g.Select(i => i.ItemId).ToHashSet()));
        var bagsByItem = bagPieces
            .GroupBy(p => p.ItemId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.IsSafe).ThenBy(p => p.Key).ToList());

        // Sets with the most to gain choose their pieces first.
        var usedDresser = new HashSet<ushort>();
        var usedBags = new HashSet<int>();
        var ordered = sets
            .Select(set => (Set: set, Draft: Draft(set, looseByItem, outfitBySet, bagsByItem, usedDresser, usedBags, isUnique, armoireCanHold)))
            .Where(x => x.Draft != null)
            .OrderByDescending(x => x.Draft!.Value.Dresser.Count)
            .ThenByDescending(x => x.Draft!.Value.Bags.Count)
            .ThenBy(x => x.Set.SetItemId)
            .Select(x => x.Set)
            .ToList();

        var result = new List<SetCandidate>();
        foreach (var set in ordered)
        {
            if (Draft(set, looseByItem, outfitBySet, bagsByItem, usedDresser, usedBags, isUnique, armoireCanHold) is not { } draft) continue;
            foreach (var piece in draft.Dresser) usedDresser.Add(piece.DresserSlot);
            foreach (var piece in draft.Bags) usedBags.Add(piece.Key);

            var total = set.PieceIds.Where(id => id != 0).Distinct().Count();
            result.Add(new SetCandidate(
                set.SetItemId, nameOf(set.SetItemId), total, draft.OutfitSlot, draft.InOutfit,
                draft.Dresser, draft.Bags, draft.LeftOut,
                SelectedByDefault: true,
                Note: Describe(draft)));
        }
        return result.OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.SetItemId).ToList();
    }

    private readonly record struct DraftSet(
        ushort? OutfitSlot, int InOutfit, List<DresserPiece> Dresser, List<BagPiece> Bags, int LeftOut, int UniqueFromBags,
        bool CarriedOnly);

    private static DraftSet? Draft(
        SetDefinition set,
        Dictionary<uint, List<DresserItem>> looseByItem,
        Dictionary<uint, (ushort Slot, HashSet<uint> Pieces)> outfitBySet,
        Dictionary<uint, List<BagPiece>> bagsByItem,
        HashSet<ushort> usedDresser,
        HashSet<int> usedBags,
        Func<uint, bool> isUnique,
        Func<uint, bool> armoireCanHold)
    {
        var hasOutfit = outfitBySet.TryGetValue(set.SetItemId, out var outfit);
        var dresserPieces = new List<DresserPiece>();
        var bags = new List<BagPiece>();
        var leftOut = 0;
        var uniqueFromBags = 0;
        var looseSeen = false;

        foreach (var pieceId in set.PieceIds.Where(id => id != 0).Distinct())
        {
            if (hasOutfit && outfit.Pieces.Contains(pieceId)) continue;

            var loose = looseByItem.GetValueOrDefault(pieceId)?.FirstOrDefault(i => !usedDresser.Contains(i.SlotIndex));
            var carried = bagsByItem.GetValueOrDefault(pieceId)?.Where(p => !usedBags.Contains(p.Key)).ToList();
            var isCarried = carried is { Count: > 0 };
            var hasLoose = loose is { ItemId: not 0 };
            looseSeen |= hasLoose;

            // The game will not take a unique item out of the dresser while one is
            // carried, so the dresser's copy cannot be the one that goes in. The carried
            // copy can: it goes straight into the outfit, and the dresser's copy stays
            // loose, a duplicate for the Duplicates tab.
            var looseIsStuck = hasLoose && isCarried && isUnique(pieceId);

            if (hasLoose && !looseIsStuck)
            {
                var copy = loose!.Value;
                dresserPieces.Add(new DresserPiece(copy.ItemId, copy.SlotIndex, copy.Stain0, copy.Stain1));
                continue;
            }

            if (!isCarried) continue;
            if (!carried![0].IsSafe)
            {
                leftOut++;
                continue;
            }
            bags.Add(carried[0]);
            if (looseIsStuck) uniqueFromBags++;
        }

        // Nothing of this set is in the dresser: the outfit would be made from carried
        // pieces alone, and for that only the narrower choice of pieces counts.
        var carriedOnly = dresserPieces.Count == 0 && !hasOutfit && !looseSeen;
        if (carriedOnly) bags.RemoveAll(p => !p.InInventoryBags || armoireCanHold(p.ItemId));

        while (dresserPieces.Count + bags.Count > MaxPiecesPerOutfit && bags.Count > 0) bags.RemoveAt(bags.Count - 1);
        while (dresserPieces.Count > MaxPiecesPerOutfit) dresserPieces.RemoveAt(dresserPieces.Count - 1);

        var handed = dresserPieces.Count + bags.Count;
        if (handed == 0) return null;
        if (!hasOutfit && handed < 2) return null;

        return new DraftSet(
            hasOutfit ? outfit.Slot : null, hasOutfit ? outfit.Pieces.Count : 0, dresserPieces, bags, leftOut, uniqueFromBags,
            carriedOnly);
    }

    private static string Describe(DraftSet draft)
    {
        var notes = new List<string>();
        if (draft.CarriedOnly) notes.Add("Nothing of this set is in the dresser yet.");
        var dyed = draft.Dresser.Count(p => p.IsDyed) + draft.Bags.Count(p => p.IsDyed);
        if (dyed > 0) notes.Add($"{dyed} dyed {Pieces(dyed)} will lose the dye.");
        if (draft.LeftOut > 0) notes.Add($"{draft.LeftOut} bag {Pieces(draft.LeftOut)} left out (materia, glamour or gear set).");
        if (draft.UniqueFromBags > 0)
            notes.Add($"{draft.UniqueFromBags} unique {Pieces(draft.UniqueFromBags)} " +
                      $"{(draft.UniqueFromBags == 1 ? "comes" : "come")} from your bags; the dresser's own copy stays loose.");
        return string.Join(" ", notes);
    }

    private static string Pieces(int count) => count == 1 ? "piece" : "pieces";
}
