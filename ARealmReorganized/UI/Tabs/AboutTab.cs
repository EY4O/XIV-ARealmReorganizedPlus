using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace ARealmReorganized.UI.Tabs;

internal sealed class AboutTab
{
    private static readonly (string Command, string Effect)[] Commands =
    [
        ("/arr", "Open or close this window."),
        ("/arr config", "Open or close the settings."),
        ("/arr stop", "Halt a run at once."),
        ("/arr resume", "Clear the halt."),
    ];

    public string TabLabel => "About###about";

    public void Draw()
    {
        var manifest = Service.PluginInterface.Manifest;

        ImGui.Spacing();
        Centered($"{manifest.Name} - {manifest.AssemblyVersion}", disabled: false);
        Centered("Tidy up your glam collection.", disabled: true);
        Gap();

        MainWindow.TextDisabledWrapped(
            "Scans your Glamour Dresser for items that can be moved to the Armoire, detects sets that can be " +
            "regrouped, and helps you free inventory, retainer and chocobo saddlebag space.");
        Gap();

        Theme.Section("Commands");
        foreach (var (command, effect) in Commands)
        {
            ImGui.TextUnformatted(command);
            ImGui.SameLine(140 * ImGuiHelpers.GlobalScale);
            MainWindow.TextDisabledWrapped(effect);
        }
    }

    private static void Gap() => ImGui.Dummy(new System.Numerics.Vector2(0, 8 * ImGuiHelpers.GlobalScale));

    private static void Centered(string text, bool disabled)
    {
        ImGui.SetCursorPosX(
            Math.Max(0, (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X) / 2) + ImGui.GetCursorPosX());
        if (disabled) ImGui.TextDisabled(text);
        else ImGui.TextUnformatted(text);
    }
}
