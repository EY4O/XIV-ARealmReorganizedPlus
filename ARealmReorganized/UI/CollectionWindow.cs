using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Logic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;

namespace ARealmReorganized.UI;

// Every outfit the armoire can hold in full, with what is collected marked and, for what
// is not, where the game's data says to get it. The player can mark the outfits to go
// after, see everything still to get for them in one list, write the collection to a
// file, and send what is owned but not stored to the batches.
public sealed class CollectionWindow : ThemedWindow
{
    private const int WishListFilter = 4;

    private static readonly string[] Filters =
        ["All outfits", "Not collected", "Owned, not stored yet", "Collected", "Wish list"];

    // A well-known database of the game's items. The link carries the item's number only.
    private const string DatabaseUrl = "https://garlandtools.org/db/#item/";

    private readonly Plugin plugin;
    private IReadOnlyList<CollectionOutfit> outfits = [];
    private IReadOnlySet<uint> ownedNotStored = new HashSet<uint>();
    private IReadOnlyList<ShoppingItem> shopping = [];
    private bool stale = true;
    private int filter;
    private string search = "";

    public CollectionWindow(Plugin plugin) : base("A Realm Reorganized+ Collection###ARRPlusCollection", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(640, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(520, 340),
            MaximumSize = new Vector2(1100, 1400),
        };
    }

    // The list is read again when the window opens, and after anything that moved items.
    public override void OnOpen() => stale = true;

    public void MarkStale() => stale = true;

    private HashSet<uint> Wished => plugin.Config.WishedOutfits;

    // Nothing may start while a run or a plan is going.
    private bool Busy => plugin.Runner.Running || plugin.Tidy != null;

    public override void Draw()
    {
        // Reading it walks the dresser, the bags and the game's sheets, so it is done
        // when asked for and not on every frame, and never under a run.
        if (stale && !plugin.Runner.Running)
        {
            outfits = plugin.BuildCollection();
            ownedNotStored = OutfitCollection.OwnedNotStored(outfits);
            shopping = OutfitCollection.ShoppingList(outfits, Wished);
            stale = false;
        }

        DrawHeader();
        DrawControls();

        using var tabs = ImRaii.TabBar("##collectionTabs");
        if (!tabs) return;

        using (var tab = ImRaii.TabItem("Outfits###collectionOutfits"))
        {
            if (tab) DrawOutfits();
        }
        using (var tab = ImRaii.TabItem($"Shopping list ({shopping.Count})###collectionShopping"))
        {
            if (tab) DrawShoppingList();
        }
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
                $"{ready} more {(ready == 1 ? "outfit is" : "outfits are")} owned in full, and not stored yet.");

        if (!plugin.Cabinet.IsFresh)
        {
            Theme.Callout(
                "The armoire was not read in this session, so the marks can be old. Click Scan in the main window, " +
                "near the armoire, then Refresh here.",
                Tone.Warning);
        }
    }

    private void DrawControls()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(190 * scale);
        ImGui.Combo("##collectionFilter", ref filter, Filters);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200 * scale);
        ImGui.InputTextWithHint("##collectionSearch", "Search an outfit or a piece", ref search, 64);

        ImGui.SameLine();
        using (ImRaii.Disabled(plugin.Runner.Running))
        {
            if (ImGui.Button("Refresh")) stale = true;
        }
        Tip("Read the armoire, the dresser, your bags and the retainer data again.");

        ImGui.SameLine();
        using (ImRaii.Disabled(outfits.Count == 0))
        {
            if (ImGui.Button("Export")) plugin.ExportCollection(outfits);
        }
        Tip("Write the collection to a text file in a \"collection\" folder beside the plugin's settings.");

        // What is owned but not in the armoire can be stored now, through a preview.
        var canStore = ownedNotStored.Count > 0 && !Busy;
        using (ImRaii.Disabled(!canStore))
        {
            if (Theme.PrimaryButton($"Store owned pieces ({ownedNotStored.Count})###collectionStore"))
                plugin.BatchPreview.Show(plugin.PreviewStoreOwned(ownedNotStored));
        }
        Tip(Busy ? "A run is active."
            : ownedNotStored.Count == 0 ? "No piece of a listed outfit is owned outside the armoire."
            : "Show a plan that moves these pieces into the armoire: from the dresser, from outfits in the dresser, and " +
              "from your bags.\nNothing moves until you press Start there, and nothing is discarded.");
        ImGui.Separator();
    }

    // ---------------------------------------------------------------- outfits

    private void DrawOutfits()
    {
        using var list = ImRaii.Child("##collectionList", Vector2.Zero);
        if (!list) return;

        var shown = outfits.Where(Matches).ToList();
        if (shown.Count == 0)
        {
            Theme.EmptyState(filter == WishListFilter ? FontAwesomeIcon.Star : FontAwesomeIcon.Search,
                outfits.Count == 0 ? "The game's data lists no outfit the armoire can hold in full."
                : filter == WishListFilter && Wished.Count == 0 ? "Tick the box of an outfit to put it on your wish list."
                : "No outfit matches the filter.");
            return;
        }

        foreach (var group in shown.GroupBy(o => o.Category))
            DrawCategory(group.Key, group.ToList());
    }

    private bool Matches(CollectionOutfit outfit)
    {
        var wanted = filter switch
        {
            1 => !outfit.Collected,
            2 => outfit.ReadyToStore,
            3 => outfit.Collected,
            WishListFilter => Wished.Contains(outfit.SetItemId),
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
        var open = ImGui.CollapsingHeader($"{title} ({done} / {all.Count})###collectionCategory{title}");
        Theme.HeaderProgress(all.Count == 0 ? 0f : (float)done / all.Count);
        if (!open) return;

        foreach (var outfit in shown)
            DrawOutfit(outfit);
        ImGui.Spacing();
    }

    private void DrawOutfit(CollectionOutfit outfit)
    {
        using var row = Theme.Row();
        DrawWish(outfit);
        ImGui.SameLine();

        using var node = ImRaii.TreeNode($"{outfit.Name}###collectionOutfit{outfit.SetItemId}");
        plugin.MainWindow.TryOnSetOnRightClick(outfit.SetItemId);

        ImGui.SameLine();
        var (status, tone) = outfit.Collected ? ("Collected", Tone.Success)
            : outfit.ReadyToStore ? ($"Owned, {outfit.InArmoire} of {outfit.Pieces.Count} in the armoire", Tone.Info)
            : ($"{outfit.InArmoire} of {outfit.Pieces.Count} in the armoire, {outfit.Missing} missing", Tone.Warning);
        Theme.Tag(status, tone);

        if (!node) return;
        foreach (var piece in outfit.Pieces)
            DrawPiece(piece);
    }

    // The tick that puts the outfit on the wish list. Saved at once.
    private void DrawWish(CollectionOutfit outfit)
    {
        var wished = Wished.Contains(outfit.SetItemId);
        if (ImGui.Checkbox($"##collectionWish{outfit.SetItemId}", ref wished))
        {
            if (wished) Wished.Add(outfit.SetItemId);
            else Wished.Remove(outfit.SetItemId);
            plugin.Config.Save();
            shopping = OutfitCollection.ShoppingList(outfits, Wished);
        }
        Tip("On your wish list. The Wish list filter and the Shopping list tab show the outfits you tick.");
    }

    private void DrawPiece(CollectionPiece piece)
    {
        plugin.MainWindow.DrawItemIcon(piece.ItemId);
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
        DrawDatabaseButton(piece.ItemId, "outfit");
        DrawSources(piece.ItemId);
    }

    // ---------------------------------------------------------------- shopping list

    // Every missing piece of the wished outfits, once each: all there is still to get.
    private void DrawShoppingList()
    {
        using var list = ImRaii.Child("##collectionShoppingList", Vector2.Zero);
        if (!list) return;

        if (Wished.Count == 0)
        {
            Theme.EmptyState(FontAwesomeIcon.Star, "Your wish list is empty.",
                "In the Outfits tab, tick the box of each outfit you want to collect.");
            return;
        }
        if (shopping.Count == 0)
        {
            Theme.EmptyState(FontAwesomeIcon.CheckCircle, "No piece is missing for the outfits on your wish list.");
            return;
        }

        MainWindow.TextDisabledWrapped(
            $"{shopping.Count} {(shopping.Count == 1 ? "piece is" : "pieces are")} missing for the outfits on your wish list.");
        ImGui.Spacing();

        foreach (var item in shopping)
        {
            using var row = Theme.Row();
            plugin.MainWindow.DrawItemIcon(item.ItemId);
            ImGui.TextUnformatted(plugin.MainWindow.ResolveItemName(item.ItemId));
            plugin.MainWindow.TryOnOnRightClick(item.ItemId);
            ImGui.SameLine();
            DrawDatabaseButton(item.ItemId, "shopping");
            ImGui.SameLine();
            MainWindow.TextDisabledWrapped($"for {string.Join(", ", item.Outfits)}");
            DrawSources(item.ItemId);
        }
    }

    // ---------------------------------------------------------------- shared

    private static void DrawDatabaseButton(uint itemId, string where)
    {
        if (ImGui.SmallButton($"Database###collectionLink{where}{itemId}")) Util.OpenLink($"{DatabaseUrl}{itemId}");
        Tip("Open this item's page in Garland Tools in your browser. The link holds only the item's number.");
    }

    // What the game's data says about getting the item, under its row.
    private void DrawSources(uint itemId)
    {
        using var indent = ImRaii.PushIndent();
        var sources = plugin.Sources.For(itemId);
        if (sources.Count == 0)
        {
            MainWindow.TextDisabledWrapped("The game's data does not say how to get this. Seasonal event and store items are like that.");
            return;
        }
        foreach (var source in sources)
            MainWindow.TextDisabledWrapped($"{source.Kind}: {source.Text}");
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(text);
    }
}
