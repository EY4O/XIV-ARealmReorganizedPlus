using System.Numerics;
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

    public string TabLabel => $"Dresser → Armoire ({main.StorableCandidates.Count})###armoire";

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
            MainWindow.TextDisabledWrapped($"in outfit {main.ResolveItemName(outfitId)}, stays there");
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

    public void Draw()
    {
        main.DrawCabinetUnavailableBanner();

        var storable = main.StorableCandidates;
        if (storable.Count == 0)
        {
            MainWindow.TextDisabledWrapped("Nothing in your dresser is currently armoire-eligible.");
            return;
        }

        main.DrawTransferPickControls();
        using var list = ImRaii.Child("##armoirelist", Vector2.Zero);
        if (list)
        {
            foreach (var id in storable)
                DrawItem(id);
        }
    }
}
