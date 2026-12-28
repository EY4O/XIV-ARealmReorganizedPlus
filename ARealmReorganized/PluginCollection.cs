using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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

    // Writes the collection to a text file next to the plugin, and says where.
    public void ExportCollection(IReadOnlyList<CollectionOutfit> outfits)
    {
        try
        {
            var folder = Path.Combine(Service.PluginInterface.AssemblyLocation.DirectoryName ?? ".", "collection");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"collection-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            var text = CollectionExport.Text(
                outfits, Config.WishedOutfits, MainWindow.ResolveItemName,
                itemId => Sources.For(itemId).Select(source => $"{source.Kind}: {source.Text}").ToList(),
                DateTime.Now);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            Service.ChatGui.Print($"Collection saved ({outfits.Count} outfits): {path}", Name, null);
        }
        catch (Exception ex)
        {
            Service.ChatGui.PrintError($"The collection could not be saved: {ex.Message}", Name, null);
            Service.Log.Error(ex, "Collection export failed.");
        }
    }

    // The places are read from the bags, the dresser and the retainer lists, which costs
    // too much to do for every tooltip. So one reading serves for a short time.
    private static readonly TimeSpan OwnedPlacesLifetime = TimeSpan.FromSeconds(2);
    private Dictionary<uint, string>? ownedPlaces;
    private DateTime ownedPlacesReadAt = DateTime.MinValue;

    // Where the player stands with this item, for its tooltip. Game thread only.
    public OwnMark OwnMarkOf(uint itemId)
    {
        var armoireCanHold = Eligibility.IsEligible(itemId);
        if (!armoireCanHold && !SetActions.IsSetPiece(itemId)) return OwnMark.Nothing;

        var now = DateTime.UtcNow;
        if (ownedPlaces == null || now - ownedPlacesReadAt > OwnedPlacesLifetime)
        {
            ownedPlaces = OwnedPlaces();
            ownedPlacesReadAt = now;
        }
        return OwnMarks.Of(
            tracked: true, ArmoireKnown, armoireCanHold, armoireCanHold && Cabinet.IsAlreadyStored(itemId),
            ownedPlaces.GetValueOrDefault(itemId));
    }

    // Says in chat what the badges and the tooltip line have to work with, for when
    // they do not show. It reads only; nothing is sent to the game.
    private void ReportBadges()
    {
        var report = new List<string>();
        void Say(string text)
        {
            report.Add(text);
            Service.ChatGui.Print(text, Name, null);
        }

        var file = Service.PluginInterface.AssemblyLocation;
        var cache = Config.CachedCabinet;
        var carried = InventoryReader.ReadAll().Entries.Select(e => e.ItemId).Distinct().ToList();
        var states = carried.Select(CollectStateOf).ToList();

        Say($"Badge check. Build: {file.LastWriteTime:yyyy-MM-dd HH:mm:ss}, loaded from {file.DirectoryName}.");
        Say($"Settings: badges {(Config.ShowCollectBadges ? "on" : "off")}, tooltip line {(Config.ShowOwnedOnTooltips ? "on" : "off")}.");
        Say($"Armoire: {(Cabinet.IsLive ? "read from the game now" : "not read in this session")}, " +
            $"saved list {(cache.RefreshedAt == DateTime.MinValue ? "none" : $"of {cache.RefreshedAt.ToLocalTime():yyyy-MM-dd HH:mm} with {cache.StoredIds.Count} items")}. " +
            $"The armoire can hold {Eligibility.Count} items ({Highlighter.ArmoireIcons} icons).");
        Say($"Carried items: {carried.Count} different. Check mark for {states.Count(s => s == CollectState.Collected)}, " +
            $"dot for {states.Count(s => s == CollectState.NotCollected)}, no badge for {states.Count(s => s == CollectState.None)}.");
        Say($"Game windows: toolkit {Highlighter.ToolkitState}. Slots asked for a badge: {AddonHighlightListener.BadgesAsked}, " +
            $"badges made: {AddonHighlightListener.BadgesMade}, slots with no place for one: {AddonHighlightListener.SlotsWithoutGlow}." +
            (AddonHighlightListener.LastBadgeProblem.Length == 0 ? "" : $" Last problem: {AddonHighlightListener.LastBadgeProblem}"));
        Say($"Tooltips: lines added: {TooltipMarker.LinesAdded}." +
            (TooltipMarker.LastProblem.Length == 0 ? "" : $" Last problem: {TooltipMarker.LastProblem}"));

        // The dresser's loose items, and each game window as it was last drawn.
        var loose = Dresser.Snapshot().Where(i => !i.IsInOutfit).Select(i => i.ItemId).Distinct().Select(CollectStateOf).ToList();
        Say($"Loose dresser items: {loose.Count} different. Check mark for {loose.Count(s => s == CollectState.Collected)}, " +
            $"dot for {loose.Count(s => s == CollectState.NotCollected)}.");
        var windows = AddonHighlightListener.BadgesByWindow
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}: {pair.Value.Slots} slots, {pair.Value.Check} check marks, {pair.Value.Dot} dots")
            .ToList();
        Say(windows.Count == 0
            ? "No game window with item slots was drawn since the plugin was loaded."
            : "Windows as last drawn: " + string.Join("; ", windows) + ".");

        // A few carried items by name, so a badge on the screen can be compared with this.
        foreach (var itemId in carried.Where(id => CollectStateOf(id) != CollectState.None).Take(8))
            report.Add($"  {MainWindow.ResolveItemName(itemId)}: {CollectStateOf(itemId)}");

        try
        {
            Directory.CreateDirectory(LogFolder);
            var path = Path.Combine(LogFolder, $"arr-badges-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllLines(path, report, new UTF8Encoding(false));
            Service.ChatGui.Print($"Saved: {path}", Name, null);
        }
        catch (Exception ex)
        {
            Service.Log.Error(ex, "Badge report save failed.");
        }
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
