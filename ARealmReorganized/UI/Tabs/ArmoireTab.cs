using System.Numerics;
using ARealmReorganized.Automation.Batches;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace ARealmReorganized.UI.Tabs;

internal sealed class ArmoireTab
{
    private readonly MainWindow main;

    public ArmoireTab(MainWindow main)
    {
        this.main = main;
    }

    // Two numbers: what the batch can move, of what the tab lists.
    public string TabLabel => $"Dresser → Armoire ({main.TransferMovable} / {main.TransferListed})###armoire";

    // A loose dresser copy gets a tick for the batch. A piece that only sits inside an
    // outfit has none: the outfit already takes one slot, so it is listed and left alone.
    private void DrawItem(uint itemId)
    {
        using var wrap = MainWindow.RowWrap();
        var kept = main.IsKept(itemId);
        var inGearSet = main.IsUsedByGearSet(itemId);
        var candidate = main.TransferCandidateFor(itemId);
        if (candidate == null)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
            ImGui.AlignTextToFramePadding();
            main.DrawItemIcon(itemId);
            ImGui.TextUnformatted(main.ResolveItemName(itemId));
            main.TryOnOnRightClick(itemId);
            if (kept) MainWindow.DrawKeptMark();
            var outfitId = main.OutfitOf(itemId);
            if (outfitId != 0)
            {
                var outfit = main.OutfitCandidateFor(outfitId);
                ImGui.SameLine();
                MainWindow.TextDisabledWrapped(
                    kept ? $"in outfit {main.ResolveItemName(outfitId)}, which stays whole while this piece is kept"
                    : outfit != null && !main.IsUsedByGearSet(outfit)
                        ? $"in outfit {main.ResolveItemName(outfitId)}, moves when that outfit is ticked"
                        : $"in outfit {main.ResolveItemName(outfitId)}, stays there");
            }
            main.DrawKeepButton(itemId, $"piece{itemId}");
            return;
        }

        var slot = candidate.SlotIndex;
        var picked = main.IsTransferPicked(slot);
        using (ImRaii.Disabled(main.BatchLocked || kept || inGearSet))
        {
            if (ImGui.Checkbox($"##transfer{slot}", ref picked)) main.SetTransferPicked(slot, picked);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(kept
                ? "On your keep list. Take it off the list with the lock at the end of the row."
                : inGearSet ? "A gear set uses this item, so it stays in the dresser."
                : "Ticked items move from the dresser to your inventory, then into the armoire.");

        ImGui.SameLine();
        main.DrawItemIcon(itemId);
        ImGui.TextUnformatted(main.ResolveItemName(itemId));
        main.TryOnOnRightClick(itemId);
        if (kept) MainWindow.DrawKeptMark();
        if (inGearSet) MainWindow.DrawGearSetMark();
        if (candidate.Note.Length > 0)
        {
            ImGui.SameLine();
            if (candidate.IsDyed)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning))
                    ImGui.TextUnformatted(candidate.Note);
            }
            else
            {
                MainWindow.TextDisabledWrapped(candidate.Note);
            }
        }
        main.DrawKeepButton(itemId, $"transfer{slot}");
    }

    // An outfit the armoire can replace gets one tick for all its pieces.
    private void DrawOutfit(OutfitCandidate outfit)
    {
        using var wrap = MainWindow.RowWrap();
        var heldBy = main.KeptPieceOf(outfit);
        var kept = main.IsKept(outfit.SetItemId) || heldBy != 0;
        var inGearSet = main.IsUsedByGearSet(outfit);
        var picked = main.IsOutfitPicked(outfit.DresserSlot);
        using (ImRaii.Disabled(main.BatchLocked || kept || inGearSet))
        {
            if (ImGui.Checkbox($"##outfit{outfit.DresserSlot}", ref picked)) main.SetOutfitPicked(outfit.DresserSlot, picked);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(kept
                ? "On your keep list, or one of its pieces is. The outfit stays whole."
                : inGearSet ? "A gear set uses one of its pieces, so the outfit stays whole."
                : "A ticked outfit is taken apart: its pieces move to your inventory, then into the armoire.\n" +
                  "A piece the armoire holds already stays in your bags, for the Discard copies batch.");

        ImGui.SameLine();
        main.DrawSetIcon(outfit.SetItemId);
        ImGui.TextUnformatted(outfit.Name);
        main.TryOnSetOnRightClick(outfit.SetItemId);
        if (kept) MainWindow.DrawKeptMark();
        if (inGearSet) MainWindow.DrawGearSetMark();
        if (outfit.Note.Length > 0)
        {
            ImGui.SameLine();
            MainWindow.TextDisabledWrapped(outfit.Note);
        }
        main.DrawKeepButton(outfit.SetItemId, $"outfit{outfit.DresserSlot}", heldBy);
    }

    public void Draw()
    {
        main.DrawCabinetUnavailableBanner();

        var storable = main.StorableCandidates;
        var outfits = main.OutfitCandidates;
        if (storable.Count == 0 && outfits.Count == 0)
        {
            Theme.EmptyState(FontAwesomeIcon.CheckCircle, "Nothing in your dresser can go to the armoire.");
            return;
        }

        main.DrawTransferPickControls();
        using var list = ImRaii.Child("##armoirelist", Vector2.Zero);
        if (!list) return;

        if (outfits.Count > 0
            && ImGui.CollapsingHeader($"Outfits the armoire can replace ({outfits.Count})###outfitsToArmoire", ImGuiTreeNodeFlags.DefaultOpen))
        {
            MainWindow.TextDisabledWrapped(
                "The armoire can hold every piece of these outfits, so taking one apart frees its dresser slot. " +
                "To make an outfit again costs one glamour prism for each piece.");
            foreach (var outfit in outfits)
                DrawOutfit(outfit);
            ImGui.Spacing();
        }

        foreach (var id in storable)
            DrawItem(id);
    }
}
