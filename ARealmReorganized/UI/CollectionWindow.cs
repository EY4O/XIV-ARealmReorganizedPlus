using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Logic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;

namespace ARealmReorganized.UI;

// Every outfit the armoire can hold in full, with what is collected marked and, for what
// is not, where the game's data says to get it. It only shows; the batches in the main
// window do the moving.
public sealed class CollectionWindow : ThemedWindow
{
    private static readonly string[] Filters = ["All outfits", "Not collected", "Owned, not stored yet", "Collected"];

    // A well-known database of the game's items. The link carries the item's number only.
    private const string DatabaseUrl = "https://garlandtools.org/db/#item/";

    private readonly Plugin plugin;
    private IReadOnlyList<CollectionOutfit> outfits = [];
    private bool stale = true;
    private int filter;
    private string search = "";

    public CollectionWindow(Plugin plugin) : base("A Realm Reorganized+ Collection###ARRPlusCollection", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(620, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 320),
            MaximumSize = new Vector2(1100, 1400),
        };
    }

    // The list is read again when the window opens, and after anything that moved items.
    public override void OnOpen() => stale = true;

    public void MarkStale() => stale = true;

    public override void Draw()
    {
        // Reading it walks the dresser, the bags and the game's sheets, so it is done
        // when asked for and not on every frame, and never under a run.
        if (stale && !plugin.Runner.Running)
        {
            outfits = plugin.BuildCollection();
            stale = false;
        }

        DrawHeader();
        DrawControls();

        using var list = ImRaii.Child("##collectionList", Vector2.Zero);
        if (!list) return;

        var shown = outfits.Where(Matches).ToList();
        if (shown.Count == 0)
        {
            MainWindow.TextDisabledWrapped(outfits.Count == 0
                ? "The game's data lists no outfit the armoire can hold in full."
                : "No outfit matches the filter.");
            return;
        }

        foreach (var group in shown.GroupBy(o => o.Category))
            DrawCategory(group.Key, group.ToList());
    }

    private void DrawHeader()
    {
        var collected = outfits.Count(o => o.Collected);
        var ready = outfits.Count(o => o.ReadyToStore);

        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Theme.Accent, Theme.On))
            ImGui.ProgressBar(outfits.Count == 0 ? 0f : (float)collected / outfits.Count, new Vector2(-1, 0),
                $"{collected} of {outfits.Count} outfits in the armoire");

        if (ready > 0)
            MainWindow.TextDisabledWrapped(
                $"{ready} more {(ready == 1 ? "outfit is" : "outfits are")} owned in full. " +
                "The batches in the main window can store the pieces that are not in the armoire yet.");

        if (!plugin.Cabinet.IsFresh)
        {
            using (ImRaii.TextWrapPos(0f))
                ImGui.TextColored(Theme.Warning,
                    "The armoire was not read in this session, so the marks can be old. Click Scan in the main window, " +
                    "near the armoire, then Refresh here.");
        }
    }

    private void DrawControls()
    {
        ImGui.SetNextItemWidth(200 * ImGui.GetIO().FontGlobalScale);
        ImGui.Combo("##collectionFilter", ref filter, Filters);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220 * ImGui.GetIO().FontGlobalScale);
        ImGui.InputTextWithHint("##collectionSearch", "Search an outfit or a piece", ref search, 64);
        ImGui.SameLine();
        using (ImRaii.Disabled(plugin.Runner.Running))
        {
            if (ImGui.Button("Refresh")) stale = true;
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Read the armoire, the dresser, your bags and the retainer data again.");
        ImGui.Separator();
    }

    private bool Matches(CollectionOutfit outfit)
    {
        var wanted = filter switch
        {
            1 => !outfit.Collected,
            2 => outfit.ReadyToStore,
            3 => outfit.Collected,
            _ => true,
        };
        if (!wanted) return false;
        if (search.Length == 0) return true;
        return outfit.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
               || outfit.Pieces.Any(p => plugin.MainWindow.ResolveItemName(p.ItemId).Contains(search, StringComparison.OrdinalIgnoreCase));
    }

    // The armoire's own name for the group, and how much of the group is collected. The
    // count is of the whole group, whatever the filter shows of it.
    private void DrawCategory(string category, List<CollectionOutfit> shown)
    {
        var title = category.Length == 0 ? "Other" : category;
        var all = outfits.Where(o => o.Category == category).ToList();
        var done = all.Count(o => o.Collected);
        if (!ImGui.CollapsingHeader($"{title} ({done} / {all.Count})###collectionCategory{title}")) return;

        foreach (var outfit in shown)
            DrawOutfit(outfit);
        ImGui.Spacing();
    }

    private void DrawOutfit(CollectionOutfit outfit)
    {
        using var node = ImRaii.TreeNode($"{outfit.Name}###collectionOutfit{outfit.SetItemId}");
        plugin.MainWindow.TryOnSetOnRightClick(outfit.SetItemId);

        ImGui.SameLine();
        var (status, color) = outfit.Collected ? ("Collected", Theme.Success)
            : outfit.ReadyToStore ? ($"Owned, {outfit.InArmoire} of {outfit.Pieces.Count} in the armoire", Theme.Info)
            : ($"{outfit.InArmoire} of {outfit.Pieces.Count} in the armoire, {outfit.Missing} missing", Theme.Warning);
        ImGui.TextColored(color, status);

        if (!node) return;
        foreach (var piece in outfit.Pieces)
            DrawPiece(piece);
    }

    private void DrawPiece(CollectionPiece piece)
    {
        ImGui.TextUnformatted(plugin.MainWindow.ResolveItemName(piece.ItemId));
        plugin.MainWindow.TryOnOnRightClick(piece.ItemId);
        ImGui.SameLine();

        switch (piece.State)
        {
            case PieceState.InArmoire:
                ImGui.TextColored(Theme.Success, "in the armoire");
                return;
            case PieceState.OwnedElsewhere:
                using (ImRaii.TextWrapPos(0f))
                    ImGui.TextColored(Theme.Info, $"owned: in {piece.Where}");
                return;
        }

        ImGui.TextColored(Theme.Warning, "missing");
        ImGui.SameLine();
        if (ImGui.SmallButton($"Database###collectionLink{piece.ItemId}")) Util.OpenLink($"{DatabaseUrl}{piece.ItemId}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Open this item's page in Garland Tools in your browser. The link holds only the item's number.");

        using var indent = ImRaii.PushIndent();
        var sources = plugin.Sources.For(piece.ItemId);
        if (sources.Count == 0)
        {
            MainWindow.TextDisabledWrapped("The game's data does not say how to get this. Seasonal event and store items are like that.");
            return;
        }
        foreach (var source in sources)
            MainWindow.TextDisabledWrapped($"{source.Kind}: {source.Text}");
    }
}
