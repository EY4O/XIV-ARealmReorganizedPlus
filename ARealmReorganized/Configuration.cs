using System;
using System.Collections.Generic;
using ARealmReorganized.Automation.Engine;
using Dalamud.Configuration;

namespace ARealmReorganized;

// Where the game puts gear that comes out of the Glamour Dresser. It depends on a game
// setting the plugin cannot read, so it is learned by watching where a copy arrives.
public enum RestoreArrival { Unknown, Inventory, ArmouryChest }

// A key combination. KeyCode 0 means none is set.
[Serializable]
public sealed class Hotkey
{
    public int KeyCode { get; set; }
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }

    public bool IsBound => KeyCode != 0;
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;

    // What the plugin remembers of each character's dresser, armoire and retainers, by the
    // character's own id. Read it through CachesOf.
    public Dictionary<ulong, CharacterCaches> Characters { get; set; } = new();

    // The same as versions up to 1.1.0 saved it, one for all characters. The first
    // character to log in takes it over, and it is empty from then on.
    public DresserCache CachedDresser { get; set; } = new();
    public CabinetCache CachedCabinet { get; set; } = new();
    public Dictionary<ulong, RetainerInventoryCache> CachedRetainers { get; set; } = new();

    // The look of the plugin's windows. Off returns them to Dalamud's own styling.
    public bool UseTheme { get; set; } = true;
    public UI.AccentChoice Accent { get; set; } = UI.AccentChoice.MoogleViolet;

    // The limits the batches keep to. They are read through Limits, which holds each one
    // inside its safe range whatever this file says.
    public int FreeBagSlots { get; set; } = Limits.DefaultFreeBagSlots;
    public int FreeArmourySlots { get; set; } = Limits.DefaultFreeArmourySlots;
    public int PrismReserve { get; set; }
    public int PaceMinMilliseconds { get; set; } = Limits.DefaultPaceMinMilliseconds;
    public int PaceMaxMilliseconds { get; set; } = Limits.DefaultPaceMaxMilliseconds;

    // A batch opens the Glamour Dresser or the armoire by itself, and closes it after.
    // Off, the player opens them, as before.
    public bool OpenWindowsAutomatically { get; set; } = true;

    // The outfits the player marked in the Collection window as the ones to go after.
    public HashSet<uint> WishedOutfits { get; set; } = new();

    // The items the player locked: no batch moves or discards them. Read and changed
    // through Logic.KeepList.
    public HashSet<uint> KeptItems { get; set; } = new();

    // A badge on item icons says what the armoire has to do with the item: a check mark
    // when the armoire holds it, a dot when the armoire can hold it and does not.
    public bool ShowCollectBadges { get; set; } = true;

    // The game's item tooltip gets a line that says whether the armoire holds the item,
    // whether it is owned in another place, or that it is not owned.
    public bool ShowOwnedOnTooltips { get; set; } = true;

    // A window says how a run or a plan went, once it has ended.
    public bool ShowRunSummary { get; set; } = true;

    // A run that halted, ended early or left an item writes its log to a file by itself.
    public bool SaveLogAfterProblem { get; set; } = true;

    // A window says what changed, one time after an update. LastSeenVersion is the
    // version whose notes were shown last, as Logic.WhatsNew.Text gives it.
    public bool ShowWhatsNew { get; set; } = true;
    public string LastSeenVersion { get; set; } = "";

    // Halts a run from the keyboard; not set by default.
    public Hotkey StopHotkey { get; set; } = new();

    // Last seen destination of gear taken out of the dresser; Unknown counts as the bags.
    public RestoreArrival RestoresArriveIn { get; set; } = RestoreArrival.Unknown;

    // The player's own accent as 0xRRGGBB, used when Accent is Custom.
    public uint CustomAccent { get; set; } = 0xA58BE8;

    public void Save() => Service.PluginInterface.SavePluginConfig(this);

    // This character's saved data, made on the first call for a character that has none.
    public CharacterCaches CachesOf(ulong characterId)
    {
        return CharacterCaches.Of(Characters, characterId, () =>
        {
            var old = new CharacterCaches
            {
                Dresser = CachedDresser ?? new DresserCache(),
                Cabinet = CachedCabinet ?? new CabinetCache(),
                Retainers = CachedRetainers ?? new Dictionary<ulong, RetainerInventoryCache>(),
            };
            CachedDresser = new DresserCache();
            CachedCabinet = new CabinetCache();
            CachedRetainers = new Dictionary<ulong, RetainerInventoryCache>();
            return old;
        });
    }
}

// What the plugin remembers of one character. Another character has another dresser,
// another armoire and other retainers, so none of this is ever shared.
[Serializable]
public sealed class CharacterCaches
{
    public DresserCache Dresser { get; set; } = new();
    public CabinetCache Cabinet { get; set; } = new();
    public Dictionary<ulong, RetainerInventoryCache> Retainers { get; set; } = new();

    // takeOld hands over what was saved before there was one set for each character. It
    // gives that away once, so only the first new character gets it.
    public static CharacterCaches Of(
        Dictionary<ulong, CharacterCaches> known, ulong characterId, Func<CharacterCaches> takeOld)
    {
        if (known.TryGetValue(characterId, out var caches) && caches != null) return caches;
        return known[characterId] = takeOld();
    }
}

[Serializable]
public sealed class DresserCache
{
    public List<CachedDresserSlot> Slots { get; set; } = new();
    public DateTime RefreshedAt { get; set; } = DateTime.MinValue;
}

[Serializable]
public sealed class CachedDresserSlot
{
    public ushort Slot { get; set; }
    public uint ItemId { get; set; }
    public byte Stain0 { get; set; }
    public byte Stain1 { get; set; }
    public uint OutfitItemId { get; set; }
}

[Serializable]
public sealed class CabinetCache
{
    public HashSet<uint> StoredIds { get; set; } = new();
    public DateTime RefreshedAt { get; set; } = DateTime.MinValue;
}
