using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace ARealmReorganized.Services;

// One way to get an item, as far as the game's own data says.
public sealed record ItemSource(string Kind, string Text);

// Where the items of the collection come from, read out of the game's data once.
//
// The game has no single field for how an item is obtained, so this gathers what its
// sheets do say: an achievement that awards the item, a quest that gives it, a shop that
// sells it for gil or trades it for something else. Seasonal event and store items are
// in none of those, so for many items the answer is that the game data does not say.
// Game thread only, since it reads the sheets.
internal sealed class ItemSources
{
    // More than this for one item is a list nobody reads.
    private const int MaxSourcesPerItem = 6;

    private readonly Dictionary<uint, List<ItemSource>> byItem = new();
    private bool built;

    // wanted: the only items the index keeps, so it stays small.
    public void Build(IReadOnlySet<uint> wanted)
    {
        if (built) return;
        built = true;

        Guarded("achievements", () => ReadAchievements(wanted));
        Guarded("quests", () => ReadQuests(wanted));
        Guarded("gil shops", () => ReadGilShops(wanted));
        Guarded("special shops", () => ReadSpecialShops(wanted));
    }

    public IReadOnlyList<ItemSource> For(uint itemId) =>
        byItem.TryGetValue(itemId, out var sources) ? sources : Array.Empty<ItemSource>();

    private void Add(uint itemId, string kind, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!byItem.TryGetValue(itemId, out var sources)) byItem[itemId] = sources = new List<ItemSource>();
        if (sources.Count >= MaxSourcesPerItem) return;
        if (sources.Any(s => s.Kind == kind && s.Text == text)) return;
        sources.Add(new ItemSource(kind, text));
    }

    private void ReadAchievements(IReadOnlySet<uint> wanted)
    {
        var sheet = Service.DataManager.GetExcelSheet<Achievement>();
        if (sheet == null) return;
        foreach (var row in sheet)
        {
            var itemId = row.Item.RowId;
            if (itemId == 0 || !wanted.Contains(itemId)) continue;
            var name = row.Name.ExtractText();
            var description = row.Description.ExtractText();
            Add(itemId, "Achievement", description.Length == 0 ? name : $"{name}: {description}");
        }
    }

    private void ReadQuests(IReadOnlySet<uint> wanted)
    {
        var sheet = Service.DataManager.GetExcelSheet<Quest>();
        if (sheet == null) return;
        foreach (var row in sheet)
        {
            var name = row.Name.ExtractText();
            if (name.Length == 0) continue;

            foreach (var reward in row.Reward)
            {
                if (reward.RowId != 0 && reward.Is<Item>() && wanted.Contains(reward.RowId)) Add(reward.RowId, "Quest", name);
            }
            foreach (var reward in row.OptionalItemReward)
            {
                if (reward.RowId != 0 && wanted.Contains(reward.RowId)) Add(reward.RowId, "Quest", $"{name} (a reward to choose)");
            }
        }
    }

    private void ReadGilShops(IReadOnlySet<uint> wanted)
    {
        var items = Service.DataManager.GetSubrowExcelSheet<GilShopItem>();
        var shops = Service.DataManager.GetExcelSheet<GilShop>();
        if (items == null) return;
        foreach (var shop in items)
        {
            string? shopName = null;
            foreach (var row in shop)
            {
                var itemId = row.Item.RowId;
                if (itemId == 0 || !wanted.Contains(itemId)) continue;
                shopName ??= shops?.GetRowOrDefault(shop.RowId)?.Name.ExtractText() ?? "";
                Add(itemId, "Gil shop", shopName.Length == 0 ? "Sold for gil." : shopName);
            }
        }
    }

    private void ReadSpecialShops(IReadOnlySet<uint> wanted)
    {
        var sheet = Service.DataManager.GetExcelSheet<SpecialShop>();
        var itemSheet = Service.DataManager.GetExcelSheet<Item>();
        if (sheet == null) return;
        foreach (var shop in sheet)
        {
            var shopName = shop.Name.ExtractText();
            foreach (var entry in shop.Item)
            {
                foreach (var received in entry.ReceiveItems)
                {
                    var itemId = received.Item.RowId;
                    if (itemId == 0 || !wanted.Contains(itemId)) continue;

                    var costs = new List<string>();
                    foreach (var cost in entry.ItemCosts)
                    {
                        if (cost.ItemCost.RowId == 0 || cost.CurrencyCost == 0) continue;
                        var costName = itemSheet?.GetRowOrDefault(cost.ItemCost.RowId)?.Name.ExtractText();
                        if (!string.IsNullOrEmpty(costName)) costs.Add($"{cost.CurrencyCost} {costName}");
                    }

                    var price = costs.Count == 0 ? "" : $" for {string.Join(" and ", costs)}";
                    Add(itemId, "Exchange", shopName.Length == 0 ? $"Traded{price}." : $"{shopName}{price}");
                }
            }
        }
    }

    // One sheet that reads badly must not cost the others.
    private static void Guarded(string what, System.Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex)
        {
            Service.Log.Warning(ex, "Item sources: could not read {What}.", what);
        }
    }
}
