using System.Collections.Generic;
using System.Linq;
using ARealmReorganized.Logic;
using ARealmReorganized.Models;
using ARealmReorganized.Services;

namespace ARealmReorganized;

// The collection: every outfit the armoire can hold in full, where each piece stands, and
// how the game's data says a missing piece is obtained. Read-only; nothing here moves an item.
public sealed partial class Plugin
{
    internal ItemSources Sources { get; } = new();

    // Reads what a scan reads, so it is as fresh as that: the armoire and the retainers
    // only as last seen. Game thread only.
    public IReadOnlyList<CollectionOutfit> BuildCollection()
    {
        var owned = OwnedPlaces();
        var outfits = OutfitCollection.Build(
            SetActions.Sets,
            Eligibility.IsEligible,
            Cabinet.IsAlreadyStored,
            itemId => owned.GetValueOrDefault(itemId),
            MainWindow.ResolveItemName,
            Eligibility.CategoryOf);

        Sources.Build(outfits.SelectMany(o => o.Pieces).Select(p => p.ItemId).ToHashSet());
        return outfits;
    }

    // Every place outside the armoire where an item is known to be, in words.
    private Dictionary<uint, string> OwnedPlaces()
    {
        var places = new Dictionary<uint, List<string>>();

        void Add(uint itemId, string place)
        {
            if (!places.TryGetValue(itemId, out var list)) places[itemId] = list = new List<string>();
            if (!list.Contains(place)) list.Add(place);
        }

        foreach (var item in Dresser.Snapshot())
            Add(item.ItemId, item.IsInOutfit
                ? $"the outfit {MainWindow.ResolveItemName(item.OutfitItemId)} in the dresser"
                : "the dresser");

        foreach (var entry in InventoryReader.ReadAll().Entries)
            Add(entry.ItemId, entry.Source switch
            {
                InventorySource.Inventory => "your bags",
                InventorySource.Armoury => "the Armoury Chest",
                InventorySource.Saddlebag => "the saddlebag",
                _ => "a retainer",
            });

        foreach (var retainer in Config.CachedRetainers.Values)
        {
            var place = string.IsNullOrEmpty(retainer.Name) ? "a retainer" : $"retainer {retainer.Name}";
            foreach (var entry in retainer.Entries) Add(entry.ItemId, place);
        }

        return places.ToDictionary(pair => pair.Key, pair => string.Join(", ", pair.Value));
    }
}
