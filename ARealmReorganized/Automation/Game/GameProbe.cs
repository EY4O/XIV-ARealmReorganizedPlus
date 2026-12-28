using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.NativeWrapper;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace ARealmReorganized.Automation.Game;

// A recorder, not an actor: while it runs it writes down which game windows open, what
// they hold, what each click sends, which dresser functions the game calls, which objects
// stand near the character and which one is interacted with, so the
// game's own way of doing something can be read off doing it once by hand. It changes
// nothing in the game. The hooks it places pass every call straight through, and exist
// only between start and stop.
internal sealed unsafe class GameProbe : IDisposable
{
    private const int MaxLines = 6000;
    private const uint GlamourPrismItemId = 21800;
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(5);

    // How far around the character objects are listed, in yalms.
    private const float NearbyRange = 15f;

    // The Grand Company's delivery window. Its list holds the supply and provisioning
    // missions first; the Expert Delivery items start at this position.
    private const string ExpertDeliveryAddon = "GrandCompanySupplyList";
    private const int FirstExpertDeliveryEntry = 11;
    private const uint HighQualityOffset = 1_000_000;
    private const int MaxExpertDeliveryDumps = 4;
    private int expertDeliveryDumps;

    // Windows whose contents are worth writing out in full. Everything else is only named.
    private static readonly string[] DetailedAddons =
        ["Cabinet", "SetConvert", "Materia", "SelectString", "SelectYesno", "SelectIconString", "ContextMenu", "ContextIconMenu", "InputNumeric"];

    // Windows that fire constantly and say nothing about what is being recorded.
    private static readonly string[] IgnoredAddons =
        ["ChatLog", "NamePlate", "Talk", "ScreenLog", "FlyText", "Tooltip", "ItemDetail", "ActionDetail", "Hud", "Minimap", "NaviMap"];

    private static readonly InventoryType[] CarriedContainers =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    ];

    private readonly Plugin plugin;
    private readonly StringBuilder text = new();
    private readonly Stopwatch clock = new();
    private readonly List<IDisposable> hooks = [];
    private Hook<AtkUnitBase.Delegates.FireCallback>? callbackHook;
    private Hook<MirageManager.Delegates.StoreNewOutfit>? newOutfitHook;
    private Hook<MirageManager.Delegates.StoreExistingOutfit>? existingOutfitHook;
    private Hook<MirageManager.Delegates.RestorePrismBoxItem>? restoreHook;
    private Hook<MirageManager.Delegates.RestorePrismBoxSetItem>? restoreSetHook;
    private Hook<TargetSystem.Delegates.InteractWithObject>? interactHook;

    // What the dresser and the bags held when the recording began, to show what moved.
    private (uint ItemId, byte Stain0, byte Stain1)[] dresserAtStart = [];
    private Dictionary<(InventoryType, int), (uint ItemId, int Quantity)> bagsAtStart = new();
    private int lines;

    public GameProbe(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public bool Recording { get; private set; }

    public void Toggle()
    {
        if (Recording) Stop("stopped by /arr probe");
        else Start();
    }

    // Called every frame, so a forgotten recording ends by itself.
    public void Tick()
    {
        if (!Recording) return;
        if (clock.Elapsed > MaxDuration) Stop("time limit reached");
        else if (lines >= MaxLines) Stop("line limit reached");
    }

    public void Dispose()
    {
        if (Recording) Stop("plugin unloaded");
    }

    private void Start()
    {
        text.Clear();
        lines = 0;
        expertDeliveryDumps = 0;
        clock.Restart();
        Recording = true;

        Write($"game probe, {Plugin.Name} {Service.PluginInterface.Manifest.AssemblyVersion}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Write("read-only: nothing is sent to the game by this recording");
        WriteSection("visible windows at start");
        DumpVisibleAddons();
        WriteSection("armoire-eligible items carried at start");
        DumpEligibleItems();

        dresserAtStart = ReadDresser();
        bagsAtStart = ReadBags();
        Write($"glamour prisms carried at start: {CountCarried(bagsAtStart, GlamourPrismItemId)}");
        WriteSection("objects near the character at start");
        DumpNearbyObjects();
        WriteSection("conditions set at start");
        DumpConditions();
        WriteSection("menu texts the plugin looks for");
        DumpMenuTexts();
        WriteSection("events");

        Service.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, OnSetup);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, OnRefresh);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, OnFinalize);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostReceiveEvent, OnReceiveEvent);

        Watch("window callbacks", () => Keep(callbackHook = Service.Interop.HookFromAddress<AtkUnitBase.Delegates.FireCallback>(
            (nint)AtkUnitBase.MemberFunctionPointers.FireCallback, FireCallbackDetour)));
        Watch("StoreNewOutfit", () => Keep(newOutfitHook = Service.Interop.HookFromAddress<MirageManager.Delegates.StoreNewOutfit>(
            (nint)MirageManager.MemberFunctionPointers.StoreNewOutfit, StoreNewOutfitDetour)));
        Watch("StoreExistingOutfit", () => Keep(existingOutfitHook = Service.Interop.HookFromAddress<MirageManager.Delegates.StoreExistingOutfit>(
            (nint)MirageManager.MemberFunctionPointers.StoreExistingOutfit, StoreExistingOutfitDetour)));
        Watch("RestorePrismBoxItem", () => Keep(restoreHook = Service.Interop.HookFromAddress<MirageManager.Delegates.RestorePrismBoxItem>(
            (nint)MirageManager.MemberFunctionPointers.RestorePrismBoxItem, RestoreDetour)));
        Watch("RestorePrismBoxSetItem", () => Keep(restoreSetHook = Service.Interop.HookFromAddress<MirageManager.Delegates.RestorePrismBoxSetItem>(
            (nint)MirageManager.MemberFunctionPointers.RestorePrismBoxSetItem, RestoreSetDetour)));
        Watch("InteractWithObject", () => Keep(interactHook = Service.Interop.HookFromAddress<TargetSystem.Delegates.InteractWithObject>(
            (nint)TargetSystem.MemberFunctionPointers.InteractWithObject, InteractDetour)));
        Service.Condition.ConditionChange += OnConditionChange;

        Service.ChatGui.Print(
            "Probe recording. Do the action once by hand, then type /arr probe again.", Plugin.Name, null);
    }

    // Places one hook. A hook that cannot be placed is noted and the recording carries on
    // with the rest.
    private void Watch(string what, Action place)
    {
        try
        {
            place();
        }
        catch (Exception ex)
        {
            Write($"could not watch {what}: {ex.Message}");
            Service.Log.Error(ex, "Probe: could not hook {What}.", what);
        }
    }

    private void Keep<T>(Hook<T> hook) where T : Delegate
    {
        hook.Enable();
        hooks.Add(hook);
    }

    private void Stop(string reason)
    {
        Service.AddonLifecycle.UnregisterListener(OnSetup, OnRefresh, OnFinalize, OnReceiveEvent);
        foreach (var hook in hooks) hook.Dispose();
        hooks.Clear();
        callbackHook = null;
        newOutfitHook = null;
        existingOutfitHook = null;
        restoreHook = null;
        restoreSetHook = null;
        interactHook = null;
        Service.Condition.ConditionChange -= OnConditionChange;

        WriteSection("objects near the character at stop");
        DumpNearbyObjects();
        WriteSection("armoire-eligible items carried at stop");
        DumpEligibleItems();
        WriteSection("dresser slots that changed");
        DumpDresserChanges();
        WriteSection("bag slots that changed");
        DumpBagChanges();
        Write($"end: {reason}");
        Recording = false;

        try
        {
            var folder = Plugin.DataFolder("probe");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"probe-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
            Service.ChatGui.Print($"Probe saved ({lines} lines): {path}", Plugin.Name, null);
        }
        catch (Exception ex)
        {
            Service.ChatGui.PrintError($"Probe could not be saved: {ex.Message}", Plugin.Name, null);
            Service.Log.Error(ex, "Probe: save failed.");
        }
        text.Clear();
    }

    // ---------------------------------------------------------------- listeners

    private void OnSetup(AddonEvent type, AddonArgs args) => Guarded(() =>
    {
        var name = args.AddonName;
        if (Ignored(name)) return;
        Write($"open    {name}");
        if (name == ExpertDeliveryAddon) DumpExpertDelivery();
        if (!Detailed(name)) return;
        DumpValues(args.Addon.AtkValues, "  ");
        DumpTree((AtkUnitBase*)args.Addon.Address);
    });

    private void OnRefresh(AddonEvent type, AddonArgs args) => Guarded(() =>
    {
        var name = args.AddonName;
        if (name == ExpertDeliveryAddon)
        {
            Write($"refresh {name}");
            DumpExpertDelivery();
            return;
        }
        if (!Detailed(name)) return;
        Write($"refresh {name}");
        if (args is AddonRefreshArgs refresh) DumpValues(refresh.AtkValueEnumerable, "  ");
    });

    private void OnFinalize(AddonEvent type, AddonArgs args) => Guarded(() =>
    {
        if (!Ignored(args.AddonName)) Write($"close   {args.AddonName}");
    });

    private void OnReceiveEvent(AddonEvent type, AddonArgs args) => Guarded(() =>
    {
        if (args is not AddonReceiveEventArgs received || Ignored(args.AddonName)) return;
        var eventType = (AtkEventType)received.AtkEventType;
        var eventName = eventType.ToString();
        if (eventName.Contains("MouseMove") || eventName.Contains("MouseOver") || eventName.Contains("MouseOut")
            || eventName.Contains("RollOver") || eventName.Contains("RollOut")
            || eventName.Contains("Timer") || eventName.Contains("Timeline") || eventName.Contains("Focus"))
            return;

        var node = received.AtkEvent == nint.Zero ? null : ((AtkEvent*)received.AtkEvent)->Node;
        var nodeText = node == null ? "" : $" node=#{node->NodeId}";
        Write($"event   {args.AddonName} {eventName}({(int)eventType}) param={received.EventParam}{nodeText} data={Hex(received.AtkEventData, 24)}");
    });

    private bool FireCallbackDetour(AtkUnitBase* unit, uint valueCount, AtkValue* values, bool close)
    {
        if (Recording && unit != null)
        {
            Guarded(() =>
            {
                var name = unit->NameString;
                if (Ignored(name)) return;
                var parts = new List<string>();
                for (var i = 0; i < valueCount && i < 16 && values != null; i++)
                    parts.Add(Describe(new AtkValuePtr((nint)(&values[i]))));
                Write($"callback {name} close={close} [{string.Join(", ", parts)}]");
            });
        }
        return callbackHook!.Original(unit, valueCount, values, close);
    }

    private bool StoreNewOutfitDetour(MirageManager* manager, uint setItemId, InventoryType* containers, ushort* slots)
    {
        Guarded(() => Write($"game    StoreNewOutfit set={setItemId} \"{Name(setItemId)}\" pieces: {DescribePieces(containers, slots)}"));
        var result = newOutfitHook!.Original(manager, setItemId, containers, slots);
        Guarded(() => Write($"game    StoreNewOutfit returned {result}"));
        return result;
    }

    private bool StoreExistingOutfitDetour(MirageManager* manager, uint prismBoxIndex, InventoryType* containers, ushort* slots)
    {
        Guarded(() => Write($"game    StoreExistingOutfit dresserSlot={prismBoxIndex} pieces: {DescribePieces(containers, slots)}"));
        var result = existingOutfitHook!.Original(manager, prismBoxIndex, containers, slots);
        Guarded(() => Write($"game    StoreExistingOutfit returned {result}"));
        return result;
    }

    private bool RestoreDetour(MirageManager* manager, uint itemIndex)
    {
        var result = restoreHook!.Original(manager, itemIndex);
        Guarded(() => Write($"game    RestorePrismBoxItem dresserSlot={itemIndex} sent={result}"));
        return result;
    }

    private bool RestoreSetDetour(MirageManager* manager, uint itemIndex, byte* restoreBits)
    {
        var bits = restoreBits == null ? "none" : Convert.ToHexString(new ReadOnlySpan<byte>(restoreBits, 2));
        var result = restoreSetHook!.Original(manager, itemIndex, restoreBits);
        Guarded(() => Write($"game    RestorePrismBoxSetItem dresserSlot={itemIndex} bits={bits} sent={result}"));
        return result;
    }

    // What the game is asked to interact with, where it stands, and what the game answered.
    private ulong InteractDetour(TargetSystem* system, GameObject* target, bool checkLineOfSight)
    {
        Guarded(() => Write(
            $"game    InteractWithObject {DescribeObject(target)} lineOfSight={checkLineOfSight}"));
        var result = interactHook!.Original(system, target, checkLineOfSight);
        Guarded(() => Write($"game    InteractWithObject returned {result}"));
        return result;
    }

    private void OnConditionChange(ConditionFlag flag, bool value) =>
        Guarded(() => Write($"condition {flag}({(int)flag}) = {value}"));

    // The recording is a file the player may send to somebody. A character's name, and the
    // name a player gave to a companion or a retainer, belongs to that player and says
    // nothing about the game's windows, so it is left out. Both kinds of object, the
    // game's own and Dalamud's, number their kinds the same way.
    private static string ObjectName(int kind, string name) => (ObjectKind)kind switch
    {
        ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.Mount or ObjectKind.Companion
            or ObjectKind.Retainer or ObjectKind.Ornament or ObjectKind.FollowMount => "(name left out)",
        _ => Clean(name),
    };

    private static string DescribeObject(GameObject* target)
    {
        if (target == null) return "none";
        var position = (Vector3)target->Position;
        var player = Service.ObjectTable.LocalPlayer;
        var distance = player == null ? "unknown" : Vector3.Distance(player.Position, position).ToString("F2");
        return $"kind={target->ObjectKind} baseId={target->BaseId} \"{ObjectName((int)target->ObjectKind, target->NameString)}\" " +
               $"position=({position.X:F2}, {position.Y:F2}, {position.Z:F2}) distance={distance} hitbox={target->HitboxRadius:F2}";
    }

    // Every object close to the character, nearest first: what it is, where it stands and
    // how far away. This is how the dresser and the armoire are told apart from the rest.
    private void DumpNearbyObjects()
    {
        var player = Service.ObjectTable.LocalPlayer;
        if (player == null)
        {
            Write("the character is not available");
            return;
        }

        Write($"character position=({player.Position.X:F2}, {player.Position.Y:F2}, {player.Position.Z:F2}) " +
              $"territory={Service.ClientState.TerritoryType}");
        var near = Service.ObjectTable
            .Where(o => o.Address != player.Address && Vector3.Distance(player.Position, o.Position) <= NearbyRange)
            .OrderBy(o => Vector3.Distance(player.Position, o.Position))
            .Take(60)
            .ToList();
        foreach (var o in near)
        {
            Write($"kind={o.ObjectKind} baseId={o.BaseId} \"{ObjectName((int)o.ObjectKind, o.Name.TextValue)}\" targetable={o.IsTargetable} " +
                  $"position=({o.Position.X:F2}, {o.Position.Y:F2}, {o.Position.Z:F2}) " +
                  $"distance={Vector3.Distance(player.Position, o.Position):F2} hitbox={o.HitboxRadius:F2}");
        }
        Write($"objects within {NearbyRange:F0} yalms: {near.Count}");
    }

    // The game's own Expert Delivery list, and beside it what the plugin's rule says about
    // every piece of gear carried. The discard batch keeps an item the Grand Company might
    // take, by a rule drawn wider than the game's own; this is how the two are compared. A
    // line with rule=True and game=False is the rule keeping more, as meant; one with
    // rule=False and game=True would be an item the rule fails to keep. Only the first few
    // times the window fills, so a long recording stays short.
    private void DumpExpertDelivery()
    {
        if (++expertDeliveryDumps > MaxExpertDeliveryDumps) return;

        var agent = AgentGrandCompanySupply.Instance();
        if (agent == null || agent->ItemArray == null)
        {
            Write("  expert delivery: the game has no list loaded");
            return;
        }

        var accepted = new HashSet<uint>();
        Write($"  expert delivery, the game's list: {agent->NumItems} entries in all, tab {agent->SelectedTab}");
        for (var i = FirstExpertDeliveryEntry; i < agent->NumItems; i++)
        {
            var entry = agent->ItemArray[i];
            var itemId = entry.ItemId % HighQualityOffset;
            if (itemId == 0) continue;
            accepted.Add(itemId);
            Write($"    [{i}] item={itemId} \"{Name(itemId)}\" turnIn={entry.IsTurnInAvailable} seals={entry.SealReward} " +
                  $"itemLevel={entry.ItemLevel} in={entry.Inventory}");
        }
        Write($"  expert delivery, items the game lists: {accepted.Count}");

        var manager = InventoryManager.Instance();
        var sheet = Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        if (manager == null || sheet == null) return;

        var gearSets = ArmoireActions.GearSetItemIds();
        var agree = 0;
        var seen = new HashSet<uint>();
        foreach (var type in CarriedContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0 || !seen.Add(slot->ItemId)) continue;
                var row = sheet.GetRowOrDefault(slot->ItemId);
                if (row is null || row.Value.EquipSlotCategory.RowId == 0) continue;

                var ruleSays = plugin.DiscardActions.GrandCompanyAccepts(slot->ItemId);
                var gameSays = accepted.Contains(slot->ItemId);
                if (ruleSays == gameSays)
                {
                    agree++;
                    continue;
                }
                Write($"    DIFFERENT rule={ruleSays} game={gameSays} item={slot->ItemId} \"{Name(slot->ItemId)}\" " +
                      $"rarity={row.Value.Rarity} sellPrice={row.Value.PriceLow} itemLevel={row.Value.LevelItem.RowId} " +
                      $"in={type}[{i}] gearSet={gearSets?.Contains(slot->ItemId) ?? false}");
            }
        }
        Write($"  expert delivery, carried gear where the rule and the game agree: {agree}");
    }

    // Whether the game's text table has the menu entries the plugin finds by their text.
    // A text with no row there can only be found on an English client.
    private void DumpMenuTexts()
    {
        Write($"client language: {Service.ClientState.ClientLanguage}");
        foreach (var english in new[] { "Discard", "Retrieve Materia", "Store an item." })
        {
            var rows = GameText.RowsSaying(english);
            Write($"\"{english}\": {rows.Count} rows in the text table ({string.Join(", ", rows.Take(8))}); " +
                  $"shown as: {string.Join(" | ", GameText.Variants(english))}");
        }

        var question = GameText.FixedWords("Discard ?");
        Write($"discard question \"Discard <item>?\": {question.Count} rows in the text table; fixed words: " +
              string.Join(" / ", question.Select(words => string.Join(" ... ", words))));
    }

    private void DumpConditions()
    {
        var set = new List<string>();
        foreach (var flag in Enum.GetValues<ConditionFlag>())
        {
            if (flag != ConditionFlag.None && Service.Condition[flag]) set.Add($"{flag}({(int)flag})");
        }
        Write(set.Count == 0 ? "none" : string.Join(", ", set));
    }

    // The eleven outfit slots in sheet order: where the game was told each piece is.
    private string DescribePieces(InventoryType* containers, ushort* slots)
    {
        if (containers == null || slots == null) return "none";
        var manager = InventoryManager.Instance();
        var parts = new List<string>();
        for (var i = 0; i < 11; i++)
        {
            var container = containers[i];
            var slot = slots[i];
            var held = "";
            if (manager != null)
            {
                var box = manager->GetInventoryContainer(container);
                if (box != null && box->IsLoaded && slot < box->Size)
                {
                    var item = box->GetInventorySlot(slot);
                    if (item != null && item->ItemId != 0) held = $" item={item->ItemId} \"{Name(item->ItemId)}\"";
                }
            }
            parts.Add($"{i}:{container}({(int)container})/{slot}{held}");
        }
        return string.Join("; ", parts);
    }

    // ---------------------------------------------------------------- dumps

    private void DumpVisibleAddons()
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return;
        var units = &stage->RaptureAtkUnitManager->AtkUnitManager.AllLoadedUnitsList;
        if (units->Count > units->Entries.Length) return;

        var names = new List<string>();
        for (var i = 0; i < units->Count; i++)
        {
            var unit = units->Entries[i].Value;
            if (unit == null || !unit->IsVisible) continue;
            var name = unit->NameString;
            if (Ignored(name)) continue;
            names.Add(name);
        }
        Write(string.Join(", ", names));

        for (var i = 0; i < units->Count; i++)
        {
            var unit = units->Entries[i].Value;
            if (unit == null || !unit->IsVisible || !Detailed(unit->NameString)) continue;
            Write($"open    {unit->NameString} (already open)");
            DumpValues(new AtkUnitBasePtr((nint)unit).AtkValues, "  ");
            DumpTree(unit);
        }
    }

    private void DumpValues(IEnumerable<AtkValuePtr> values, string indent)
    {
        var index = 0;
        foreach (var value in values)
        {
            if (index >= 400)
            {
                Write($"{indent}values: more than 400, rest left out");
                break;
            }
            var described = Describe(value);
            if (described != "null") Write($"{indent}value[{index}] {described}");
            index++;
        }
        Write($"{indent}values: {index}");
    }

    private static string Describe(AtkValuePtr value)
    {
        if (value.IsNull) return "null";
        var content = value.GetValue();
        if (content == null) return "null";
        var shown = content.ToString() ?? "";
        if (shown.Length > 160) shown = shown[..160] + "...";
        return $"{value.ValueType}:{Clean(shown)}";
    }

    private void DumpTree(AtkUnitBase* unit)
    {
        if (unit == null) return;
        Write($"  tree of {unit->NameString}");
        DumpNodes(&unit->UldManager, 2);
    }

    private void DumpNodes(AtkUldManager* manager, int depth)
    {
        if (manager == null || manager->NodeList == null || manager->NodeListCount > 1000 || depth > 7) return;
        var indent = new string(' ', depth * 2);
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null) continue;

            var line = new StringBuilder($"{indent}#{node->NodeId} {node->Type}");
            if (!node->IsVisible()) line.Append(" hidden");

            var component = node->GetAsAtkComponentNode();
            if (component != null && component->Component != null)
                line.Append($" component={component->Component->GetComponentType()}");

            if (node->Type == NodeType.Text)
            {
                var label = Clean(node->GetAsAtkTextNode()->NodeText.ToString());
                if (label.Length > 60) label = label[..60] + "...";
                if (label.Length > 0) line.Append($" text=\"{label}\"");
            }

            var events = new List<string>();
            var count = 0;
            for (var evt = node->AtkEventManager.Event; evt != null && count < 32; evt = evt->NextEvent, count++)
                events.Add($"{evt->State.EventType}/{evt->Param}");
            if (events.Count > 0) line.Append($" events=[{string.Join(", ", events)}]");

            Write(line.ToString());
            if (component != null && component->Component != null)
                DumpNodes(&component->Component->UldManager, depth + 1);
        }
    }

    // Which eligible items are where, so the start and stop lists show which one was stored.
    private void DumpEligibleItems()
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return;

        var found = 0;
        foreach (var type in CarriedContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0 || !plugin.Eligibility.IsEligible(slot->ItemId)) continue;
                plugin.Eligibility.TryGetCabinetId(slot->ItemId, out var cabinetId);
                Write($"{type}[{i}] item={slot->ItemId} cabinet={cabinetId} stored={plugin.Cabinet.IsAlreadyStored(slot->ItemId)} \"{Name(slot->ItemId)}\"");
                found++;
            }
        }
        Write($"eligible items carried: {found}");
    }

    private static (uint ItemId, byte Stain0, byte Stain1)[] ReadDresser()
    {
        var manager = MirageManager.Instance();
        if (manager == null) return [];
        var ids = manager->PrismBoxItemIds;
        var result = new (uint, byte, byte)[ids.Length];
        for (var i = 0; i < ids.Length; i++)
            result[i] = (ids[i], manager->PrismBoxStain0Ids[i], manager->PrismBoxStain1Ids[i]);
        return result;
    }

    private void DumpDresserChanges()
    {
        var now = ReadDresser();
        var changed = 0;
        for (var i = 0; i < now.Length && i < dresserAtStart.Length; i++)
        {
            if (now[i] == dresserAtStart[i]) continue;
            var before = dresserAtStart[i];
            var after = now[i];
            Write($"slot {i}: {DescribeDresserEntry(before)} -> {DescribeDresserEntry(after)}");
            changed++;
        }
        Write($"dresser slots changed: {changed}");
    }

    private string DescribeDresserEntry((uint ItemId, byte Stain0, byte Stain1) entry) =>
        entry.ItemId == 0 ? "empty" : $"item={entry.ItemId} \"{Name(entry.ItemId)}\" stains={entry.Stain0:X2}/{entry.Stain1:X2}";

    private static Dictionary<(InventoryType, int), (uint ItemId, int Quantity)> ReadBags()
    {
        var result = new Dictionary<(InventoryType, int), (uint, int)>();
        var manager = InventoryManager.Instance();
        if (manager == null) return result;
        foreach (var type in CarriedContainers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0) continue;
                result[(type, i)] = (slot->ItemId, (int)slot->Quantity);
            }
        }
        return result;
    }

    private void DumpBagChanges()
    {
        var now = ReadBags();
        var keys = new HashSet<(InventoryType, int)>(bagsAtStart.Keys);
        keys.UnionWith(now.Keys);
        var changed = 0;
        foreach (var key in keys)
        {
            bagsAtStart.TryGetValue(key, out var before);
            now.TryGetValue(key, out var after);
            if (before == after) continue;
            Write($"{key.Item1}[{key.Item2}]: {DescribeBagEntry(before)} -> {DescribeBagEntry(after)}");
            changed++;
        }
        Write($"bag slots changed: {changed}");
        Write($"glamour prisms carried: {CountCarried(bagsAtStart, GlamourPrismItemId)} -> {CountCarried(now, GlamourPrismItemId)}");
    }

    private string DescribeBagEntry((uint ItemId, int Quantity) entry) =>
        entry.ItemId == 0 ? "empty" : $"item={entry.ItemId} x{entry.Quantity} \"{Name(entry.ItemId)}\"";

    private static int CountCarried(Dictionary<(InventoryType, int), (uint ItemId, int Quantity)> bags, uint itemId)
    {
        var total = 0;
        foreach (var entry in bags.Values)
            if (entry.ItemId == itemId) total += entry.Quantity;
        return total;
    }

    // ---------------------------------------------------------------- helpers

    private string Name(uint itemId) => plugin.DresserActions.ItemName(itemId);

    private static bool Detailed(string name)
    {
        foreach (var fragment in DetailedAddons)
            if (name.Contains(fragment, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool Ignored(string name)
    {
        if (name.Length == 0 || name[0] == '_') return true;
        foreach (var fragment in IgnoredAddons)
            if (name.Contains(fragment, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string Hex(nint address, int length)
    {
        if (address == nint.Zero) return "none";
        return Convert.ToHexString(new ReadOnlySpan<byte>((void*)address, length));
    }

    private static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value) builder.Append(char.IsControl(c) ? ' ' : c);
        return builder.ToString().Trim();
    }

    private void WriteSection(string title) => Write($"--- {title}");

    private void Write(string line)
    {
        if (lines >= MaxLines + 200) return;
        text.Append($"{clock.Elapsed.TotalSeconds,8:F3}  ").AppendLine(line);
        lines++;
    }

    // A recorder must never be the thing that breaks the game's own call.
    private void Guarded(Action action)
    {
        if (!Recording) return;
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Write($"probe error: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
