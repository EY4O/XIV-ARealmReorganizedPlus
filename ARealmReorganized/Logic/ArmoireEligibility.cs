using System.Collections.Generic;
using Lumina.Excel.Sheets;

namespace ARealmReorganized.Logic;

public sealed class ArmoireEligibility
{
    private readonly Dictionary<uint, uint> itemToCabinetId = new();
    private readonly Dictionary<uint, string> itemToCategory = new();

    public ArmoireEligibility()
    {
        var sheet = Service.DataManager.GetExcelSheet<Cabinet>();
        if (sheet is null) return;
        foreach (var row in sheet)
        {
            var itemId = row.Item.RowId;
            if (itemId == 0) continue;
            itemToCabinetId[itemId] = row.RowId;

            // The armoire's own name for the group the item is listed under.
            var category = row.Category.ValueNullable?.Category.ValueNullable?.Text.ExtractText();
            if (!string.IsNullOrWhiteSpace(category)) itemToCategory[itemId] = category;
        }
        Service.Log.Information($"Loaded {itemToCabinetId.Count} armoire-eligible items.");
    }

    public bool IsEligible(uint itemId) => itemToCabinetId.ContainsKey(itemId);

    public bool TryGetCabinetId(uint itemId, out uint cabinetId) =>
        itemToCabinetId.TryGetValue(itemId, out cabinetId);

    // The armoire's category for the item, in the client's language; empty when unknown.
    public string CategoryOf(uint itemId) => itemToCategory.GetValueOrDefault(itemId, "");

    public IEnumerable<uint> AllCabinetIds() => itemToCabinetId.Values;

    // Every item the armoire can hold.
    public IEnumerable<uint> AllItemIds() => itemToCabinetId.Keys;

    public int Count => itemToCabinetId.Count;
}
