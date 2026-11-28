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

        // Within a category the nearest to complete come first: what is left to find, then
        // what is left to store. A collected outfit has nothing left, so it goes last.
        return result
            .OrderBy(o => o.Category, StringComparer.Ordinal)
            .ThenBy(o => o.Collected)
            .ThenBy(o => o.Missing)
            .ThenBy(o => o.OwnedElsewhere)
            .ThenBy(o => o.Name, StringComparer.Ordinal)
            .ThenBy(o => o.SetItemId)
            .ToList();
    }

    // Every piece that is owned but not in the armoire, across all the outfits: what the
    // batches could store today.
    public static IReadOnlySet<uint> OwnedNotStored(IEnumerable<CollectionOutfit> outfits) =>
        outfits.SelectMany(o => o.Pieces)
            .Where(p => p.State == PieceState.OwnedElsewhere)
            .Select(p => p.ItemId)
            .ToHashSet();

    // The missing pieces of the outfits on the wish list, each once, with the outfits it
    // would complete: everything there is still to get.
    public static IReadOnlyList<ShoppingItem> ShoppingList(IEnumerable<CollectionOutfit> outfits, IReadOnlySet<uint> wished)
    {
        var order = new List<uint>();
        var outfitsByPiece = new Dictionary<uint, List<string>>();
        foreach (var outfit in outfits.Where(o => wished.Contains(o.SetItemId)))
        {
            foreach (var piece in outfit.Pieces.Where(p => p.State == PieceState.Missing))
            {
                if (!outfitsByPiece.TryGetValue(piece.ItemId, out var names))
                {
                    outfitsByPiece[piece.ItemId] = names = new List<string>();
                    order.Add(piece.ItemId);
                }
                if (!names.Contains(outfit.Name)) names.Add(outfit.Name);
            }
        }
        return order.Select(itemId => new ShoppingItem(itemId, outfitsByPiece[itemId])).ToList();
    }
}

// One piece still to get, and the wished outfits it belongs to.
public sealed record ShoppingItem(uint ItemId, IReadOnlyList<string> Outfits);

// The collection as a text file, to read outside the game.
public static class CollectionExport
{
    public static string Text(
        IReadOnlyList<CollectionOutfit> outfits,
        IReadOnlySet<uint> wished,
        Func<uint, string> nameOf,
        Func<uint, IReadOnlyList<string>> sourcesOf,
        DateTime when)
    {
        var text = new System.Text.StringBuilder();
        var collected = outfits.Count(o => o.Collected);
        var ready = outfits.Count(o => o.ReadyToStore);
        text.AppendLine($"A Realm Reorganized+ collection, {when:yyyy-MM-dd HH:mm}");
        text.AppendLine($"{collected} of {outfits.Count} outfits in the armoire. {ready} more owned in full, not stored yet.");
        text.AppendLine("[x] collected   [~] owned in full, not stored yet   [ ] not complete   * on the wish list");

        foreach (var group in outfits.GroupBy(o => o.Category))
        {
            var all = group.ToList();
            text.AppendLine();
            text.AppendLine($"== {(group.Key.Length == 0 ? "Other" : group.Key)} ({all.Count(o => o.Collected)} / {all.Count})");
            foreach (var outfit in all)
            {
                var mark = outfit.Collected ? "[x]" : outfit.ReadyToStore ? "[~]" : "[ ]";
                var star = wished.Contains(outfit.SetItemId) ? " *" : "";
                var count = outfit.Collected ? "" : $" - {outfit.InArmoire} of {outfit.Pieces.Count} in the armoire, {outfit.Missing} missing";
                text.AppendLine($"{mark} {outfit.Name}{star}{count}");
                if (outfit.Collected) continue;

                foreach (var piece in outfit.Pieces)
                {
                    var name = nameOf(piece.ItemId);
                    switch (piece.State)
                    {
                        case PieceState.InArmoire:
                            text.AppendLine($"      in the armoire: {name}");
                            break;
                        case PieceState.OwnedElsewhere:
                            text.AppendLine($"      owned, in {piece.Where}: {name}");
                            break;
                        default:
                            text.AppendLine($"      missing: {name}");
                            foreach (var source in sourcesOf(piece.ItemId))
                                text.AppendLine($"            {source}");
                            break;
                    }
                }
            }
        }
        return text.ToString();
    }
}
