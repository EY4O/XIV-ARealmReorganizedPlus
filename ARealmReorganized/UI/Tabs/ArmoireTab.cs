using System.Numerics;
using ARealmReorganized.Automation.Batches;
using Dalamud.Bindings.ImGui;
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
        var candidate = main.TransferCandidateFor(itemId);
        if (candidate == null)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(main.ResolveItemName(itemId));
            main.TryOnOnRightClick(itemId);
            var outfitId = main.OutfitOf(itemId);
            if (outfitId == 0) return;
            ImGui.SameLine();
            MainWindow.TextDisabledWrapped(main.OutfitCandidateFor(outfitId) != null
                ? $"in outfit {main.ResolveItemName(outfitId)}, moves when that outfit is ticked"
                : $"in outfit {main.ResolveItemName(outfitId)}, stays there");
            return;
        }

        var slot = candidate.SlotIndex;
        var picked = main.IsTransferPicked(slot);
        using (ImRaii.Disabled(main.BatchLocked))
        {
            if (ImGui.Checkbox($"##transfer{slot}", ref picked)) main.SetTransferPicked(slot, picked);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Ticked items move from the dresser to your inventory, then into the armoire.");

        ImGui.SameLine();
        ImGui.TextUnformatted(main.ResolveItemName(itemId));
        main.TryOnOnRightClick(itemId);
        if (candidate.Note.Length == 0) return;

        ImGui.SameLine();
        if (candidate.IsDyed)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning))
            using (ImRaii.TextWrapPos(0f))
                ImGui.TextUnformatted(candidate.Note);
        }
        else
        {
            MainWindow.TextDisabledWrapped(candidate.Note);
        }
    }

    // An outfit the armoire can replace gets one tick for all its pieces.
    private void DrawOutfit(OutfitCandidate outfit)
    {
        var picked = main.IsOutfitPicked(outfit.DresserSlot);
        using (ImRaii.Disabled(main.BatchLocked))
        {
            if (ImGui.Checkbox($"##outfit{outfit.DresserSlot}", ref picked)) main.SetOutfitPicked(outfit.DresserSlot, picked);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(
                "A ticked outfit is taken apart: its pieces move to your inventory, then into the armoire.\n" +
                "A piece the armoire holds already stays in your bags, for the Discard copies batch.");

        ImGui.SameLine();
        ImGui.TextUnformatted(outfit.Name);
        main.TryOnSetOnRightClick(outfit.SetItemId);
        if (outfit.Note.Length == 0) return;
        ImGui.SameLine();
        MainWindow.TextDisabledWrapped(outfit.Note);
    }

    public void Draw()
    {
        main.DrawCabinetUnavailableBanner();

        var storable = main.StorableCandidates;
        var outfits = main.OutfitCandidates;
        if (storable.Count == 0 && outfits.Count == 0)
        {
            MainWindow.TextDisabledWrapped("Nothing in your dresser is currently armoire-eligible.");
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
