using System;
using System.Linq;
using System.Numerics;
using ARealmReorganized.Automation.Batches;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using AtkValueType = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using LuminaObjectName = Lumina.Excel.Sheets.EObjName;

namespace ARealmReorganized.Automation.Game;

// The live game behind the steps that open and close the Glamour Dresser and the armoire.
// Everything here must run on the game thread.
//
// Read off a recording made in an inn room (the /arr probe): the game interacts with the
// object without a line-of-sight check; the dresser then opens directly; the armoire
// opens a menu whose entries start at value 7, and choosing one sends its position and
// closes the menu; closing the store window sends -1. While either is open the character
// is held in an event.
internal sealed unsafe class RoomActions : IRoomActions
{
    // The two objects as the recording named them. Other inns may number theirs
    // differently, so an object with the same name counts too.
    private const uint DresserObjectId = 2009439;
    private const uint ArmoireObjectId = 2001405;

    private const string DresserAddon = "MiragePrismPrismBox";
    private const string StoreAddon = "Cabinet";
    private const string MenuAddon = "SelectString";

    // The menu entry is found by its text, which is the English client's.
    private const string StoreEntryText = "Store an item.";
    private const int MenuFirstEntryIndex = 7;

    private readonly Func<bool> dresserHasLiveData;
    private string? dresserName;
    private string? armoireName;

    // dresserHasLiveData: the scan's own test for dresser data that came from the game.
    public RoomActions(Func<bool> dresserHasLiveData)
    {
        this.dresserHasLiveData = dresserHasLiveData;
    }

    public bool IsDresserOpen => GameWindows.Open(DresserAddon) != null;

    public bool IsDresserReady => IsDresserOpen && DresserBoxLoaded;

    public bool IsDresserLoaded => DresserBoxLoaded || dresserHasLiveData();

    public bool IsArmoireLoaded
    {
        get
        {
            var ui = UIState.Instance();
            return ui != null && ui->Cabinet.IsCabinetLoaded();
        }
    }

    private static bool DresserBoxLoaded
    {
        get
        {
            var manager = MirageManager.Instance();
            return manager != null && manager->PrismBoxLoaded;
        }
    }

    public bool IsArmoireStoreOpen => GameWindows.Open(StoreAddon) != null;

    public bool IsArmoireMenuOpen => StoreEntryIndex() >= 0;

    public bool IsOccupied =>
        Service.Condition[ConditionFlag.OccupiedInQuestEvent]
        || Service.Condition[ConditionFlag.OccupiedInEvent]
        || Service.Condition[ConditionFlag.OccupiedInCutSceneEvent]
        || Service.Condition[ConditionFlag.Occupied]
        || Service.Condition[ConditionFlag.BetweenAreas];

    public float? DistanceTo(RoomObject target)
    {
        var player = Service.ObjectTable.LocalPlayer;
        var found = Find(target);
        return player == null || found == null ? null : Vector3.Distance(player.Position, found.Position);
    }

    public void Interact(RoomObject target)
    {
        var found = Find(target) ?? throw new InvalidOperationException("The object is no longer near your character.");
        var system = TargetSystem.Instance();
        if (system == null || found.Address == nint.Zero) throw new InvalidOperationException("The object is not available.");
        system->InteractWithObject((GameObject*)found.Address, false);
    }

    public void ChooseStore()
    {
        var index = StoreEntryIndex();
        var addon = GameWindows.Open(MenuAddon);
        if (index < 0 || addon == null) throw new InvalidOperationException("The armoire's menu is not open.");

        var values = stackalloc AtkValue[1];
        values[0].Type = AtkValueType.Int;
        values[0].Int = index;
        addon->FireCallback(1, values, true);
    }

    public bool CloseDresser() => CloseAddon(DresserAddon);

    public bool CloseArmoireStore() => CloseAddon(StoreAddon);

    // ---------------------------------------------------------------- helpers

    private static bool CloseAddon(string name)
    {
        var addon = GameWindows.Open(name);
        return addon != null && addon->Close(true);
    }

    // The position of "Store an item." among the menu's entries, or -1 when the menu is
    // not open or is some other menu.
    private static int StoreEntryIndex()
    {
        var values = GameWindows.Values(MenuAddon);
        if (values == null) return -1;
        for (var i = MenuFirstEntryIndex; i < values.Count; i++)
        {
            if (values[i] == null) break;
            if (string.Equals(GameWindows.Text(values[i]), StoreEntryText, StringComparison.OrdinalIgnoreCase))
                return i - MenuFirstEntryIndex;
        }
        return -1;
    }

    // The nearest object of this kind that can be clicked.
    private IGameObject? Find(RoomObject target)
    {
        var player = Service.ObjectTable.LocalPlayer;
        if (player == null) return null;
        var id = target == RoomObject.Dresser ? DresserObjectId : ArmoireObjectId;
        var name = target == RoomObject.Dresser
            ? dresserName ??= ObjectName(DresserObjectId)
            : armoireName ??= ObjectName(ArmoireObjectId);

        return Service.ObjectTable
            .Where(o => o.ObjectKind == ObjectKind.EventObj && o.IsTargetable
                        && (o.BaseId == id
                            || (name.Length > 0 && string.Equals(o.Name.TextValue, name, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(o => Vector3.DistanceSquared(player.Position, o.Position))
            .FirstOrDefault();
    }

    // The object's name in the client's own language, from the game's sheet.
    private static string ObjectName(uint objectId)
    {
        var row = Service.DataManager.GetExcelSheet<LuminaObjectName>()?.GetRowOrDefault(objectId);
        return row is null ? "" : row.Value.Singular.ExtractText();
    }
}
