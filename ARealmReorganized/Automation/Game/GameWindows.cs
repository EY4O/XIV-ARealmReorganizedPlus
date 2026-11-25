using System.Collections.Generic;
using Dalamud.Game.NativeWrapper;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ARealmReorganized.Automation.Game;

// Reading the game's windows. Everything here must run on the game thread.
internal static unsafe class GameWindows
{
    // The window when it is open, ready and on screen, else null.
    public static AtkUnitBase* Open(string name)
    {
        var wrapper = Service.GameGui.GetAddonByName(name, 1);
        if (wrapper.IsNull || !wrapper.IsReady || !wrapper.IsVisible) return null;
        return (AtkUnitBase*)wrapper.Address;
    }

    // The window's values as plain objects, or null when it is not open and ready.
    public static List<object?>? Values(string name)
    {
        var wrapper = Service.GameGui.GetAddonByName(name, 1);
        if (wrapper.IsNull || !wrapper.IsReady || !wrapper.IsVisible) return null;
        var result = new List<object?>();
        foreach (AtkValuePtr value in wrapper.AtkValues)
            result.Add(value.IsNull ? null : value.GetValue());
        return result;
    }

    public static string Text(object? value) => value?.ToString()?.Trim() ?? "";
}
