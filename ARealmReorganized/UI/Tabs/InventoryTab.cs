using System.Linq;
using System.Numerics;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Models;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace ARealmReorganized.UI.Tabs;

internal sealed class InventoryTab
{
    private static readonly (string Label, InventorySource Source)[] SectionsInDisplayOrder =
    [
        ("Inventory", InventorySource.Inventory),
        ("Armoury", InventorySource.Armoury),
        ("Saddlebag", InventorySource.Saddlebag),
    ];

    private readonly MainWindow main;

    public InventoryTab(MainWindow main)
    {
        this.main = main;
    }

    // Two numbers: what the batch can move, of what the tab lists.
    public string TabLabel => $"Inventory → Armoire ({main.StoreMovable} / {main.StoreListed})###inventory";

    public void Draw()
    {
        main.DrawCabinetUnavailableBanner();
        main.DrawSaddlebagUnavailableBanner();

        if (main.InventoryStorable.Count == 0)
        {
            MainWindow.TextDisabledWrapped("Nothing in your inventory, armoury, or saddlebag is currently armoire-eligible.");
            return;
        }

        main.DrawStorePickControls();
        using var list = ImRaii.Child("##inventorylist", Vector2.Zero);
        if (list)
        {
            foreach (var (label, source) in SectionsInDisplayOrder)
                DrawSection(label, source);
        }
    }

    private void DrawSection(string label, InventorySource source)
    {
        // The armoire window takes items from the bags and the armoury chest, so those
        // get a tick for the batch. It has no entry for the saddlebag; those stay a list.
        if (source != InventorySource.Saddlebag)
        {
            DrawStoreSection(label, source);
            return;
        }

        if (!main.InventoryBySource.TryGetValue(source, out var itemsInSection)) return;

        var headerLabel = $"{label} ({itemsInSection.Count})###invsection{source}";
        if (!ImGui.CollapsingHeader(headerLabel, ImGuiTreeNodeFlags.DefaultOpen)) return;

        MainWindow.TextDisabledWrapped("The armoire cannot take items from the saddlebag. Move them to your inventory first.");
        foreach (var entry in itemsInSection)
            main.DrawItemRow(entry);
    }

    private void DrawStoreSection(string label, InventorySource source)
    {
        var candidates = main.StoreCandidates.Where(c => SourceOf(c) == source).ToList();
        if (candidates.Count == 0) return;

        var headerLabel = $"{label} ({candidates.Count})###invsection{source}";
        if (!ImGui.CollapsingHeader(headerLabel, ImGuiTreeNodeFlags.DefaultOpen)) return;

        foreach (var candidate in candidates)
            DrawStoreCandidate(candidate);
    }

    private static InventorySource SourceOf(StoreCandidate candidate) =>
        candidate.Item.Location == StoreLocation.Inventory ? InventorySource.Inventory : InventorySource.Armoury;

    // The tick that puts this item in the batch, its name, and what storing it would cost.
    private void DrawStoreCandidate(StoreCandidate candidate)
    {
        using var wrap = MainWindow.RowWrap();
        var key = candidate.Item.Key;
        var kept = main.IsKept(candidate.Item.ItemId);
        var picked = main.IsStorePicked(key);
        using (ImRaii.Disabled(main.BatchLocked || kept))
        {
            if (ImGui.Checkbox($"##store{key}", ref picked)) main.SetStorePicked(key, picked);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(kept ? "On your keep list. Take it off the list with the lock at the end of the row."
                : candidate.Note.Length == 0 ? "Ticked items are stored in the armoire."
                : $"{candidate.Note}\nNot ticked by default.");

        ImGui.SameLine();
        main.DrawItemIcon(candidate.Item.ItemId);
        ImGui.TextUnformatted(main.ResolveItemName(candidate.Item.ItemId));
        main.TryOnOnRightClick(candidate.Item.ItemId);
        if (kept) MainWindow.DrawKeptMark();
        if (candidate.Note.Length > 0)
        {
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning))
                ImGui.TextUnformatted(candidate.Note);
        }
        main.DrawKeepButton(candidate.Item.ItemId, $"store{key}");
    }
}
