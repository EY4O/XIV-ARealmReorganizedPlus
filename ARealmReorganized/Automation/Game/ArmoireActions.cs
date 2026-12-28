using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Batches;
using ARealmReorganized.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using LuminaCabinet = Lumina.Excel.Sheets.Cabinet;

namespace ARealmReorganized.Automation.Game;

// The live game behind the armoire batch. Everything here must run on the game thread.
//
// What the store window is sent was read off a store done by hand (the /arr probe
// recording): choosing a location sends (2, index), and clicking an item's row sends
// (0, the item's key, see ArmoireStoreKeys), after which the game opens its Yes/No
// dialog naming the item.
internal sealed unsafe class ArmoireActions : IArmoireActions
{
    private const string StoreAddon = "Cabinet";
    private const string ConfirmAddon = "SelectYesno";

    private const int SelectLocationMessage = 2;
    private const int StoreItemMessage = 0;
    private const int YesClick = 0;
    private const int NoClick = 1;

    // An item id in a gear set carries this on top when the piece is high quality.
    private const uint HighQualityOffset = 1_000_000;

    private static readonly (InventoryType Container, StoreLocation Location)[] Sources =
    [
        (InventoryType.Inventory1, StoreLocation.Inventory),
        (InventoryType.Inventory2, StoreLocation.Inventory),
        (InventoryType.Inventory3, StoreLocation.Inventory),
        (InventoryType.Inventory4, StoreLocation.Inventory),
        (InventoryType.ArmoryMainHand, StoreLocation.ArmouryWeapons),
        (InventoryType.ArmoryOffHand, StoreLocation.ArmouryWeapons),
        (InventoryType.ArmoryHead, StoreLocation.ArmouryHeadBodyHands),
        (InventoryType.ArmoryBody, StoreLocation.ArmouryHeadBodyHands),
        (InventoryType.ArmoryHands, StoreLocation.ArmouryHeadBodyHands),
        (InventoryType.ArmoryLegs, StoreLocation.ArmouryLegsFeet),
        (InventoryType.ArmoryFeets, StoreLocation.ArmouryLegsFeet),
        (InventoryType.ArmoryNeck, StoreLocation.ArmouryNeckEars),
        (InventoryType.ArmoryEar, StoreLocation.ArmouryNeckEars),
        (InventoryType.ArmoryWrist, StoreLocation.ArmouryWristsRing),
        (InventoryType.ArmoryRings, StoreLocation.ArmouryWristsRing),
    ];

    private readonly Plugin plugin;
    private IReadOnlyDictionary<uint, uint>? storeKeys;

    public ArmoireActions(Plugin plugin)
    {
        this.plugin = plugin;
    }

    // Built once from the game's own sheet, so it always matches the running game version.
    private IReadOnlyDictionary<uint, uint> StoreKeys
    {
        get
        {
            if (storeKeys != null) return storeKeys;
            var rows = new List<(uint RowId, uint Order)>();
            var sheet = Service.DataManager.GetExcelSheet<LuminaCabinet>();
            if (sheet != null)
            {
                foreach (var row in sheet) rows.Add((row.RowId, row.Order));
            }
            return storeKeys = ArmoireStoreKeys.Build(rows);
        }
    }

    public bool IsStoreWindowOpen => OpenAddon(StoreAddon) != null;

    // Every carried copy of an item the armoire could still take.
    public IReadOnlyList<CarriedItem> ReadCarried() => Read(plugin.Cabinet.IsStorable);

    // Every carried copy of an item the armoire already holds.
    public IReadOnlyList<CarriedItem> ReadCarriedHeld() => Read(plugin.Cabinet.IsAlreadyStored);

    private IReadOnlyList<CarriedItem> Read(Func<uint, bool> wanted)
    {
        var result = new List<CarriedItem>();
        var manager = InventoryManager.Instance();
        if (manager == null) return result;

        var keys = StoreKeys;
        var gearSetItems = GearSetItemIds();
        foreach (var (type, location) in Sources)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0) continue;
                var itemId = slot->ItemId;
                if (!wanted(itemId)) continue;
                if (!plugin.Eligibility.TryGetCabinetId(itemId, out var cabinetId)) continue;
                if (!keys.TryGetValue(cabinetId, out var storeKey)) continue;

                result.Add(new CarriedItem(
                    itemId, (int)type, i, location,
                    IsDyed: BagSlots.IsDyed(slot),
                    MateriaCount: slot->GetMateriaCount(),
                    HasGlamour: slot->GetGlamourId() != 0,
                    InGearSet: KeepRules.UsedByGearSet(gearSetItems, itemId),
                    CabinetId: cabinetId,
                    StoreKey: storeKey,
                    Details: BagSlots.DetailsOf(slot)));
            }
        }
        return result;
    }

    public bool SlotHolds(CarriedItem item) => BagSlots.Holds(item.Container, item.Slot, item.ItemId);

    public bool CanRead(CarriedItem item) => BagSlots.CanRead(item.Container);

    // A copy the player approved although a gear set uses it is still that copy. One that
    // a gear set started to use after the scan is not what was approved.
    public bool SameCopy(CarriedItem item) =>
        BagSlots.SameCopy(item) && (item.InGearSet || !KeepRules.UsedByGearSet(GearSetItemIds(), item.ItemId));

    public bool HasRiskyTwin(CarriedItem item) => item.HasRiskyTwin(Read(itemId => itemId == item.ItemId));

    public bool IsStored(uint cabinetId)
    {
        var ui = UIState.Instance();
        return ui != null && ui->Cabinet.IsCabinetLoaded() && ui->Cabinet.IsItemInCabinet(cabinetId);
    }

    public void SelectLocation(StoreLocation location)
    {
        var values = stackalloc AtkValue[2];
        values[0].Type = AtkValueType.Int;
        values[0].Int = SelectLocationMessage;
        values[1].Type = AtkValueType.Int;
        values[1].Int = (int)location;
        Send(values, 2);
    }

    public void RequestStore(uint storeKey)
    {
        var values = stackalloc AtkValue[2];
        values[0].Type = AtkValueType.Int;
        values[0].Int = StoreItemMessage;
        values[1].Type = AtkValueType.UInt;
        values[1].UInt = storeKey;
        Send(values, 2);
    }

    public string? ConfirmDialogText
    {
        get
        {
            var wrapper = Service.GameGui.GetAddonByName(ConfirmAddon, 1);
            if (wrapper.IsNull || !wrapper.IsReady || !wrapper.IsVisible) return null;
            foreach (var value in wrapper.AtkValues)
                return value.IsNull ? "" : value.GetValue()?.ToString() ?? "";
            return "";
        }
    }

    // The tick box the game adds to the dialog for a unique or untradable item. A
    // screenshot of 2026-11-28 showed it: "Discard unique/untradable item.", with Yes
    // greyed out until the box has a tick.
    public ConfirmTick ConfirmTick
    {
        get
        {
            var dialog = (AddonSelectYesno*)OpenAddon(ConfirmAddon);
            if (dialog == null) return ConfirmTick.None;
            var box = dialog->ConfirmCheckBox;
            if (box == null || box->OwnerNode == null || !box->OwnerNode->AtkResNode.IsVisible()) return ConfirmTick.None;
            var yes = dialog->YesButton;
            return yes != null && yes->IsEnabled ? ConfirmTick.Ticked : ConfirmTick.Unticked;
        }
    }

    // Sets that tick the way a click on the box does: the box gets its tick, and its own
    // click event tells the dialog, which then enables Yes. A log of 2026-11-28 showed this
    // work for seven items in a row. Yes itself is never enabled from here: a dialog that
    // keeps it disabled has a reason.
    public void SetConfirmTick()
    {
        var dialog = (AddonSelectYesno*)OpenAddon(ConfirmAddon);
        if (dialog == null) return;
        var box = dialog->ConfirmCheckBox;
        if (box == null) return;
        box->SetChecked(true);
        Clicks.CheckBox(box);
    }

    public bool PressYes()
    {
        var dialog = (AddonSelectYesno*)OpenAddon(ConfirmAddon);
        return dialog != null && Clicks.Button(dialog->YesButton, YesClick);
    }

    public bool PressNo()
    {
        var dialog = (AddonSelectYesno*)OpenAddon(ConfirmAddon);
        return dialog != null && Clicks.Button(dialog->NoButton, NoClick);
    }

    public string ItemName(uint itemId) => ItemNames.Resolve(itemId);

    public string ItemSingular(uint itemId)
    {
        var row = Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>()?.GetRowOrDefault(itemId);
        return row is null ? "" : row.Value.Singular.ExtractText();
    }

    private void Send(AtkValue* values, uint count)
    {
        var addon = OpenAddon(StoreAddon);
        if (addon == null) throw new InvalidOperationException("The armoire's store window is not open.");
        addon->FireCallback(count, values, true);
    }

    private static AtkUnitBase* OpenAddon(string name)
    {
        var wrapper = Service.GameGui.GetAddonByName(name, 1);
        if (wrapper.IsNull || !wrapper.IsReady || !wrapper.IsVisible) return null;
        return (AtkUnitBase*)wrapper.Address;
    }

    // The items the player's gear sets use, or null when the game does not give the sets.
    // Read it through KeepRules.UsedByGearSet, which then counts every item as used.
    internal static HashSet<uint>? GearSetItemIds()
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null) return null;
        var ids = new HashSet<uint>();
        foreach (ref var entry in module->Entries)
        {
            if (!entry.Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists)) continue;
            foreach (ref var item in entry.Items)
            {
                if (item.ItemId == 0) continue;
                ids.Add(item.ItemId % HighQualityOffset);
            }
        }
        return ids;
    }
}
