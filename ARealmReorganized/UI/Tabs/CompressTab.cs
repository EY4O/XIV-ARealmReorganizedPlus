using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Models;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace ARealmReorganized.UI.Tabs;

internal sealed class CompressTab
{
    private readonly MainWindow main;

    public CompressTab(MainWindow main)
    {
        this.main = main;
    }

    // Two numbers: what the batch can move, of what the tab lists.
    public string TabLabel => $"Sets ({main.SetsMovable} / {main.SetsListed})###compress";

    public void Draw()
    {
        var sets = main.SetGroups;
        var completeSets = sets.Where(g => g.Pieces.Count == g.TotalPieces).ToList();
        var partialSets = sets.Where(g => g.Pieces.Count < g.TotalPieces).ToList();

        var candidates = main.SetCandidates;
        if (completeSets.Count == 0 && partialSets.Count == 0 && candidates.Count == 0)
        {
            Theme.EmptyState(FontAwesomeIcon.LayerGroup, "No sets found.", "Add gear to your dresser and scan again.");
            return;
        }

        main.DrawSetPickControls();
        using var list = ImRaii.Child("##setlist", Vector2.Zero);
        if (list)
        {
            DrawRegroupSection(candidates);
            DrawSetSection("Complete sets", "completesets", completeSets);
            DrawSetSection("Incomplete sets", "incompletesets", partialSets);
        }
    }

    // The sets the batch can turn into outfits, each with its tick. The two sections under
    // it are the plain lists they always were, outfits already made included.
    private void DrawRegroupSection(IReadOnlyList<SetCandidate> candidates)
    {
        if (candidates.Count == 0) return;
        if (!ImGui.CollapsingHeader($"Can be made into outfits ({candidates.Count})###regroup", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        MainWindow.TextDisabledWrapped(
            "Ticked sets become outfits, one dresser slot each. Every piece that goes in costs one glamour prism.");
        foreach (var candidate in candidates)
            DrawRegroupCandidate(candidate);
        ImGui.Spacing();
    }

    private void DrawRegroupCandidate(SetCandidate candidate)
    {
        using var wrap = MainWindow.RowWrap();
        var heldBy = main.KeptPieceOf(candidate);
        var kept = main.IsKept(candidate.SetItemId) || heldBy != 0;
        var picked = main.IsSetPicked(candidate.SetItemId);
        using (ImRaii.Disabled(main.BatchLocked || kept))
        {
            if (ImGui.Checkbox($"##set{candidate.SetItemId}", ref picked)) main.SetSetPicked(candidate.SetItemId, picked);
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(kept
                ? "On your keep list, or one of its pieces is. The set stays as it is."
                : "Ticked sets are stored as an outfit. Loose dresser pieces come out to your inventory first.");

        ImGui.SameLine();
        main.DrawSetIcon(candidate.SetItemId);
        ImGui.TextUnformatted(candidate.Name);
        main.TryOnSetOnRightClick(candidate.SetItemId);
        if (kept) MainWindow.DrawKeptMark();
        ImGui.SameLine();
        var summary = SummaryOf(candidate);
        if (candidate.DyedPieces > 0)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning))
                ImGui.TextUnformatted(summary);
        }
        else
        {
            MainWindow.TextDisabledWrapped(summary);
        }
        main.DrawKeepButton(candidate.SetItemId, $"set{candidate.SetItemId}", heldBy);
    }

    private static string SummaryOf(SetCandidate set) => Plugin.DescribeSet(set);

    private void DrawSetSection(string label, string sectionId, List<SetGroup> sets)
    {
        if (sets.Count == 0) return;
        var headerLabel = $"{label} ({sets.Count})###{sectionId}";
        if (!ImGui.CollapsingHeader(headerLabel, ImGuiTreeNodeFlags.DefaultOpen)) return;

        foreach (var g in sets)
        {
            using var row = Theme.Row();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(g.Name);
            main.TryOnSetOnRightClick(g.SeriesId);
            ImGui.SameLine();
            Theme.Tag($"{g.Pieces.Count} of {g.TotalPieces} pieces", g.Pieces.Count == g.TotalPieces ? Tone.Success : Tone.Neutral);
        }
    }
}
