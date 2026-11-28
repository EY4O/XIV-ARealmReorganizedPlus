using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Utility;

namespace ARealmReorganized.UI.Tabs;

internal sealed class AboutTab
{
    private const string KoFiUrl = "https://ko-fi.com/looneth";

    // Ko-fi's own blue.
    private const uint KoFiColour = 0x29ABE0;

    private static readonly (string Command, string Effect)[] Commands =
    [
        ("/arr", "Open or close this window."),
        ("/arr config", "Open or close the settings."),
        ("/arr collection", "Open or close the collection."),
        ("/arr stop", "Halt a run at once."),
        ("/arr resume", "Clear the halt."),
    ];

    // The support button's width, measured when drawn, to centre it.
    private float supportWidth;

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

        Gap();
        Gap();
        Centered($"If you're enjoying {manifest.Name}, please consider donating.", disabled: true);
        ImGui.Dummy(new System.Numerics.Vector2(0, 4 * ImGuiHelpers.GlobalScale));
        ImGui.SetCursorPosX(Math.Max(0, (ImGui.GetContentRegionAvail().X - supportWidth) / 2) + ImGui.GetCursorPosX());
        var left = ImGui.GetCursorScreenPos().X;
        if (Theme.BrandButton(FontAwesomeIcon.MugHot, "Ko-fi", KoFiColour)) Util.OpenLink(KoFiUrl);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(KoFiUrl);
        supportWidth = ImGui.GetItemRectMax().X - left;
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
