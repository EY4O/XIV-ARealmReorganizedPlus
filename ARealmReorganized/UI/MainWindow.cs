using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Automation.Engine;
using ARealmReorganized.Automation.Game;
using ARealmReorganized.Logic;
using ARealmReorganized.Models;
using ARealmReorganized.Services;
using ARealmReorganized.UI.Tabs;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility;

namespace ARealmReorganized.UI;

public sealed class MainWindow : ThemedWindow, IDisposable
{
    private readonly Plugin plugin;

    private IReadOnlyList<uint> storableCandidates = Array.Empty<uint>();
    private IReadOnlyList<SetGroup> setGroups = Array.Empty<SetGroup>();
    private IReadOnlyList<InventoryEntry> inventoryStorable = Array.Empty<InventoryEntry>();
    private IReadOnlyDictionary<InventorySource, IReadOnlyList<InventoryEntry>> inventoryBySource =
        new Dictionary<InventorySource, IReadOnlyList<InventoryEntry>>();
    private DuplicateDetection.Result duplicates = new()
    {
        MultipleCopies = [],
        ArmoireRedundant = [],
    };
    private readonly Dictionary<uint, string> itemNames = new();
    private readonly Dictionary<uint, uint> outfitByPiece = new();
    private bool saddlebagAvailable = true;

    // What the player's gear sets use, as of the last scan. Null when the game did not say.
    private IReadOnlySet<uint>? gearSetItems;
    private bool hasScanned;

    // The dresser copies offered for the duplicates batch, and the ticked ones by slot.
    private readonly Dictionary<ushort, RestoreCandidate> restoreCandidateBySlot = new();
    private readonly PickList<RestoreCandidate, ushort> restorePicks;

    // The carried copies of items the armoire already holds that can be discarded, by
    // item, the ticked ones by bag slot, and why the other items must stay.
    private readonly Dictionary<uint, List<DiscardCandidate>> discardCandidatesByItem = new();
    private IReadOnlyDictionary<uint, string> discardKept = new Dictionary<uint, string>();
    private readonly PickList<DiscardCandidate, int> discardPicks;

    // The carried copies offered for the armoire batch, and the ticked ones by bag slot.
    private readonly PickList<StoreCandidate, int> storePicks;

    // The dresser copies offered for the move to the armoire, by item, and the ticked slots.
    private readonly Dictionary<uint, RestoreCandidate> transferCandidateByItem = new();
    private readonly PickList<RestoreCandidate, ushort> transferPicks;

    // The outfits the armoire can replace, by outfit item, and the ticked ones by dresser slot.
    private readonly Dictionary<uint, OutfitCandidate> outfitCandidateBySet = new();
    private readonly PickList<OutfitCandidate, ushort> outfitPicks;

    // Which batch the open tab offers, for the footer drawn after it.
    private enum BatchKind { None, Transfer, Regroup, Duplicates, Store }

    // The sets that can be regrouped into outfits, and the ticked ones by set item id.
    private readonly PickList<SetCandidate, uint> setPicks;
    private BatchKind openBatch;
    private bool rescanRequested;

    // How many items the plan's next dresser run could take, and how stale that count is.
    private int nextCycleFit = -1;
    private int nextCycleFitAge;

    private readonly ArmoireTab armoireTab;
    private readonly CompressTab compressTab;
    private readonly DuplicatesTab duplicatesTab;
    private readonly InventoryTab inventoryTab;
    private readonly RetainersTab retainersTab;
    private readonly LogTab logTab;
    private readonly AboutTab aboutTab;

    public MainWindow(Plugin plugin) : base("A Realm Reorganized+##main")
    {
        this.plugin = plugin;
        Size = new Vector2(720, 560);
        SizeCondition = ImGuiCond.FirstUseEver;

        // Every list asks the keep list what is locked, so a kept item has no tick in any tab.
        var keep = plugin.Keep;
        restorePicks = new(c => c.SlotIndex, c => c.SelectedByDefault, c => KeepRules.Locks(keep, c));
        discardPicks = new(c => c.Item.Key, c => c.SelectedByDefault, c => KeepRules.Locks(keep, c));
        storePicks = new(c => c.Item.Key, c => c.SelectedByDefault, c => KeepRules.Locks(keep, c));
        // Nothing a gear set uses leaves the dresser for the armoire either.
        transferPicks = new(c => c.SlotIndex, c => c.SelectedByDefault,
            c => KeepRules.Locks(keep, c) || KeepRules.UsedByGearSet(gearSetItems, c.ItemId));
        outfitPicks = new(c => c.DresserSlot, c => c.SelectedByDefault,
            c => KeepRules.Locks(keep, c) || KeepRules.UsedByGearSet(gearSetItems, c));
        setPicks = new(c => c.SetItemId, c => c.SelectedByDefault, c => KeepRules.Locks(keep, c));

        armoireTab = new ArmoireTab(this);
        compressTab = new CompressTab(this);
        duplicatesTab = new DuplicatesTab(this);
        inventoryTab = new InventoryTab(this);
        retainersTab = new RetainersTab(plugin, this);
        logTab = new LogTab(plugin);
        aboutTab = new AboutTab(plugin);
    }

    public void Dispose() { }

    // After an update, the first opening of this window also says what changed.
    public override void OnOpen() => plugin.ShowWhatsNewIfDue();

    // --- scan-state read-only views (consumed by tabs) ---
    internal IReadOnlyList<uint> StorableCandidates => storableCandidates;
    internal IReadOnlyList<SetGroup> SetGroups => setGroups;
    internal IReadOnlyList<InventoryEntry> InventoryStorable => inventoryStorable;
    internal IReadOnlyDictionary<InventorySource, IReadOnlyList<InventoryEntry>> InventoryBySource => inventoryBySource;
    internal DuplicateDetection.Result Duplicates => duplicates;
    internal bool SaddlebagAvailable => saddlebagAvailable;

    // Ticks are frozen while a run is working from them.
    internal bool BatchLocked => plugin.Runner.Running || plugin.Tidy != null;

    internal RestoreCandidate? RestoreCandidateAt(ushort slot) => restoreCandidateBySlot.GetValueOrDefault(slot);
    internal bool IsRestorePicked(ushort slot) => restorePicks.IsPicked(slot);

    internal void SetRestorePicked(ushort slot, bool picked) => restorePicks.Set(slot, picked);

    internal IReadOnlyList<DiscardCandidate> DiscardCandidatesFor(uint itemId) =>
        discardCandidatesByItem.TryGetValue(itemId, out var copies) ? copies : Array.Empty<DiscardCandidate>();

    // Why the carried copies of this item cannot be discarded, or null.
    internal string? DiscardKeptReason(uint itemId) => discardKept.GetValueOrDefault(itemId);
    internal bool IsDiscardPicked(int key) => discardPicks.IsPicked(key);

    internal void SetDiscardPicked(int key, bool picked) => discardPicks.Set(key, picked);

    internal RestoreCandidate? TransferCandidateFor(uint itemId) => transferCandidateByItem.GetValueOrDefault(itemId);
    internal bool IsTransferPicked(ushort slot) => transferPicks.IsPicked(slot);

    internal void SetTransferPicked(ushort slot, bool picked) => transferPicks.Set(slot, picked);

    internal IReadOnlyList<OutfitCandidate> OutfitCandidates => outfitPicks.Candidates;
    internal OutfitCandidate? OutfitCandidateFor(uint outfitItemId) => outfitCandidateBySet.GetValueOrDefault(outfitItemId);
    internal bool IsOutfitPicked(ushort slot) => outfitPicks.IsPicked(slot);

    internal void SetOutfitPicked(ushort slot, bool picked) => outfitPicks.Set(slot, picked);

    // What the dresser to armoire batch would take as things stand: the ticked loose
    // copies, then the pieces of the ticked outfits, outfit by outfit.
    private List<RestoreCandidate> TransferSelection()
    {
        var picks = transferPicks.Picked;
        foreach (var outfit in outfitPicks.Picked)
            picks.AddRange(OutfitToArmoirePlan.Pieces(outfit));
        return picks;
    }

    private int TransferSelectionCount =>
        transferPicks.Count + outfitPicks.Picked.Sum(o => o.Pieces.Count);

    // --- the two numbers on a tab: what its batch can move, of what the tab lists ---

    // Every piece the tab lists: what the armoire can still take, and the spare pieces of
    // the outfits it can replace.
    internal int TransferListed => storableCandidates.Count + outfitPicks.Candidates.Sum(o => o.Spare);

    internal int TransferMovable =>
        Math.Min(TransferListed, transferPicks.Open.Count + outfitPicks.Open.Sum(o => o.Pieces.Count));

    internal int SetsListed => Math.Max(setGroups.Count, setPicks.Candidates.Count);
    internal int SetsMovable => setPicks.Open.Count;

    internal int DuplicatesListed => duplicates.MultipleCopies.Count + duplicates.ArmoireRedundant.Count;

    // Items with at least one copy that has a tick, to take out or to discard.
    internal int DuplicatesMovable => Math.Min(
        DuplicatesListed,
        restorePicks.Open.Select(c => c.ItemId).Concat(discardPicks.Open.Select(c => c.Item.ItemId)).Distinct().Count());

    internal int StoreListed => Math.Max(inventoryStorable.Count, storePicks.Candidates.Count);
    internal int StoreMovable => storePicks.Open.Count;

    internal IReadOnlyList<SetCandidate> SetCandidates => setPicks.Candidates;
    internal bool IsSetPicked(uint setItemId) => setPicks.IsPicked(setItemId);

    internal void SetSetPicked(uint setItemId, bool picked) => setPicks.Set(setItemId, picked);

    internal IReadOnlyList<StoreCandidate> StoreCandidates => storePicks.Candidates;
    internal bool IsStorePicked(int key) => storePicks.IsPicked(key);

    internal void SetStorePicked(int key, bool picked) => storePicks.Set(key, picked);

    // --- ticking a whole list at once (drawn by the tabs above their lists) ---

    // The Dresser to Armoire tab has two kinds of tick, loose copies and whole outfits,
    // and these buttons set both.
    internal void DrawTransferPickControls() => DrawPickControls(
        "transfer", transferPicks.Count + outfitPicks.Count, transferPicks.Open.Count + outfitPicks.Open.Count,
        all: () =>
        {
            transferPicks.All();
            outfitPicks.All();
        },
        none: () =>
        {
            transferPicks.None();
            outfitPicks.None();
        },
        defaults: () =>
        {
            transferPicks.Defaults();
            outfitPicks.Defaults();
        });

    // The Duplicates tab has two kinds of tick, dresser copies to take out and carried
    // copies to discard, and these buttons set both.
    internal void DrawRestorePickControls() => DrawPickControls(
        "restore", restorePicks.Count + discardPicks.Count, restorePicks.Open.Count + discardPicks.Open.Count,
        all: () =>
        {
            restorePicks.All();
            discardPicks.All();
        },
        none: () =>
        {
            restorePicks.None();
            discardPicks.None();
        },
        defaults: () =>
        {
            restorePicks.Defaults();
            discardPicks.Defaults();
        });

    internal void DrawSetPickControls() => DrawPickControls(
        "sets", setPicks.Count, setPicks.Open.Count, setPicks.All, setPicks.None, setPicks.Defaults);

    internal void DrawStorePickControls() => DrawPickControls(
        "store", storePicks.Count, storePicks.Open.Count, storePicks.All, storePicks.None, storePicks.Defaults);

    // Check all takes everything, notes or not; Defaults goes back to what the scan
    // ticked, which is only what is safe to move. The count on the right is what the
    // batch would take as things stand.
    private void DrawPickControls(string id, int picked, int total, Action all, Action none, Action defaults)
    {
        if (total == 0) return;

        using (ImRaii.Disabled(BatchLocked))
        {
            if (ImGui.Button($"Check all##{id}")) all();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(
                    "Tick every item in this tab, also the ones with a note. Read the notes before you start.\n" +
                    "Items on your keep list get no tick.");
            ImGui.SameLine();
            if (ImGui.Button($"Uncheck all##{id}")) none();
            ImGui.SameLine();
            if (ImGui.Button($"Defaults##{id}")) defaults();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Go back to the selection the scan made: only the items that are safe to move.");
        }

        var count = $"{picked} of {total} selected";
        ImGui.SameLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - ImGui.CalcTextSize(count).X));
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(count);
    }

    // Asks for a fresh scan the next time the window draws with no run active. Only
    // refreshes lists that are already on screen; it never does the first scan itself.
    public void RequestScan() => rescanRequested = hasScanned;

    // Scans the next time the window draws with no run active, the first scan included.
    public void ScanWhenIdle() => rescanRequested = true;

    // Drops everything the last scan found, for when another character is logged in.
    internal void ForgetScan()
    {
        rescanRequested = false;
        hasScanned = false;
        nextCycleFit = -1;
        storableCandidates = Array.Empty<uint>();
        setGroups = Array.Empty<SetGroup>();
        inventoryStorable = Array.Empty<InventoryEntry>();
        inventoryBySource = new Dictionary<InventorySource, IReadOnlyList<InventoryEntry>>();
        duplicates = new() { MultipleCopies = [], ArmoireRedundant = [] };
        saddlebagAvailable = true;
        outfitByPiece.Clear();
        restoreCandidateBySlot.Clear();
        discardCandidatesByItem.Clear();
        discardKept = new Dictionary<uint, string>();
        transferCandidateByItem.Clear();
        outfitCandidateBySet.Clear();
        restorePicks.Load([]);
        discardPicks.Load([]);
        storePicks.Load([]);
        transferPicks.Load([]);
        outfitPicks.Load([]);
        setPicks.Load([]);
        plugin.Highlighter.SetHighlightSets(new HashSet<uint>(), new HashSet<uint>(), new HashSet<uint>());
    }

    // Scans at once. For the tidy plan, which needs the lists of this very moment
    // between two of its stages. Game thread only, with no run active.
    internal void ScanNow() => RunScan();

    // The lists of the last scan that a plan may take from, ticked or not: everything but
    // what the keep list locks.
    internal IReadOnlyList<RestoreCandidate> TransferCandidates => transferPicks.Open;
    internal IReadOnlyList<RestoreCandidate> RestoreCandidates => restorePicks.Open;
    internal IReadOnlyList<DiscardCandidate> DiscardCandidates => discardPicks.Open;
    internal IReadOnlyList<OutfitCandidate> OpenOutfitCandidates => outfitPicks.Open;
    internal IReadOnlyList<StoreCandidate> OpenStoreCandidates => storePicks.Open;
    internal IReadOnlyList<SetCandidate> OpenSetCandidates => setPicks.Open;

    // ---------------------------------------------------------------- the keep list

    // The lock buttons are frozen while a run, a plan or a dresser to armoire move works
    // from a list that was approved with the locks of that moment.
    internal bool KeepFrozen => BatchLocked || plugin.TransferPlan != null || plugin.PendingArmoireCount > 0;

    internal bool IsKept(uint itemId) => plugin.Keep.Holds(itemId);

    // Why this dresser copy or outfit cannot go to the armoire although it could hold it.
    internal bool IsUsedByGearSet(uint itemId) => KeepRules.UsedByGearSet(gearSetItems, itemId);
    internal bool IsUsedByGearSet(OutfitCandidate outfit) => KeepRules.UsedByGearSet(gearSetItems, outfit);

    // The kept piece that locks this outfit or set, or 0.
    internal uint KeptPieceOf(OutfitCandidate outfit) => KeepRules.KeptPiece(plugin.Keep, outfit);
    internal uint KeptPieceOf(SetCandidate set) => KeepRules.KeptPiece(plugin.Keep, set);

    // Call after the keep list changed, from here or from the settings window.
    internal void KeepChanged()
    {
        restorePicks.Relock();
        discardPicks.Relock();
        storePicks.Relock();
        transferPicks.Relock();
        outfitPicks.Relock();
        setPicks.Relock();
        plugin.Config.Save();
    }

    private static float KeepButtonWidth => ImGui.GetFrameHeight();

    // Call at the start of a row that ends with a lock button: the row's text then wraps
    // before the button, not under it.
    internal static IDisposable RowWrap() =>
        Theme.Row(ImGui.GetWindowContentRegionMax().X - KeepButtonWidth - ImGui.GetStyle().ItemSpacing.X);

    // The mark after the name of a kept item.
    internal static void DrawKeptMark()
    {
        ImGui.SameLine();
        Theme.Tag("Kept by you", Tone.Info);
    }

    // The mark of something in the dresser that a gear set uses.
    internal static void DrawGearSetMark()
    {
        ImGui.SameLine();
        Theme.Tag("Gear set", Tone.Info,
            "A gear set uses this, so it stays in the dresser. The armoire could not give it back to the set.");
    }

    // What a carried copy would lose, after its name: one word for each thing, and the
    // full note under the mouse. Without the theme the note itself, as text.
    internal static void DrawCopyTags(CarriedItem item, string note, bool ambiguous = false)
    {
        if (note.Length == 0) return;
        if (!Theme.On)
        {
            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Warning)) ImGui.TextWrapped(note);
            return;
        }

        void Tag(bool shown, string text)
        {
            if (!shown) return;
            ImGui.SameLine();
            Theme.Tag(text, Tone.Warning, note);
        }

        Tag(item.MateriaCount > 0, item.MateriaCount == 1 ? "1 materia" : $"{item.MateriaCount} materia");
        Tag(item.InGearSet, "Gear set");
        Tag(item.IsDyed, "Dyed");
        Tag(item.HasGlamour, "Glamour");
        Tag(ambiguous, "Better copy beside it");
    }

    // The lock button at the end of a row. A click puts the item on the keep list or takes
    // it off. heldBy names the kept piece that locks a whole outfit or set; such a row
    // shows a closed lock that does nothing, since the lock is on that piece.
    internal void DrawKeepButton(uint itemId, string rowId, uint heldBy = 0)
    {
        var kept = IsKept(itemId);
        var closed = kept || heldBy != 0;

        ImGui.SameLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - KeepButtonWidth));
        using (ImRaii.Disabled(KeepFrozen || (heldBy != 0 && !kept)))
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
        using (ImRaii.PushColor(ImGuiCol.Text, closed ? Theme.Info : Theme.Muted))
        {
            if (ImGuiComponents.IconButton($"keep{rowId}", closed ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen))
            {
                plugin.Keep.Toggle(itemId);
                KeepChanged();
            }
        }
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return;
        ImGui.SetTooltip(
            KeepFrozen ? "The keep list is locked while a run or a plan is active."
            : kept ? "On your keep list: no batch moves or discards it. Click to take it off the list."
            : heldBy != 0 ? $"Locked, because {ResolveItemName(heldBy)} is on your keep list."
            : "Keep this: no batch and no plan moves or discards it.");
    }

    // The outfit a dresser piece is folded into, 0 when it sits loose.
    internal uint OutfitOf(uint itemId) => outfitByPiece.GetValueOrDefault(itemId);

    public override void Draw()
    {
        if (rescanRequested && !plugin.Runner.Running)
        {
            rescanRequested = false;
            RunScan();
        }

        DrawStatusBar();
        ImGui.Separator();
        DrawRunProgress();
        DrawTidyStatus();
        DrawTransferGuide();

        var footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var body = ImRaii.Child("##body", new Vector2(0, -footerHeight)))
        {
            if (body) DrawBody();
        }

        DrawFooter();
    }

    private void DrawBody()
    {
        openBatch = BatchKind.None;
        if (hasScanned) DrawHighlightLegend();
        var tabRow = ImGui.GetCursorPos();
        using (var tabs = ImRaii.TabBar("##arrtabs"))
        {
            if (tabs) DrawTabs();
        }
        DrawSupport(tabRow);
    }

    private const string KoFiUrl = "https://ko-fi.com/looneth";

    // Ko-fi's own blue.
    private const uint KoFiColour = 0x29ABE0;

    // The support button's width, measured when drawn, and where the last tab ends on screen.
    private float supportWidth;
    private float tabsRight;

    // The support button at the right end of the tab row. It is drawn after the tabs, over
    // the empty end of their row, and its width is measured once drawn, so it sits flush
    // from the next frame. In a window too narrow for the tabs and the button, the tabs win.
    private void DrawSupport(Vector2 tabRow)
    {
        var x = Math.Max(tabRow.X, ImGui.GetWindowContentRegionMax().X - supportWidth);
        if (supportWidth > 0 && ImGui.GetWindowPos().X + x < tabsRight + ImGui.GetStyle().ItemSpacing.X) return;

        var after = ImGui.GetCursorPos();
        ImGui.SetCursorPos(new Vector2(x, tabRow.Y));
        if (Theme.BrandButton(FontAwesomeIcon.MugHot, "Ko-fi", KoFiColour)) Util.OpenLink(KoFiUrl);
        supportWidth = ImGui.GetItemRectSize().X;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"If you're enjoying {Plugin.Name}, please consider donating.\n\n{KoFiUrl}");
        ImGui.SetCursorPos(after);
    }

    private void DrawTabs()
    {
        DrawResultTab(armoireTab.TabLabel, () =>
        {
            openBatch = BatchKind.Transfer;
            armoireTab.Draw();
        }, CountsTip(TransferMovable, TransferListed, "pieces",
            "A piece inside an outfit that the armoire cannot replace is listed, but it stays in its outfit."));
        DrawResultTab(compressTab.TabLabel, () =>
        {
            openBatch = BatchKind.Regroup;
            compressTab.Draw();
        }, CountsTip(SetsMovable, SetsListed, "sets",
            "A set that is an outfit already, with nothing loose to add, is listed, but there is nothing to do for it."));
        DrawResultTab(duplicatesTab.TabLabel, () =>
        {
            openBatch = BatchKind.Duplicates;
            duplicatesTab.Draw();
        }, CountsTip(DuplicatesMovable, DuplicatesListed, "items",
            "An item whose copies are inside an outfit, on a retainer or in the saddlebag is listed, but it has no tick."));
        DrawResultTab(inventoryTab.TabLabel, () =>
        {
            openBatch = BatchKind.Store;
            inventoryTab.Draw();
        }, CountsTip(StoreMovable, StoreListed, "items",
            "An item in the saddlebag is listed, but the armoire cannot take it from there."));
        DrawResultTab(retainersTab.TabLabel, retainersTab.Draw);
        DrawTab(logTab.TabLabel, logTab.Draw);
        DrawTab(aboutTab.TabLabel, aboutTab.Draw);
    }

    // What the two numbers on a tab mean.
    private string? CountsTip(int movable, int listed, string what, string why) =>
        hasScanned ? $"{movable} {what} that a batch can move, of {listed} listed.\n{why}" : null;

    // A tab that lists scan results, so it has nothing to show until there has been a scan.
    private void DrawResultTab(string label, Action draw, string? tooltip = null)
    {
        using var tab = ImRaii.TabItem(label);
        if (tooltip != null && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        if (!tab) return;
        if (hasScanned) draw();
        else Theme.EmptyState(FontAwesomeIcon.Search, "Nothing scanned yet.", "Press Scan to list what can be tidied up.");
    }

    private void DrawTab(string label, Action draw)
    {
        using var tab = ImRaii.TabItem(label);
        tabsRight = ImGui.GetItemRectMax().X;
        if (tab) draw();
    }

    // The actions sit centred under the lists: Scan, and beside it the batch of the open
    // tab when that tab has one. The accent marks the next thing to press: Scan until
    // there is something ticked, then the batch.
    private void DrawFooter()
    {
        ImGui.Separator();
        var style = ImGui.GetStyle();
        // A tidy plan between two of its stages counts as a run: nothing else starts.
        var running = plugin.Runner.Running || plugin.Tidy != null;
        var picks = openBatch switch
        {
            BatchKind.Transfer => TransferSelectionCount,
            BatchKind.Regroup => setPicks.Count,
            BatchKind.Duplicates => restorePicks.Count,
            BatchKind.Store => storePicks.Count,
            _ => 0,
        };
        var showBatch = hasScanned && openBatch != BatchKind.None;
        // While a dresser-to-armoire plan is under way, its guide starts the runs.
        var planActive = openBatch == BatchKind.Transfer && (plugin.TransferPlan != null || plugin.PendingArmoireCount > 0);
        var batchReady = showBatch && picks > 0 && !running && !planActive;

        var scanSize = new Vector2(120 * ImGuiHelpers.GlobalScale, 0);
        var batchLabel = $"Preview batch ({picks})";
        var batchSize = new Vector2(
            Math.Max(170 * ImGuiHelpers.GlobalScale, ImGui.CalcTextSize(batchLabel).X + style.FramePadding.X * 2), 0);
        // Ticked items with materia can have it retrieved first, as a batch of its own.
        var materiaPicks = openBatch == BatchKind.Store && hasScanned
            ? storePicks.Picked.Where(c => c.Item.MateriaCount > 0).ToList()
            : [];
        var materiaLabel = $"Retrieve materia ({materiaPicks.Count})";
        var materiaSize = new Vector2(
            Math.Max(170 * ImGuiHelpers.GlobalScale, ImGui.CalcTextSize(materiaLabel).X + style.FramePadding.X * 2), 0);
        var showMateria = materiaPicks.Count > 0;
        // Ticked carried copies of items the armoire holds can be discarded, as a batch of its own.
        var discardList = openBatch == BatchKind.Duplicates && hasScanned
            ? discardPicks.Picked
            : [];
        var discardLabel = $"Discard copies ({discardList.Count})";
        var discardSize = new Vector2(
            Math.Max(170 * ImGuiHelpers.GlobalScale, ImGui.CalcTextSize(discardLabel).X + style.FramePadding.X * 2), 0);
        var showDiscard = discardList.Count > 0;

        // Every batch in one plan, once there are lists to work from.
        var tidySize = new Vector2(120 * ImGuiHelpers.GlobalScale, 0);
        var showTidy = hasScanned;

        var width = scanSize.X + (showTidy ? style.ItemSpacing.X + tidySize.X : 0)
                    + (showBatch ? style.ItemSpacing.X + batchSize.X : 0)
                    + (showMateria ? style.ItemSpacing.X + materiaSize.X : 0)
                    + (showDiscard ? style.ItemSpacing.X + discardSize.X : 0);
        ImGui.SetCursorPosX(Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2) + ImGui.GetCursorPosX());

        // A scan mid-run would redraw the lists a batch is working from.
        using (ImRaii.Disabled(running))
        {
            // With old dresser or armoire data, a short run reads it first and the scan follows.
            if ((batchReady ? ImGui.Button("Scan", scanSize) : Theme.PrimaryButton("Scan", scanSize))
                && !plugin.StartFreshScan())
                RunScan();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(running
                ? "Scan is locked while a run is active."
                : "Read the dresser, armoire, bags and retainer data, and list what can be tidied up." +
                  (plugin.OpensWindows
                      ? "\nIf the game has not loaded the dresser or the armoire in this session, the plugin opens it once to read it."
                      : ""));

        if (showTidy)
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(running))
            {
                if (ImGui.Button("Tidy all###tidyAll", tidySize)) plugin.BatchPreview.Show(plugin.PreviewTidy());
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(running
                    ? "A run is active."
                    : "Show one plan for every tab: dresser to armoire, materia, bags to armoire, duplicates out, " +
                      "discard copies, sets into outfits.\nNothing moves until you press Start there, and nothing is " +
                      "discarded without a second approval.");
        }

        if (!showBatch) return;
        ImGui.SameLine();
        using (ImRaii.Disabled(!batchReady))
        {
            if (Theme.PrimaryButton($"{batchLabel}###previewBatch", batchSize))
                plugin.BatchPreview.Show(BuildPreview());
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(running ? "A run is active."
                : planActive ? "A dresser to armoire plan is under way. Use the guide above, or end the plan there."
                : picks > 0 ? "Show the list of moves. Nothing moves until you press Start there."
                : openBatch == BatchKind.Store ? "Tick the items to store first."
                : openBatch == BatchKind.Regroup ? "Tick the sets to regroup first."
                : "Tick the dresser copies to take out first.");

        if (showMateria)
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(running))
            {
                if (ImGui.Button($"{materiaLabel}###retrieveMateria", materiaSize))
                    plugin.BatchPreview.Show(plugin.PreviewMateriaRetrieve(materiaPicks));
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(running ? "A run is active."
                    : "Try to retrieve the materia from the ticked items before you store them. " +
                      "The game can fail a retrieval, and a failure destroys that materia.");
        }

        if (showDiscard)
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(running))
            {
                if (Theme.DangerButton($"{discardLabel}###discardCopies", discardSize))
                    plugin.BatchPreview.Show(plugin.PreviewArmoireDiscard(discardList));
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(running ? "A run is active."
                    : "Show the list of carried copies to discard. The armoire keeps its own copy of each item. " +
                      "Nothing is discarded until you press Discard there, and a discard is permanent.");
        }
    }

    private BatchPreview BuildPreview() => openBatch switch
    {
        BatchKind.Transfer => plugin.PreviewDresserToArmoire(TransferSelection()),
        BatchKind.Regroup => plugin.PreviewSetRegroup(setPicks.Picked),
        BatchKind.Duplicates => plugin.PreviewDuplicateRestore(
            restorePicks.Picked),
        _ => plugin.PreviewArmoireStore(storePicks.Picked),
    };

    // Where a tidy plan is, shown under the status bar for as long as it is under way,
    // with the one button that ends it.
    private void DrawTidyStatus()
    {
        if (plugin.Tidy is not { } plan) return;

        Theme.Section(plan.Current is { } stage
            ? $"{plan.Name} - stage {plan.Number} of {plan.Count}: {TidyPlan.StageName(stage)}"
            : plan.Name);
        Theme.StageBar(plan.Number, plan.Count);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(plugin.TidyAwaitsApproval
            ? "Waiting for your approval of the discard list. Cancel there skips that stage."
            : "The stages run one after the other. STOP halts at once.");
        ImGui.SameLine();
        if (ImGui.Button("End plan###endTidy")) plugin.EndTidy("You ended it.");
        Tip("End the plan after the run that is going now. Nothing is undone, and no further stage starts.");
        ImGui.Separator();
    }

    // How far the run is, under the status bar, for as long as it goes.
    private void DrawRunProgress()
    {
        var runner = plugin.Runner;
        if (!runner.Running) return;

        if (runner.TotalItems > 0)
        {
            var left = runner.TimeLeft is { } time ? $", {RunProgress.TimeLeft(time)}" : "";
            using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Theme.Accent, Theme.On))
                ImGui.ProgressBar(
                    (float)runner.CompletedItems / runner.TotalItems, new Vector2(-1, 0),
                    $"{runner.CompletedItems} of {runner.TotalItems}{left}");
        }
        TextDisabledWrapped(runner.Status);
        ImGui.Separator();
    }

    // The guide for a dresser-to-armoire move, shown under the status bar while there is
    // something to do next: store what is in the bags, or take the next lot out of the
    // dresser. It says where to go and has the one button that starts that run. It stays
    // up until the approved list is done or the player ends the plan.
    private void DrawTransferGuide()
    {
        var waiting = plugin.PendingArmoireCount;
        var plan = plugin.TransferPlan;
        var left = plan?.Remaining.Count ?? 0;

        // A tidy plan moves on by itself; its own line says where it is.
        if (plugin.Tidy != null) return;
        if (plugin.Runner.Running || (waiting == 0 && left == 0)) return;

        Theme.Section(plan == null ? "Dresser to armoire" : $"Dresser to armoire - cycle {plan.Cycle + (waiting == 0 ? 1 : 0)}");
        if (plan != null)
        {
            var stored = plan.Stored(waiting);
            using (ImRaii.PushColor(ImGuiCol.PlotHistogram, Theme.Accent, Theme.On))
                ImGui.ProgressBar(plan.Total == 0 ? 0f : (float)stored / plan.Total, new Vector2(-1, 0),
                    $"{stored} of {plan.Total} in the armoire");
        }

        if (waiting > 0) DrawArmoireStage(waiting, left);
        else DrawNextCycle(left);
        ImGui.Separator();
    }

    private void DrawArmoireStage(int waiting, int left)
    {
        ImGui.TextWrapped(
            $"{waiting} {(waiting == 1 ? "item is" : "items are")} in your bags, ready for the armoire. " +
            (plugin.OpensWindows
                ? "Stand near the armoire. The plugin opens it."
                : "Close the Glamour Dresser, open the armoire and select \"Store an item.\"") +
            (left == 0 ? "" : $" {left} more {(left == 1 ? "is" : "are")} left in the dresser for the next cycle."));
        ImGui.Spacing();

        var blocker = plugin.ArmoireStageBlocker;
        DrawGuideButtons(
            $"Store {waiting} {(waiting == 1 ? "item" : "items")}###armoireStage", blocker != null, plugin.StartArmoireStage,
            blocker ?? "Store these items in the armoire now. For each one the plugin reads the game's " +
            "confirmation and presses Yes only when it names that item.");
    }

    private void DrawNextCycle(int left)
    {
        // Counting what fits walks every bag slot, so it is not done on every frame.
        if (++nextCycleFitAge >= 30 || nextCycleFit < 0)
        {
            nextCycleFit = plugin.NextCycleFit();
            nextCycleFitAge = 0;
        }
        var fit = Math.Min(nextCycleFit, left);

        ImGui.TextWrapped(
            $"{left} {(left == 1 ? "item is" : "items are")} left in the dresser. " +
            (plugin.OpensWindows
                ? "Stand near the Glamour Dresser. The plugin opens it."
                : "Close the armoire and open the Glamour Dresser."));
        ImGui.Spacing();

        var blocker = plugin.NextCycleBlocker ?? (fit == 0 ? "There is no room in your bags for the next item." : null);
        DrawGuideButtons(
            $"Take out the next {fit} {(fit == 1 ? "item" : "items")}###nextCycle", blocker != null, plugin.StartNextCycle,
            blocker ?? "Take the next items out of the dresser. They are the ones you approved when the plan began.");
    }

    // The run button, centred, with End plan beside it.
    private void DrawGuideButtons(string label, bool locked, Func<bool> start, string tooltip)
    {
        var style = ImGui.GetStyle();
        var shown = label.Split("###")[0];
        var startSize = new Vector2(
            Math.Max(200 * ImGuiHelpers.GlobalScale, ImGui.CalcTextSize(shown).X + style.FramePadding.X * 2), 0);
        var endSize = new Vector2(120 * ImGuiHelpers.GlobalScale, 0);
        var width = startSize.X + style.ItemSpacing.X + endSize.X;
        ImGui.SetCursorPosX(Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2) + ImGui.GetCursorPosX());

        using (ImRaii.Disabled(locked))
        {
            if (Theme.PrimaryButton(label, startSize)) start();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tooltip);

        ImGui.SameLine();
        if (ImGui.Button("End plan###endPlan", endSize)) plugin.EndTransferPlan();
        Tip("Stop here. Items in your bags stay there, and in the Inventory tab. Items in the dresser stay in the dresser.");
    }

    private void DrawStatusBar()
    {
        var dresserCache = plugin.Caches.Dresser;
        var cabinetCache = plugin.Caches.Cabinet;

        // Counted by slot so it matches the dresser's own counter; the pieces inside an
        // outfit share its slot.
        var dresserSlotsUsed = dresserCache.Slots.Select(s => s.Slot).Distinct().Count();

        ImGui.AlignTextToFramePadding();
        DrawCacheCount(
            "Dresser", dresserSlotsUsed, DresserSlots, "slots in use", plugin.Dresser.IsLive, dresserCache.RefreshedAt,
            "Open the Glamour Dresser to load it.");
        Divider();
        DrawCacheCount(
            "Armoire", cabinetCache.StoredIds.Count, 0, "items stored", plugin.Cabinet.IsLive, cabinetCache.RefreshedAt,
            "Open the Armoire to load it.");
        Divider();

        if (!Theme.On)
        {
            ImGui.TextUnformatted("Status:");
            ImGui.SameLine();
        }
        // Room is kept for the longest status so STOP never moves while the text changes.
        var pillStart = ImGui.GetCursorPosX();
        var (status, tone, detail) = RunStatus();
        Theme.Pill(status, tone);
        Tip(detail);
        ImGui.SameLine(pillStart + Theme.PillWidth(WidestStatus) + ImGui.GetStyle().ItemSpacing.X);

        if (plugin.Halt.IsHalted)
        {
            if (ImGuiComponents.IconButton("headerResume", FontAwesomeIcon.Undo)) plugin.Resume();
            Tip("Resume: clear the halt. Look at the game and close leftover windows first.");
        }
        else
        {
            // Always there, running or not: stopping must never depend on finding the right moment.
            if (Theme.DangerIconButton("headerStop", FontAwesomeIcon.Stop)) plugin.EmergencyStop("STOP button");
            Tip("STOP: halt at once. Nothing moves again until you resume.");
        }
        Divider();

        // The two windows this one opens, at the right end. The width is measured once
        // drawn, so they sit flush from the next frame.
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - windowButtonsWidth));
        var buttonsLeft = ImGui.GetCursorScreenPos().X;
        if (ImGuiComponents.IconButton("headerSettings", FontAwesomeIcon.Cog)) plugin.ToggleConfig();
        Tip("Settings.");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton("headerCollection", FontAwesomeIcon.Book)) plugin.CollectionWindow.Toggle();
        windowButtonsWidth = ImGui.GetItemRectMax().X - buttonsLeft;
        Tip("Collection: every outfit the armoire can hold, what you have of it, and where to get the rest.");
    }

    private float windowButtonsWidth;

    // How many slots the Glamour Dresser has.
    private const int DresserSlots = 800;

    // The longest text the pill is given room for, so STOP stays put as the count climbs.
    private const string WidestStatus = "Running 888 of 888";

    // What the pill says and why, in order of what matters most to know.
    private (string Status, Tone Tone, string Detail) RunStatus()
    {
        var runner = plugin.Runner;
        if (plugin.Halt.IsHalted)
            return ("Halted", Tone.Danger, $"{plugin.Halt.Reason}\nLook at the game, then press Resume.");
        if (runner.Running)
        {
            if (runner.TotalItems == 0) return ("Running", Tone.Accent, runner.Status);
            var count = $"{runner.CompletedItems} of {runner.TotalItems}";
            var left = runner.TimeLeft is { } time ? $", {RunProgress.TimeLeft(time)}" : "";
            return ($"Running {count}", Tone.Accent, $"{runner.Status}\n{count} done{left}");
        }
        if (!hasScanned)
            return ("Not scanned", Tone.Warning, "Press Scan to list what can be tidied up.");
        return ("Idle", Tone.Neutral, "Nothing is running.");
    }

    // While the game still holds the data there's nothing to warn about, so the count only
    // dims, and its age only shows, once we're working from our own saved copy and it
    // might have drifted.
    private static void DrawCacheCount(
        string label, int count, int capacity, string unit, bool isLive, DateTime refreshedAt, string loadHint)
    {
        var seen = refreshedAt != DateTime.MinValue;
        Theme.StatChip(
            label, !seen ? "--" : capacity > 0 ? $"{count} / {capacity}" : $"{count}",
            seen && capacity > 0 ? (float)count / capacity : null, dim: !isLive);
        if (!ImGui.IsItemHovered()) return;
        ImGui.SetTooltip(
            !seen ? $"Not seen yet. {loadHint}"
            : isLive ? $"{count} {unit}. Live data from the game."
            : $"{count} {unit}. Saved copy from {Humanize(DateTime.UtcNow - refreshedAt)} ago. {loadHint}");
    }

    private static void Divider()
    {
        ImGui.SameLine();
        if (Theme.On) return;
        ImGui.TextDisabled("|");
        ImGui.SameLine();
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
    }

    internal static string Humanize(TimeSpan ts)
    {
        if (ts.TotalSeconds < 60) return $"{(int)ts.TotalSeconds}s";
        if (ts.TotalMinutes < 60) return $"{(int)ts.TotalMinutes}m";
        if (ts.TotalHours < 24) return $"{(int)ts.TotalHours}h";
        return $"{(int)ts.TotalDays}d";
    }

    internal static void TextDisabledWrapped(string text)
    {
        using var dimmed = ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextWrapped(text);
    }

    // Sets with a single piece in the dresser aren't worth listing, but they still count
    // towards the pieces we point at elsewhere.
    private const int MinPiecesForSet = 2;

    // Cap is well above the eligible-set size for any plausible session; if exceeded we just
    // wipe and rebuild on demand rather than tracking LRU.
    private const int ItemNameCacheCap = 5000;

    internal string ResolveItemName(uint itemId)
    {
        if (itemNames.TryGetValue(itemId, out var cached)) return cached;
        if (itemNames.Count >= ItemNameCacheCap) itemNames.Clear();
        var resolved = ItemNames.Resolve(itemId);
        itemNames[itemId] = resolved;
        return resolved;
    }

    private void DrawHighlightLegend()
    {
        ImGui.TextDisabled("Slot outlines:");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("After a scan, these colours outline item slots in the game's own windows:\n" +
                             "the dresser, your bags, the armoury, the saddlebag and the retainer.");
        DrawLegendEntry(InventoryHighlighter.DresserToArmoireColor, "dresser to armoire",
            "In your dresser, and the armoire can hold it.");
        DrawLegendEntry(InventoryHighlighter.OutsideToArmoireColor, "elsewhere to armoire",
            "In your bags, the armoury, the saddlebag or on a retainer, and the armoire can hold it.");
        DrawLegendEntry(InventoryHighlighter.SetCompletionColor, "completes a set",
            "Would complete a partial set in the dresser.");
        if (plugin.BadgesOn)
        {
            DrawBadgeLegend(CollectState.Collected, "the armoire holds it");
            ImGui.SameLine(0, ImGui.GetStyle().ItemSpacing.X * 2);
            DrawBadgeLegend(CollectState.NotCollected, "the armoire can hold it, but does not yet");
        }
        ImGui.Spacing();
    }

    private static void DrawBadgeLegend(CollectState state, string text)
    {
        var size = ImGui.GetFontSize();
        var topLeft = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(size, size));
        ItemIcon.DrawBadge(topLeft, size * 2f, state);
        ImGui.SameLine();
        ImGui.TextDisabled(text);
    }

    // An item's icon at the start of a row, with its armoire badge, and the row goes on
    // beside it. With the badges turned off there is no icon either: the rows stay as
    // they were.
    internal void DrawItemIcon(uint itemId)
    {
        if (!plugin.BadgesOn) return;
        var state = plugin.CollectStateOf(itemId);
        ItemIcon.Draw(itemId, state, ImGui.GetFrameHeight(), CollectStates.Tip(state));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
    }

    // The same for an outfit or a set: the icon of the outfit itself, and the badge that
    // its pieces give it.
    internal void DrawSetIcon(uint setItemId)
    {
        if (!plugin.BadgesOn) return;
        var state = plugin.CollectStateOfSet(setItemId);
        ItemIcon.Draw(setItemId, state, ImGui.GetFrameHeight(), CollectStates.GroupTip(state));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
    }

    // One colour of the legend, beside the one before it while there is room.
    private static void DrawLegendEntry(Vector4 color, string text, string tooltip)
    {
        var swatchSize = ImGui.GetFontSize();
        Theme.SameLineIfFits(swatchSize + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(text).X);
        var topLeft = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRect(
            topLeft, topLeft + new Vector2(swatchSize, swatchSize), ImGui.GetColorU32(color), 2f, ImDrawFlags.None, 2f);
        ImGui.Dummy(new Vector2(swatchSize, swatchSize));
        ImGui.SameLine();
        ImGui.TextDisabled(text);
        Tip(tooltip);
    }

    internal void DrawSaddlebagUnavailableBanner()
    {
        if (saddlebagAvailable) return;
        Theme.Callout(
            "Your saddlebag wasn't readable when you scanned, which happens in instances and until you open it. "
            + "Anything in it may be missing from the lists below, so open the saddlebag once and scan again.",
            Tone.Warning);
        ImGui.Spacing();
    }

    internal void DrawCabinetUnavailableBanner()
    {
        if (plugin.Cabinet.IsFresh) return;
        Theme.Callout(
            "Open the Armoire once this session to load stored-item data. Until then, items already in the armoire may show in the lists below.",
            Tone.Warning);
        ImGui.Spacing();
    }

    internal void DrawItemRow(InventoryEntry entry)
    {
        using var row = Theme.Row();
        var name = ResolveItemName(entry.ItemId);
        ImGui.AlignTextToFramePadding();
        DrawItemIcon(entry.ItemId);
        ImGui.TextUnformatted(entry.IsHq ? $"{name} HQ" : name);
        TryOnOnRightClick(entry.ItemId);
    }

    // A right click on an item's name shows the item in the game's fitting room, straight
    // away and without a menu. Call it right after the name is drawn.
    internal void TryOnOnRightClick(uint itemId)
    {
        if (RightClicked("the item")) plugin.TryOn(itemId);
    }

    // The same for a set's name: every piece of the set at once.
    internal void TryOnSetOnRightClick(uint setItemId)
    {
        if (RightClicked("the full set")) plugin.TryOnSet(setItemId);
    }

    private static bool RightClicked(string what)
    {
        if (!ImGui.IsItemHovered()) return false;
        ImGui.SetTooltip($"Right-click to try on {what}.");
        return ImGui.IsItemClicked(ImGuiMouseButton.Right);
    }

    private void RunScan()
    {
        // The scan runs inside the framework callback, so its cost is a frame stall.
        // Timed so there's a number to point at rather than a guess.
        var timer = Stopwatch.StartNew();
        var snapshot = plugin.Dresser.Snapshot();
        outfitByPiece.Clear();
        foreach (var piece in snapshot)
        {
            if (piece.IsInOutfit) outfitByPiece.TryAdd(piece.ItemId, piece.OutfitItemId);
        }
        gearSetItems = ArmoireActions.GearSetItemIds();
        storableCandidates = plugin.Cabinet.ListStorable(snapshot);
        transferPicks.Load(DresserToArmoirePlan.Candidates(
            snapshot, plugin.Cabinet.IsStorable, plugin.DresserActions.PlateItemIds(),
            plugin.DresserActions.CarriedUniquePlace));
        transferCandidateByItem.Clear();
        foreach (var candidate in transferPicks.Candidates)
            transferCandidateByItem[candidate.ItemId] = candidate;
        outfitPicks.Load(OutfitToArmoirePlan.Candidates(
            plugin.SetActions.Sets, snapshot, plugin.Eligibility.IsEligible, plugin.Cabinet.IsAlreadyStored,
            plugin.DresserActions.PlateItemIds(), ResolveItemName));
        outfitCandidateBySet.Clear();
        foreach (var candidate in outfitPicks.Candidates)
            outfitCandidateBySet[candidate.SetItemId] = candidate;
        var sets = SetCompression.Analyze(snapshot, MinPiecesForSet);
        setGroups = sets.Groups;
        setPicks.Load(SetRegroupPlan.Candidates(
            plugin.SetActions.Sets, snapshot, plugin.SetActions.ReadBagPieces(), ResolveItemName,
            plugin.DresserActions.IsUnique, plugin.Eligibility.IsEligible));
        var bags = InventoryReader.ReadAll();
        var bagEntries = bags.Entries;
        saddlebagAvailable = bags.SaddlebagAvailable;
        duplicates = DuplicateDetection.Find(
            snapshot, bagEntries, plugin.Caches.Retainers, plugin.Cabinet.IsAlreadyStored, ItemKinds.IsGear);
        restorePicks.Load(DuplicateRestorePlan.Candidates(duplicates, plugin.DresserActions.CarriedUniquePlace));
        restoreCandidateBySlot.Clear();
        foreach (var candidate in restorePicks.Candidates)
            restoreCandidateBySlot[candidate.SlotIndex] = candidate;
        // Only copies of items the Duplicates tab lists are offered, so that no copy is
        // ever ticked for discarding without a row on screen to show it.
        var listedInArmoire = duplicates.ArmoireRedundant.Concat(duplicates.MultipleCopies)
            .Where(item => item.InArmoire)
            .Select(item => item.ItemId)
            .ToHashSet();
        var discardOffer = ArmoireDiscardPlan.Build(
            plugin.DiscardActions.ReadHeldCopies().Where(copy => listedInArmoire.Contains(copy.ItemId)),
            plugin.DiscardActions.GrandCompanyAccepts);
        discardPicks.Load(discardOffer.Candidates);
        discardKept = discardOffer.Kept;
        discardCandidatesByItem.Clear();
        foreach (var candidate in discardPicks.Candidates)
        {
            if (!discardCandidatesByItem.TryGetValue(candidate.Item.ItemId, out var copies))
                discardCandidatesByItem[candidate.Item.ItemId] = copies = new List<DiscardCandidate>();
            copies.Add(candidate);
        }
        storePicks.Load(ArmoireStorePlan.Candidates(plugin.ArmoireActions.ReadCarried()));
        var grouped = InventoryGrouping.FilterAndGroup(
            bagEntries,
            entry => plugin.Cabinet.IsStorable(entry.ItemId));
        inventoryStorable = grouped.Deduped;
        inventoryBySource = grouped.BySource;

        // Everything armoire-eligible sitting outside the dresser drives the blue
        // highlight; storables still in the dresser and set-completing pieces get theirs
        // from the other two sets.
        var outsideToArmoire = new HashSet<uint>();
        foreach (var entry in inventoryStorable) outsideToArmoire.Add(entry.ItemId);

        foreach (var snap in plugin.Caches.Retainers.Values)
        {
            foreach (var cached in snap.Entries)
            {
                if (plugin.Cabinet.IsStorable(cached.ItemId)) outsideToArmoire.Add(cached.ItemId);
            }
        }

        // The dresser shows an outfit as one icon, so a storable piece folded into one
        // lights up the outfit's slot.
        var dresserHighlights = new HashSet<uint>(storableCandidates);
        foreach (var (pieceId, outfitId) in outfitByPiece)
        {
            if (dresserHighlights.Contains(pieceId)) dresserHighlights.Add(outfitId);
        }

        // Names are resolved lazily as rows get drawn, so the scan only has to drop the
        // ones it might have invalidated.
        itemNames.Clear();

        plugin.Highlighter.SetHighlightSets(dresserHighlights, outsideToArmoire, sets.MissingPieceItemIds);

        hasScanned = true;
        Service.Log.Debug(
            "Scan: {DresserItems} dresser items, {Storable} storable, {SetGroups} set groups, " +
            "{Duplicates} duplicates, {FromInventory} from inventory, took {ElapsedMs}ms.",
            snapshot.Count,
            storableCandidates.Count,
            setGroups.Count,
            duplicates.MultipleCopies.Count + duplicates.ArmoireRedundant.Count,
            inventoryStorable.Count,
            timer.ElapsedMilliseconds);
    }
}
